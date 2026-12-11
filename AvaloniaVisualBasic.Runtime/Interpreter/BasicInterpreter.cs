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

        prepass = new PrePass(rootEnv, executionContext.State, executionContext.ClassRegistry);
        prepass.Visit(tree);
        // VB7 M2: string functions use the module's Option Compare mode
        // when their compare argument is omitted.
        BuiltIns.TextCompare = prepass.TextCompare;
        // VB7 M6 phase 2: a class module registers itself in the shared
        // registry, so later modules can declare variables of its type
        // and create instances with New. Registration happens here (in
        // the constructor, before Execute) so load order is simply
        // "class module constructed first".
        if (prepass.IsClassModule)
        {
            if (prepass.ClassName == null)
                throw new VBCompileErrorException("Class module requires Attribute VB_Name = \"<ClassName>\"");
            var definition = new VBClassDefinition
            {
                Name = prepass.ClassName,
                Owner = this,
                PrePass = prepass,
            };
            definition.Fields.AddRange(prepass.ClassFields);
            definition.Implements.AddRange(prepass.ImplementedInterfaces);
            executionContext.ClassRegistry.Register(definition);
        }
    }

    public async Task Execute()
    {
        // VB7 M6 phase 2: a class module has no runnable top-level code
        // (its module-level statements are declarations); loading it only
        // registers the class.
        if (prepass.IsClassModule)
            return;
        // VB7 M6 phase 2: module-level `Dim x As New <Class>` creates the
        // instance (and runs Class_Initialize) before any top-level
        // statement runs. VB6 creates it on first use instead; the
        // observable difference is only Class_Initialize timing.
        foreach (var (varName, className) in prepass.AutoNewVariables)
        {
            if (!ExecutionContext.TryGetVariable(rootEnv, varName, out var current)
                || current.Value is not VBClassInstance)
            {
                var instance = await NewClassInstance(className);
                ExecutionContext.TryUpdateVariable(rootEnv, varName, new Vb6Value(instance));
            }
        }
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
    // VB7 M6 phase 2: `instance` is the class instance the procedure runs
    // on (null for module-level procedures). Its fields are defined in
    // the call environment (overriding any same-named captured slots), so
    // the body sees per-instance state, and the StatementExecutor knows
    // the current instance (for `Me` and for RaiseEvent on the instance).
    public async Task<Vb6Value?> InvokeProcedure(VBProcedure proc, List<CallArg> args, ExpressionExecutor callerExecutor,
        VBClassInstance? instance = null)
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
        // VB7 M6 phase 2: instance fields shadow the captured environment
        // (a class module's fields were never allocated there, but the
        // override also protects against a same-named module variable).
        if (instance != null)
        {
            foreach (var (fieldName, location) in instance.FieldLocations)
                env.DefineVariable(fieldName, location);
        }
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
                : proc.ReturnClassTypeName != null
                    ? new Vb6Value(Vb6Value.ValueType.ClassInstance)
                    : new Vb6Value(proc.ReturnType ?? Vb6Value.ValueType.EmptyVariant);
            ExecutionContext.AllocVariable(env, proc.Name, defaultReturn);
            env.TryGetVariableLocation(proc.Name, out var location);
            returnLocation = location;
        }

        if (proc.Body != null)
        {
            var statementExecutor = new StatementExecutor(this, env);
            // VB7 M6 phase 2: the body runs on the instance (see above).
            statementExecutor.CurrentInstance = instance;
            statementExecutor.CurrentClass = instance?.Definition;
            statementExecutor.CurrentProcedure = proc;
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
        // VB7 M6 phase 2: an omitted class-typed parameter is Nothing.
        if (param.ClassTypeName != null)
            return new Vb6Value(Vb6Value.ValueType.ClassInstance);
        return new Vb6Value(param.Type);
    }

    // VB7 M6 phase 2: create an instance of a registered class by name,
    // on the class's owning interpreter (field slots live in the owner's
    // state; see VBClassInstance). Unknown name: a compile error, as in
    // VB6 ("User-defined type not defined").
    public async Task<VBClassInstance> NewClassInstance(string className)
    {
        if (!ExecutionContext.ClassRegistry.TryGet(className, out var definition))
            throw new VBCompileErrorException($"Class '{className}' is not defined");
        return await definition.Owner.CreateClassInstance(definition);
    }

    // VB7 M6 phase 2: create an instance of this class: one state slot
    // per field (in this interpreter's state), `Implements` validation
    // once, then `Class_Initialize` if the class defines one.
    // `Class_Terminate` is never called (no deterministic destruction).
    public async Task<VBClassInstance> CreateClassInstance(VBClassDefinition definition)
    {
        var instance = new VBClassInstance(definition, ExecutionContext.State);
        foreach (var field in definition.Fields)
        {
            Vb6Value value;
            if (field.ClassTypeName != null)
            {
                if (field.IsArray)
                    throw new NotImplementedException($"Arrays of class '{field.ClassTypeName}' are not supported");
                value = field.IsNew
                    ? new Vb6Value(await NewClassInstance(field.ClassTypeName))
                    : new Vb6Value(Vb6Value.ValueType.ClassInstance);
            }
            else if (field.UserType != null)
                value = new Vb6Value(field.UserType.CreateInstance());
            else if (field.IsArray)
                value = field.Dimensions != null
                    ? new Vb6Value(field.Type, field.Dimensions)
                    : new Vb6Value(field.Type);
            else
                value = new Vb6Value(field.Type);
            if (value.Value is VBArray array)
                array.IsFixedSize = field.Dimensions != null;
            instance.FieldLocations[field.Name] = ExecutionContext.State.Alloc(value);
        }
        definition.ValidateImplements(ExecutionContext.ClassRegistry);
        if (definition.PrePass.Procedures.TryGetValue("Class_Initialize", out var init)
            && init.Kind == VBProcedureKind.Sub)
        {
            // Class_Initialize takes no parameters; the executor is only
            // needed for Optional default values, of which there are none.
            await InvokeProcedure(init, [], new ExpressionExecutor(this, rootEnv), instance);
        }
        return instance;
    }

    // VB7 M6 phase 2: keep a WithEvents variable's subscription in sync
    // with its value. Called after a `Set` assigns the variable: the old
    // instance (if any) loses this variable as a subscriber, the new one
    // (if any) gains it, so `RaiseEvent` inside a method of the instance
    // dispatches to `<var>_<EventName>` handlers in this module.
    public void UpdateWithEventsSubscription(string varName, Vb6Value oldValue, Vb6Value newValue)
    {
        if (!prepass.WithEventsVariables.Exists(v => string.Equals(v.VarName, varName, StringComparison.OrdinalIgnoreCase)))
            return;
        if (oldValue.Value is VBClassInstance oldInstance)
            oldInstance.Unsubscribe(this, varName);
        if (newValue.Value is VBClassInstance newInstance)
            newInstance.Subscribe(this, varName);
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