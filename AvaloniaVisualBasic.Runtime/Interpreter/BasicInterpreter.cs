using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Antlr4.Runtime;
using Classic.CommonControls.Dialogs;

namespace AvaloniaVisualBasic.Runtime.Interpreter;

public interface IBasicStandardLibrary
{
    Task<MessageBoxResult> MsgBox(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon);
    Task<string?> InputBox(string prompt, string title, string defaultText);
}

public partial class BasicInterpreter : IAntlrErrorListener<IToken>, IAntlrErrorListener<int>
{
    public ModuleExecutionContext ExecutionContext { get; }
    public VB6BuiltIns BuiltIns { get; }
    // VB7 M2: the shared Err object state. Like VB6, Err is global to the
    // run; the On Error handler itself is per-procedure (StatementExecutor).
    public VBErrorState ErrorState { get; } = new();
    // VB7 M2: sequential file I/O state (Open/Print/Input/Close). One set of
    // open files per interpreter run, like VB6's per-process file table.
    public VBFileIO FileIO { get; } = new();
    private readonly IBasicStandardLibrary stdLib;
    private readonly ExecutionEnvironment rootEnv;
    private readonly string code;
    private PrePass prepass;

    public PrePass PrePass => prepass;
    // VB7 M2: true after `Option Compare Text` (set by PrePass).
    public bool TextCompare => prepass.TextCompare;

    public BasicInterpreter(IBasicStandardLibrary stdLib,
        ModuleExecutionContext executionContext,
        ExecutionEnvironment rootEnv,
        string code)
    {
        ExecutionContext = executionContext;
        BuiltIns = new VB6BuiltIns(stdLib);
        BuiltIns.FileIO = FileIO;
        this.stdLib = stdLib;
        this.rootEnv = rootEnv;
        this.code = code;
        var inputStream = new AntlrInputStream(new StringReader(code));
        var lexer = new VB6Lexer(inputStream);
        var commonTokenStream = new CommonTokenStream(lexer);
        var parser = new VB6Parser(commonTokenStream);

        lexer.RemoveErrorListeners();
        parser.RemoveErrorListeners();

        lexer.AddErrorListener(this);
        parser.AddErrorListener(this);

        var tree = parser.startRule();

        prepass = new PrePass(rootEnv, executionContext.State);
        prepass.Visit(tree);
        // VB7 M2: string functions use the module's Option Compare mode
        // when their compare argument is omitted.
        BuiltIns.TextCompare = prepass.TextCompare;
    }

    public async Task Execute()
    {
        var statementExecutor = new StatementExecutor(this, rootEnv);
        foreach (var block in prepass.topLevelBlocks)
        {
            await statementExecutor.Execute(block);
        }
    }

    // VB7 M2 phase 3b: look up a user-defined Sub or Function by name.
    // Case-insensitive, as in VB6. (Property procedures live in the
    // per-kind dictionaries on PrePass; see there.)
    public bool TryGetProcedure(string name, out VBProcedure procedure) =>
        prepass.Procedures.TryGetValue(name, out procedure!);

    // VB7 M2 phase 3b: invoke a user-defined procedure with bound
    // arguments. A fresh environment is cloned from the procedure's
    // captured environment, so each call (including recursive calls) has
    // its own locals; module-level variables are shared by location, as
    // before. Returns the Function / Property Get result, or null for a
    // Sub / Property Let / Set. `callerExecutor` evaluates Optional
    // default values in the caller's environment.
    public async Task<Vb6Value?> InvokeProcedure(VBProcedure proc, List<CallArg> args, ExpressionExecutor callerExecutor)
    {
        var parameters = proc.Parameters;
        var paramArray = parameters.Count > 0 && parameters[^1].IsParamArray ? parameters[^1] : null;
        var fixedParams = paramArray == null ? parameters : parameters[..^1];

        // Argument count checks (VB6 compile error "Argument count mismatch").
        var requiredCount = fixedParams.Count(p => !p.IsOptional);
        if (args.Count < requiredCount || (paramArray == null && args.Count > fixedParams.Count))
            throw new VBCompileErrorException($"Argument count mismatch calling '{proc.Name}'" +
                $" (expected {(paramArray == null ? fixedParams.Count.ToString() : fixedParams.Count + " or more")}, got {args.Count})");

        var env = proc.CapturedEnv.Clone();
        // ByRef array-element arguments: written back when the callee returns.
        var writebacks = new List<(VBArray Array, List<int> Indices, int Location)>();

        for (var i = 0; i < fixedParams.Count; i++)
        {
            var param = fixedParams[i];
            CallArg? arg = i < args.Count ? args[i] : null;
            Vb6Value value;
            if (arg == null)
            {
                // Missing Optional argument: its declared default, or the
                // default value of its type (Missing for a Variant).
                value = param.DefaultValueExpr != null
                    ? await callerExecutor.EvaluateValue(param.DefaultValueExpr)
                    : DefaultForParameter(param);
            }
            else
                value = arg.Value;

            BindParameter(env, param, arg, value, writebacks);
        }

        // ParamArray: the remaining arguments are packed into a 0-based
        // Variant array. Zero extra arguments gives an unallocated array.
        if (paramArray != null)
        {
            var extraCount = args.Count - fixedParams.Count;
            Vb6Value arrayValue;
            if (extraCount <= 0)
                arrayValue = new Vb6Value(new Vb6Value.ValueType(Vb6Value.ValueType.EmptyVariant, true));
            else
            {
                var arrayType = new Vb6Value.ValueType(Vb6Value.ValueType.EmptyVariant, true);
                arrayValue = new Vb6Value(arrayType, new List<(int, int)> { (0, extraCount - 1) });
                var array = (VBArray)arrayValue.Value!;
                for (var i = 0; i < extraCount; i++)
                    array.SetValue(new List<int> { i }, args[fixedParams.Count + i].Value);
            }
            ExecutionContext.AllocVariable(env, paramArray.Name, arrayValue);
        }

        // The Function / Property Get return variable: assignments to the
        // procedure name inside the body set the return value (VB6).
        int? returnLocation = null;
        if (proc.Kind is VBProcedureKind.Function or VBProcedureKind.PropertyGet)
        {
            var defaultReturn = proc.ReturnUserType != null
                ? new Vb6Value(proc.ReturnUserType.CreateInstance())
                : new Vb6Value(proc.ReturnType ?? Vb6Value.ValueType.EmptyVariant);
            ExecutionContext.AllocVariable(env, proc.Name, defaultReturn);
            env.TryGetVariableLocation(proc.Name, out var location);
            returnLocation = location;
        }

        if (proc.Body != null)
        {
            var statementExecutor = new StatementExecutor(this, env);
            await statementExecutor.Execute(proc.Body);
        }

        // ByRef array-element arguments: write the final parameter value
        // back into the caller's array element.
        foreach (var (array, indices, location) in writebacks)
            array.SetValue(indices, ExecutionContext.State[location]);

        if (returnLocation is { } loc)
            return ExecutionContext.State[loc];
        return null;
    }

    private void BindParameter(ExecutionEnvironment env, VBParameter param, CallArg? arg, Vb6Value value,
        List<(VBArray Array, List<int> Indices, int Location)> writebacks)
    {
        if (param.ByRef && arg != null)
        {
            if (arg.VariableLocation is { } location)
            {
                // Alias the caller's variable: assignments in the callee
                // are visible to the caller (and vice versa), as in VB6.
                // This also chains: passing the parameter on to another
                // ByRef call aliases the same caller location.
                env.DefineVariable(param.Name, location);
                return;
            }
            if (arg.ArrayElement is { } element)
            {
                // Array elements have no location: copy the value in and
                // write it back when the callee returns.
                var elementLocation = ExecutionContext.State.Alloc(value);
                env.DefineVariable(param.Name, elementLocation);
                writebacks.Add((element.Array, element.Indices, elementLocation));
                return;
            }
        }
        // ByVal, or a ByRef parameter given an expression (not a plain
        // variable): a private copy. A UDT value is cloned so the callee
        // cannot mutate the caller's fields through a ByVal copy.
        if (value.Value is VBUserType udtValue)
            value = new Vb6Value(udtValue.Clone());
        ExecutionContext.AllocVariable(env, param.Name, value);
    }

    private static Vb6Value DefaultForParameter(VBParameter param)
    {
        if (param.UserType != null)
            return new Vb6Value(param.UserType.CreateInstance());
        return new Vb6Value(param.Type);
    }

    public async Task ExecuteSub(string name, List<Vb6Value>? args = null, bool ignoreMissing = false)
    {
        // VB7 M2 phase 3b: a named user procedure is invoked with bound
        // arguments (previously the arguments were ignored entirely).
        // Event handlers (Form_Load etc.) call with no arguments. The
        // arguments here are values only, so ByRef parameters get a copy;
        // statement and expression call sites pass detailed arguments
        // (with caller locations) instead and do not use this method.
        if (prepass.Procedures.TryGetValue(name, out var proc))
        {
            var callArgs = (args ?? []).Select(CallArg.FromValue).ToList();
            await InvokeProcedure(proc, callArgs, new ExpressionExecutor(this, rootEnv));
            return;
        }
        if (await BuiltIns.EvaluateBuiltInFunction(name, args ?? []) is { } result)
        {

        }
        else if (!ignoreMissing)
            throw new VBCompileErrorException("Sub or Function not defined (" + name + ')');
    }

    public void SyntaxError(TextWriter output, IRecognizer recognizer, IToken offendingSymbol, int line, int charPositionInLine,
        string msg, RecognitionException e)
    {
        throw new VBCompileErrorException($"{msg} in line {line}:{charPositionInLine}\nOffending symbol: {offendingSymbol.Text}");
    }

    public void SyntaxError(TextWriter output, IRecognizer recognizer, int offendingSymbol, int line, int charPositionInLine,
        string msg, RecognitionException e)
    {
        throw new VBCompileErrorException($"{msg} in line {line}:{charPositionInLine}");
    }
}