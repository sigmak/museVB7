using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Antlr4.Runtime.Tree;
using Avalonia.Controls;
using AvaloniaVisualBasic.Runtime.AvaloniaInterop;
using AvaloniaVisualBasic.Runtime.BuiltinControls;
using AvaloniaVisualBasic.Runtime.BuiltinTypes;
using AvaloniaVisualBasic.Runtime.Components;

namespace AvaloniaVisualBasic.Runtime.Interpreter;

public partial class ExpressionExecutor : VB6Visitor<Task<object?>>
{
    private readonly BasicInterpreter interpreter;
    private readonly ExecutionEnvironment env;

    // VB7 M2: the stack of `With` block objects for the procedure currently
    // executing. Set by StatementExecutor (which owns the stack); a member
    // access with no base object (`.Text`) resolves against the top entry.
    // Null when no With block is active.
    public List<Vb6Value>? WithStack { get; set; }

    // VB7 M6 phase 2: the class instance the currently executing
    // procedure runs on (null for module-level procedures), and its
    // definition. Set by StatementExecutor (from
    // BasicInterpreter.InvokeProcedure); used for `Me`, for member
    // access visibility (a class's own methods may reach its private
    // members), and to keep the instance when calling another method of
    // the same class.
    public VBClassInstance? CurrentInstance { get; set; }
    public VBClassDefinition? CurrentClass { get; set; }

    protected override Task<object?> DefaultResult { get; } = Task.FromResult<object?>(null);

    // The VB6 `Err` object is not a declared variable: it is backed by the
    // interpreter's shared error state.
    private bool TryGetErrValue(string identifier, out Vb6Value value)
    {
        if (string.Equals(identifier, "Err", StringComparison.OrdinalIgnoreCase))
        {
            value = new Vb6Value(new VBErrObject(interpreter.ErrorState));
            return true;
        }
        value = default;
        return false;
    }

    // VB7 M4 phase 1: the .NET bridge object. Like `Err`, `DotNet` is not
    // a declared variable: it is backed by the DotNetBridgeProxy singleton.
    private bool TryGetDotNetValue(string identifier, out Vb6Value value)
    {
        if (string.Equals(identifier, "DotNet", StringComparison.OrdinalIgnoreCase))
        {
            value = new Vb6Value(DotNetBridgeProxy.Instance);
            return true;
        }
        value = default;
        return false;
    }

    // VB7 M6 phase 2: `Me` inside a class method is the current instance.
    private bool TryGetMeValue(string identifier, out Vb6Value value)
    {
        if (string.Equals(identifier, "Me", StringComparison.OrdinalIgnoreCase))
        {
            if (CurrentInstance == null)
                throw new VBCompileErrorException("Me is only valid inside a class module");
            value = new Vb6Value(CurrentInstance);
            return true;
        }
        value = default;
        return false;
    }

    public ExpressionExecutor(BasicInterpreter interpreter,
        ExecutionEnvironment env)
    {
        this.interpreter = interpreter;
        this.env = env;
    }

    public async Task<Vb6Value?> EvaluateFunction(string name, List<Vb6Value> args)
    {
        return await interpreter.BuiltIns.EvaluateBuiltInFunction(name, args);
    }

    public async Task<(Vb6Value, Vb6Value)> GetTwoValues(VB6Parser.ValueStmtContext[] context)
    {
        if (context.Length != 2)
            throw new Exception("This should only be called for two operands instructions");
        var left = await EvaluateValue(context[0]);
        var right = await EvaluateValue(context[1]);
        return (left, right);
    }

    public async Task<(Vb6Value, Vb6Value)> GetTwoValuesSameTypesOrNull(VB6Parser.ValueStmtContext[] context)
    {
        var (leftValue, rightValue) = await GetTwoValues(context);
        if (leftValue.Type == Vb6Value.ValueType.Null || rightValue.Type == Vb6Value.ValueType.Null)
            return (leftValue, rightValue);

        if (leftValue.Type == Vb6Value.ValueType.Double)
        {
            if (rightValue.Type == Vb6Value.ValueType.Integer)
                rightValue = new Vb6Value((double)(int)rightValue.Value!);
            else if (rightValue.Type == Vb6Value.ValueType.Single)
                rightValue = new Vb6Value((double)(float)rightValue.Value!);
            else if (rightValue.Type == Vb6Value.ValueType.EmptyVariant)
                rightValue = new Vb6Value(0.0);
        }
        else if (leftValue.Type == Vb6Value.ValueType.Single)
        {
            if (rightValue.Type == Vb6Value.ValueType.Integer)
                rightValue = new Vb6Value((float)(int)rightValue.Value!);
            else if (rightValue.Type == Vb6Value.ValueType.Double)
                leftValue = new Vb6Value((double)(float)leftValue.Value!);
            else if (rightValue.Type == Vb6Value.ValueType.EmptyVariant)
                rightValue = new Vb6Value(0.0f);
        }
        else if (leftValue.Type == Vb6Value.ValueType.Integer)
        {
            if (rightValue.Type == Vb6Value.ValueType.Single)
                leftValue = new Vb6Value((float)(int)leftValue.Value!);
            else if (rightValue.Type == Vb6Value.ValueType.Double)
                leftValue = new Vb6Value((double)(int)leftValue.Value!);
            else if (rightValue.Type == Vb6Value.ValueType.EmptyVariant)
                rightValue = new Vb6Value(0);
        }
        else if (leftValue.Type == Vb6Value.ValueType.EmptyVariant)
        {
            if (rightValue.Type == Vb6Value.ValueType.Integer)
                leftValue = new Vb6Value(0);
            else if (rightValue.Type == Vb6Value.ValueType.Single)
                leftValue = new Vb6Value(0.0f);
            else if (rightValue.Type == Vb6Value.ValueType.Double)
                leftValue = new Vb6Value(0.0);
        }

        if (leftValue.Type != rightValue.Type)
            throw new VBRunTimeException(context[0], VBStandardError.TypeMismatch);
        return (leftValue, rightValue);
    }

    public async Task<(Vb6Value, Vb6Value)> GetTwoValuesSameTypes(VB6Parser.ValueStmtContext[] context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypesOrNull(context);
        if (leftValue.Type != rightValue.Type)
            throw new VBRunTimeException(context[0], VBStandardError.TypeMismatch);
        return (leftValue, rightValue);
    }


    public override async Task<object?> VisitChildren(IRuleNode node)
    {
      object? result = null;
      int childCount = node.ChildCount;
      for (int i = 0; i < childCount; ++i) // && this.ShouldVisitNextChild(node, result)
      {
          object? nextResult = await node.GetChild(i).Accept<Task<object?>>((IParseTreeVisitor<Task<object?>>) this);
          result = nextResult; //this.AggregateResult(result, Task.FromResult(nextResult));
      }
      return result;
    }

    public async Task<Vb6Value> EvaluateValue(IParseTree arg)
    {
        if (await Visit(arg) is not Vb6Value vb6Value)
            throw new NotImplementedException($"{arg.GetType()} expression is not supported");
        return vb6Value;
    }

    public async Task<List<Vb6Value>> EvaluateCallArgs(VB6Parser.ArgsCallContext? context) =>
        (await EvaluateCallArgsDetailed(context)).Select(a => a.Value).ToList();

    // VB7 M3 phase 2: `Picture1.Point(x, y)` — the coordinate pair is
    // parsed from the syntax tree (VBGraphics); returns the VB6 colour
    // Long at that point, or null when the arguments are not a pair.
    private async Task<int?> TryEvaluatePoint(VB6Parser.ArgsCallContext argsCall,
        VB6Parser.VsICSContext context, VBPictureBox pictureBox)
    {
        var coord = await VBGraphics.TryParsePointArgs(argsCall, this, context);
        if (coord == null)
            return null;
        var x = coord.Relative ? pictureBox.CurrentX + coord.X : coord.X;
        var y = coord.Relative ? pictureBox.CurrentY + coord.Y : coord.Y;
        return pictureBox.PointColor(x, y);
    }

    // VB7 M2 phase 3b: evaluate call arguments together with their ByRef
    // target, when the argument can be passed by reference (a plain
    // variable, or an array element). Call-site `ByVal` forces a copy;
    // call-site `ByRef` is the default. Any other expression has no
    // target and behaves as ByVal, as in VB6. Each argument is evaluated
    // exactly once.
    public async Task<List<CallArg>> EvaluateCallArgsDetailed(VB6Parser.ArgsCallContext? context)
    {
        var callArgs = new List<CallArg>();
        if (context != null)
        {
            foreach (var arg in context.argCall())
            {
                if (arg.PARAMARRAY() != null)
                    throw new NotImplementedException("PARAMARRAY arguments are not supported");

                var forceByVal = arg.BYVAL() != null;
                var valueStmt = arg.valueStmt();

                if (!forceByVal && valueStmt is VB6Parser.VsICSContext vsICS)
                {
                    var inStmt = vsICS.implicitCallStmt_InStmt();
                    if (inStmt.iCS_S_VariableOrProcedureCall() is { } varCall
                        && varCall.dictionaryCallStmt() == null && varCall.typeHint() == null)
                    {
                        var identifier = varCall.ambiguousIdentifier().GetText();
                        if (interpreter.ExecutionContext.TryGetVariable(env, identifier, out var variable)
                            && env.TryGetVariableLocation(identifier, out var location))
                        {
                            callArgs.Add(new CallArg { Value = variable, VariableLocation = location });
                            continue;
                        }
                        // Not a variable (Err, a builtin constant, a
                        // Property Get, a zero-argument Function): fall
                        // through to normal evaluation below.
                    }
                    else if (inStmt.iCS_S_ProcedureOrArrayCall() is { } procOrArrayCall
                        && procOrArrayCall.ambiguousIdentifier() != null
                        && procOrArrayCall.argsCall().Length == 1
                        && procOrArrayCall.typeHint() == null
                        && procOrArrayCall.dictionaryCallStmt() == null
                        && procOrArrayCall.iCS_S_NestedProcedureCall() == null)
                    {
                        var identifier = procOrArrayCall.ambiguousIdentifier().GetText();
                        if (interpreter.ExecutionContext.TryGetVariable(env, identifier, out var variable)
                            && variable.Type.IsArray && variable.Value is VBArray array && array.IsDefined)
                        {
                            var indices = AsType<int>(await EvaluateCallArgs(procOrArrayCall.argsCall(0)));
                            Vb6Value element;
                            try
                            {
                                element = array.GetValue(indices);
                            }
                            catch (IndexOutOfRangeException)
                            {
                                throw new VBRunTimeException(procOrArrayCall, VBStandardError.SubscriptOutOfRange);
                            }
                            callArgs.Add(new CallArg { Value = element, ArrayElement = (array, indices) });
                            continue;
                        }
                    }
                }

                callArgs.Add(new CallArg { Value = await EvaluateValue(valueStmt) });
            }
        }

        return callArgs;
    }

    public async Task<string> ExtractIdentifier(VB6Parser.ICS_S_VariableOrProcedureCallContext context)
    {
        if (context.typeHint() != null)
            throw new NotImplementedException("Type hint is not supported");
        if (context.dictionaryCallStmt() != null)
            throw new NotImplementedException("dictionaryCallStmt is not supported");
        var identifier = context.ambiguousIdentifier().GetText();
        return identifier;
    }


    // EXPRESSION
    public override async Task<object?> VisitVsLiteral(VB6Parser.VsLiteralContext literalContext)
    {
        if (literalContext.literal().STRINGLITERAL() is { } stringliteral)
        {
            var raw = stringliteral.GetText();
            // VB7 M4 phase 1: a doubled quote inside a string literal is
            // one literal quote (`"a""b"` is a"b). The lexer already
            // accepts `""` escapes; the value must unescape them.
            var str = raw.Substring(1, raw.Length - 2).Replace("\"\"", "\"");
            Vb6Value val = new Vb6Value(str);
            return val;
        }
        if (literalContext.literal().INTEGERLITERAL() is { } integerliteral)
        {
            Vb6Value val = new Vb6Value(int.Parse(integerliteral.GetText()));
            return val;
        }
        if (literalContext.literal().DOUBLELITERAL() is { } doubleliteral)
        {
            var text = doubleliteral.GetText();
            if (text.EndsWith("#"))
                return new Vb6Value(double.Parse(text.Substring(0, text.Length - 1)));
            if (text.EndsWith("!"))
                return new Vb6Value(float.Parse(text.Substring(0, text.Length - 1)));
            return new Vb6Value(float.Parse(text));
        }
        if (literalContext.literal().TRUE() is { })
        {
            Vb6Value val = new Vb6Value(true);
            return val;
        }
        if (literalContext.literal().FALSE() is { })
        {
            Vb6Value val = new Vb6Value(false);
            return val;
        }
        if (literalContext.literal().NULL() is { })
        {
            return Vb6Value.Null;
        }
        if (literalContext.literal().NOTHING() is { })
        {
            // VB7 M2 phase 3b: the Nothing literal (used with Set).
            return Vb6Value.Nothing;
        }
        if (literalContext.literal().DATELITERAL() is { } dateliteral)
        {
            // VB7 M2: date literals like #1/15/2024# or #3:30:00 PM#.
            var text = dateliteral.GetText();
            var dateText = text.Substring(1, text.Length - 2);
            if (System.DateTime.TryParse(dateText, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date))
                return new Vb6Value(date);
            throw new NotImplementedException($"Date literal {text} is not supported");
        }
        if (literalContext.literal().COLORLITERAL() is { } colorliteral)
        {
            VBColor.TryParse(colorliteral.GetText(), out var color);
            return new Vb6Value(color);
        }
        if (literalContext.literal().FILENUMBER() is { } filenumber)
        {
            // VB7 M2: file numbers like #1 in Open/Print/Input/Close.
            // VB7 M6 phase 1: `#f` is the FreeFile idiom — a variable
            // holding a file number. A `#<digits>` token is a literal
            // number; any other `#<name>` token is a variable reference
            // (undefined name: "Variable not defined"; non-integer value:
            // runtime error 13, Type mismatch, as in VB6).
            var text = filenumber.GetText();
            var numberText = text.Substring(1);
            if (int.TryParse(numberText, out var literalNumber))
                return new Vb6Value(literalNumber);
            if (!interpreter.ExecutionContext.TryGetVariable(env, numberText, out var variable))
                throw new VBVariableNotDefinedException(numberText);
            if (TryUnpack(variable, out int variableNumber))
                return new Vb6Value(variableNumber);
            throw new VBRunTimeException(literalContext, VBStandardError.TypeMismatch,
                $"File number variable '{numberText}' is not an integer");
        }
        else
        {
            throw new NotImplementedException($"{literalContext.literal().GetChild(0)} literal is not supported");
        }
    }

    public override async Task<object?> VisitImplicitCallStmt_InStmt(VB6Parser.ImplicitCallStmt_InStmtContext context)
    {
        var identifier = await ExtractIdentifier(context.iCS_S_VariableOrProcedureCall()) ?? throw new VBRunTimeException(context, VBStandardError.ObjectRequired, "Null variable name");
        if (TryGetErrValue(identifier, out var errValue))
            return errValue;
        if (TryGetDotNetValue(identifier, out var dotNetValue))
            return dotNetValue;
        if (TryGetMeValue(identifier, out var meValue))
            return meValue;
        if (!interpreter.ExecutionContext.TryGetVariable(env, identifier, out var variable))
            throw new VBVariableNotDefinedException(identifier);
        return variable;
    }

    public override async Task<object?> VisitICS_S_VariableOrProcedureCall(VB6Parser.ICS_S_VariableOrProcedureCallContext context)
    {
        var identifier = await ExtractIdentifier(context);
        if (TryGetErrValue(identifier, out var errValue))
            return errValue;
        if (TryGetDotNetValue(identifier, out var dotNetValue))
            return dotNetValue;
        if (TryGetMeValue(identifier, out var meValue))
            return meValue;
        if (interpreter.ExecutionContext.TryGetVariable(env, identifier, out var var))
            return var;
        throw new VBVariableNotDefinedException(identifier);
    }

    public override async Task<object?> VisitVsICS(VB6Parser.VsICSContext icsContext)
    {
        if (icsContext.implicitCallStmt_InStmt().iCS_S_VariableOrProcedureCall() is { } varOrProcCall)
        {
            if (varOrProcCall.typeHint() != null)
                throw new NotImplementedException("Type hint is not supported");
            if (varOrProcCall.dictionaryCallStmt() != null)
                throw new NotImplementedException("dictionaryCallStmt is not supported");
            var identifier = varOrProcCall.ambiguousIdentifier().GetText();

            if (TryGetErrValue(identifier, out var errValue))
                return errValue;

            if (TryGetDotNetValue(identifier, out var dotNetValue))
                return dotNetValue;

            if (TryGetMeValue(identifier, out var meValue))
                return meValue;

            if (!interpreter.ExecutionContext.TryGetVariable(env, identifier, out var variable))
            {
                if (interpreter.BuiltIns.TryGetBuiltInConstant(identifier, out var builtInConst))
                    return builtInConst;
                // VB7 M2: a bare function name is a zero-argument call in
                // VB6 (`FreeFile`, `Date`, `Timer`). Unknown names still
                // raise "Variable not defined".
                if (await interpreter.BuiltIns.EvaluateBuiltInFunction(identifier, []) is { } builtIn)
                    return builtIn;
                // VB7 M2 phase 3b: a bare user-defined Function or
                // Property Get name is a zero-argument call (`y = Foo`,
                // `Debug.Print Count`). A Sub name is not a value.
                if (interpreter.TryGetProcedure(identifier, out var proc) &&
                    proc.Kind == VBProcedureKind.Function)
                    return await interpreter.InvokeProcedure(proc, [], this, CurrentInstance);
                if (interpreter.PrePass.PropertyGets.TryGetValue(identifier, out var propGet))
                    return await interpreter.InvokeProcedure(propGet, [], this, CurrentInstance);
                throw new VBVariableNotDefinedException(identifier);
            }

            return variable;
        }
        else if (icsContext.implicitCallStmt_InStmt().iCS_S_MembersCall() is { } membersCall)
        {
            if (membersCall.dictionaryCallStmt() != null)
                throw new NotImplementedException($"dictionaryCall not supported");

            Vb6Value variable;
            if (membersCall.iCS_S_VariableOrProcedureCall() is { } varOrProCall)
            {
                variable = await EvaluateValue(varOrProCall);
            }
            else if (membersCall.iCS_S_ProcedureOrArrayCall() is { } procOrArrayCall)
            {
                variable = await EvaluateValue(procOrArrayCall);
            }
            else
            {
                // VB7 M2: a member access with no base object (`.Text`) inside
                // a `With` block resolves against the With object.
                if (WithStack is { Count: > 0 })
                    variable = WithStack[^1];
                else
                    throw new VBRunTimeException(icsContext, VBStandardError.ObjectVariableOrWithBlockVariableNotSet,
                        "Member access with no object (no With block is active)");
            }

            if (membersCall.iCS_S_MemberCall().Length != 1)
                throw new NotImplementedException("Only single member call (single dot) is supported as of now");

            // VB7 M3 phase 1: an indexed member call (`.List(0)`) parses as
            // a procedure/array call inside the member call, not as a plain
            // member name. Split the name from its arguments here.
            var memberCall = membersCall.iCS_S_MemberCall()[0];
            List<Vb6Value>? memberArgs = null;
            string memberIdentifier;
            VB6Parser.ICS_S_ProcedureOrArrayCallContext? memberProcCall = null;
            if (memberCall.iCS_S_ProcedureOrArrayCall() is { } procCall)
            {
                memberProcCall = procCall;
                memberIdentifier = procCall.ambiguousIdentifier().GetText();
            }
            else
            {
                memberIdentifier = memberCall.GetText().TrimStart('.') ?? throw new VBRunTimeException(icsContext, VBStandardError.ObjectRequired, "Null member name");
            }

            // VB7 M3 phase 2: `Point(x, y)` takes a coordinate pair,
            // parsed from the syntax tree (see VBGraphics) — normal
            // argument evaluation cannot express a `(x, y)` pair.
            if (memberProcCall != null
                && string.Equals(memberIdentifier, "point", StringComparison.OrdinalIgnoreCase)
                && variable.Value is VBPictureBox pictureBox)
            {
                if (memberProcCall.argsCall().Length == 1
                    && await TryEvaluatePoint(memberProcCall.argsCall(0), icsContext, pictureBox) is { } pointColor)
                    return new Vb6Value(pointColor);
                throw new VBMethodOrDataMemberNotFoundException(memberIdentifier, variable.Type);
            }

            // VB7 M6 phase 2: member access on a class instance. Detailed
            // (ByRef-capable) arguments are evaluated here, so the shared
            // memberArgs computation below (values only) never runs for
            // class instances and arguments are evaluated exactly once.
            if (variable.Value is VBClassInstance classInstance)
            {
                var detailedArgs = memberProcCall != null
                    ? memberProcCall.argsCall().Length == 1
                        ? await EvaluateCallArgsDetailed(memberProcCall.argsCall(0))
                        : new List<CallArg>()
                    : null;
                return await ReadClassMember(classInstance, memberIdentifier, detailedArgs, icsContext);
            }
            // VB7 M6 phase 2: any member access on a Nothing object
            // variable is run-time error 91, as in VB6.
            if (variable.Type == Vb6Value.ValueType.ClassInstance)
                throw new VBRunTimeException(icsContext, VBStandardError.ObjectVariableOrWithBlockVariableNotSet,
                    $"Member '{memberIdentifier}' accessed on a Nothing object variable");

            // VB7 M6 phase 3: calls on the `DotNet` bridge object
            // (`DotNet.Call(...)`, `DotNet.New(...)`, `DotNet.Invoke(...)`,
            // `DotNet.JsonSerialize(...)`, `DotNet.HttpGet(...)`,
            // `DotNet.HttpPost(...)`, `DotNet.CallGeneric(...)`).
            // Detailed (ByRef-capable) arguments are evaluated here, so
            // `ref`/`out` parameters can write back into the caller's
            // variables; the shared memberArgs computation below (values
            // only) never runs for the bridge and arguments are evaluated
            // exactly once.
            if (variable.Value is DotNetBridgeProxy bridgeProxy)
            {
                var detailedArgs = memberProcCall != null
                    ? memberProcCall.argsCall().Length == 1
                        ? await EvaluateCallArgsDetailed(memberProcCall.argsCall(0))
                        : new List<CallArg>()
                    : new List<CallArg>();
                var (bridgeResult, bridgeWriteBacks) =
                    bridgeProxy.CallWithDetailedArgs(memberIdentifier, detailedArgs);
                DotNetBridge.ApplyWriteBacks(interpreter.ExecutionContext, detailedArgs, bridgeWriteBacks);
                return bridgeResult;
            }

            // VB7 M4 phase 1: member read on a .NET object created by the
            // bridge (`list.Count`, `list.ToString()`, `list.Add("x")` as
            // an expression). No parentheses = property get (falling back
            // to a parameterless method); with arguments = method call.
            // VB7 M6 phase 3: with arguments, the call goes through the
            // detailed path so `ref`/`out` parameters (e.g.
            // `dict.TryGetValue("k", v)`) write back into the caller's
            // variables.
            if (variable.Value is DotNetObjectProxy objectProxy)
            {
                if (memberProcCall == null)
                    return DotNetBridge.GetMember(objectProxy.Target, memberIdentifier);
                var detailedArgs = memberProcCall.argsCall().Length == 1
                    ? await EvaluateCallArgsDetailed(memberProcCall.argsCall(0))
                    : new List<CallArg>();
                var (memberResult, memberWriteBacks) =
                    objectProxy.InvokeWithDetailedArgs(memberIdentifier, detailedArgs);
                DotNetBridge.ApplyWriteBacks(interpreter.ExecutionContext, detailedArgs, memberWriteBacks);
                return memberResult;
            }

            if (memberProcCall != null)
            {
                memberArgs = memberProcCall.argsCall().Length == 1
                    ? await EvaluateCallArgs(memberProcCall.argsCall(0))
                    : new List<Vb6Value>();
            }

            // VB7 M2: Err.Number / Err.Description / Err.Source.
            if (variable.Type == Vb6Value.ValueType.CSharpProxyObject && variable.Value is VBErrObject errObj)
            {
                return memberIdentifier.ToLowerInvariant() switch
                {
                    "number" => new Vb6Value(errObj.State.Number),
                    "description" => new Vb6Value(errObj.State.Description),
                    "source" => new Vb6Value(errObj.State.Source),
                    "lastdllerror" => new Vb6Value(0),
                    _ => throw new VBMethodOrDataMemberNotFoundException(memberIdentifier, variable.Type),
                };
            }

            // VB7 M2 phase 3a: field read on a user-defined type value
            // (`p.X`). Works for a named variable and for the With object
            // (`.X` inside `With p`), which arrives here as `variable`.
            if (variable.Value is VBUserType udt)
            {
                if (udt.TryGetField(memberIdentifier, out var fieldValue))
                    return fieldValue;
                throw new VBMethodOrDataMemberNotFoundException(memberIdentifier, variable.Type);
            }

            if (variable.Type != Vb6Value.ValueType.Control ||
                variable.Value is not Control control)
                throw new VBMethodOrDataMemberNotFoundException(memberIdentifier, variable.Type);

            // VB7 M3 phase 1: indexed list access (`x = List1.List(0)`).
            // Anything else with arguments is not a readable member.
            if (memberArgs != null)
            {
                if (string.Equals(memberIdentifier, "List", StringComparison.OrdinalIgnoreCase)
                    && control is ItemsControl itemsControl
                    && memberArgs.Count == 1)
                {
                    try
                    {
                        return new Vb6Value(AvaloniaMethodsInteroperability.GetListItem(itemsControl, AsType<int>(memberArgs[0])));
                    }
                    catch (ArgumentOutOfRangeException)
                    {
                        throw new VBRunTimeException(icsContext, VBStandardError.InvalidPropertyArrayIndex);
                    }
                }
                throw new VBMethodOrDataMemberNotFoundException(memberIdentifier, variable.Type);
            }

            var props = VBProperties.PropertiesByName.GetValueOrDefault(memberIdentifier, []);

            foreach (var prop in props)
            {
                if (AvaloniaInteroperability.TryGet(control, prop, out var value))
                    return value;
            }

            throw new VBMethodOrDataMemberNotFoundException(memberIdentifier, variable.Type);
        }
        else if (icsContext.implicitCallStmt_InStmt().iCS_S_ProcedureOrArrayCall() is { } procOrArrayCall)
        {
            if (procOrArrayCall.dictionaryCallStmt() != null)
                throw new NotImplementedException($"dictionaryCall not supported");

            if (procOrArrayCall.ambiguousIdentifier() == null)
                throw new NotImplementedException($"only proc call supportedhere");

            if (procOrArrayCall.typeHint() != null)
                throw new NotImplementedException($"typehint not supported");

            if (procOrArrayCall.argsCall().Length > 1)
                throw new NotImplementedException($"onyl single argsCall supported");

            var name = procOrArrayCall.ambiguousIdentifier().GetText();
            // VB7 M2: a call with empty parentheses (e.g. Date(), Now(), Rnd())
            // has no argsCall context; treat it as a call with no arguments.
            // VB7 M2 phase 3b: detailed arguments carry the ByRef target
            // (caller variable location / array element) for user calls.
            var detailedArgs = procOrArrayCall.argsCall().Length == 1
                ? await EvaluateCallArgsDetailed(procOrArrayCall.argsCall(0))
                : new List<CallArg>();
            var args = detailedArgs.Select(a => a.Value).ToList();
            if (interpreter.ExecutionContext.TryGetVariable(env, name, out var variable))
            {
                // An array variable is indexed. Any other variable with
                // this name does NOT block a procedure call: a Function's
                // own return variable lives in its callee environment, so
                // a recursive call such as `Fact(n - 1)` must still
                // resolve to the Function, not to "Array expected".
                if (variable.Type.IsArray && variable.Value is VBArray array)
                {
                    try
                    {
                        return array.GetValue(AsType<int>(args));
                    }
                    catch (IndexOutOfRangeException)
                    {
                        throw new VBRunTimeException(procOrArrayCall, VBStandardError.SubscriptOutOfRange);
                    }
                }
                if (!interpreter.TryGetProcedure(name, out _) && !interpreter.PrePass.PropertyGets.ContainsKey(name))
                    throw new VBCompileErrorException("Array expected");
            }
            if (await EvaluateFunction(name, args) is { } builtInResult)
                return builtInResult;

            // VB7 M2 phase 3b: user-defined Function / Property Get call
            // (`y = DoubleIt(3)`, `x = Item(2)`). A Sub used as a value is
            // a VB6 compile error ("Expected function or variable").
            if (interpreter.TryGetProcedure(name, out var proc))
            {
                if (proc.Kind == VBProcedureKind.Sub)
                    throw new VBCompileErrorException($"Sub '{name}' cannot be used as a value (a Function was expected)");
                return await interpreter.InvokeProcedure(proc, detailedArgs, this, CurrentInstance);
            }
            if (interpreter.PrePass.PropertyGets.TryGetValue(name, out var propGet))
                return await interpreter.InvokeProcedure(propGet, detailedArgs, this, CurrentInstance);

            throw new VBSubOrFunctionNotDefinedException(name);
        }
        else
        {
            throw new NotImplementedException($"{icsContext} is not supported");
        }
    }

    public override async Task<object?> VisitVsAmp(VB6Parser.VsAmpContext context)
    {
        var (leftValue, rightValue) = await GetTwoValues(context.valueStmt());
        if (leftValue.IsNull && rightValue.IsNull)
            return Vb6Value.Null;
        if (leftValue.IsNull)
            return new Vb6Value(rightValue.Value!.ToString());
        if (rightValue.IsNull)
            return new Vb6Value(leftValue.Value!.ToString());
        return new Vb6Value(leftValue.Value!.ToString() + rightValue.Value!.ToString());
    }

    public override async Task<object?> VisitVsAdd(VB6Parser.VsAddContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypes(context.valueStmt());
        if (leftValue.Type == Vb6Value.ValueType.Null || rightValue.Type == Vb6Value.ValueType.Null)
            return Vb6Value.Null;
        if (TryUnpack<int>(leftValue, rightValue, out var leftInt, out var rightInt))
            return new Vb6Value(leftInt + rightInt);
        if (TryUnpack<float>(leftValue, rightValue, out var leftFloat, out var rightFloat))
            return new Vb6Value(leftFloat + rightFloat);
        if (TryUnpack<double>(leftValue, rightValue, out var leftDouble, out var rightDouble))
            return new Vb6Value(leftDouble + rightDouble);
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<object?> VisitVsMinus(VB6Parser.VsMinusContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypes(context.valueStmt());
        if (leftValue.Type == Vb6Value.ValueType.Null || rightValue.Type == Vb6Value.ValueType.Null)
            return Vb6Value.Null;

        if (TryUnpack<int>(leftValue, rightValue, out var leftInt, out var rightInt))
            return new Vb6Value(leftInt - rightInt);
        if (TryUnpack<float>(leftValue, rightValue, out var leftFloat, out var rightFloat))
            return new Vb6Value(leftFloat - rightFloat);
        if (TryUnpack<double>(leftValue, rightValue, out var leftDouble, out var rightDouble))
            return new Vb6Value(leftDouble - rightDouble);
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<object?> VisitVsMult(VB6Parser.VsMultContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypes(context.valueStmt());
        if (leftValue.Type == Vb6Value.ValueType.Null || rightValue.Type == Vb6Value.ValueType.Null)
            return Vb6Value.Null;
        if (TryUnpack<int>(leftValue, rightValue, out var leftInt, out var rightInt))
            return new Vb6Value(leftInt * rightInt);
        if (TryUnpack<float>(leftValue, rightValue, out var leftFloat, out var rightFloat))
            return new Vb6Value(leftFloat * rightFloat);
        if (TryUnpack<double>(leftValue, rightValue, out var leftDouble, out var rightDouble))
            return new Vb6Value(leftDouble * rightDouble);
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<object?> VisitVsMod(VB6Parser.VsModContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypes(context.valueStmt());
        if (TryUnpack<int>(leftValue, rightValue, out var leftInt, out var rightInt))
            return new Vb6Value(leftInt % rightInt);
        if (TryUnpack<float>(leftValue, rightValue, out var leftFloat, out var rightFloat))
            return new Vb6Value(leftFloat % rightFloat);
        if (TryUnpack<double>(leftValue, rightValue, out var leftDouble, out var rightDouble))
            return new Vb6Value(leftDouble % rightDouble);
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public async override Task<object?> VisitVsDiv(VB6Parser.VsDivContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypes(context.valueStmt());
        if (leftValue.Type == Vb6Value.ValueType.Null || rightValue.Type == Vb6Value.ValueType.Null)
            return Vb6Value.Null;

        var div = context.DIV().GetText() == "/";
        if (TryUnpack<int>(leftValue, rightValue, out var leftInt, out var rightInt))
        {
            return div ? new Vb6Value(leftInt * 1.0 / rightInt) : new Vb6Value(leftInt / rightInt);
        }

        if (TryUnpack<float>(leftValue, rightValue, out var leftFloat, out var rightFloat))
        {
            return div ? new Vb6Value(leftFloat / rightFloat) : new Vb6Value((int)(leftFloat / rightFloat));
        }

        if (TryUnpack<double>(leftValue, rightValue, out var leftDouble, out var rightDouble))
        {
            return div ? new Vb6Value(leftDouble / rightDouble) : new Vb6Value((int)(leftDouble / rightDouble));
        }
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<object?> VisitVsPow(VB6Parser.VsPowContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypes(context.valueStmt());
        if (leftValue.Type == Vb6Value.ValueType.Null || rightValue.Type == Vb6Value.ValueType.Null)
            return Vb6Value.Null;
        if (TryUnpack<int>(leftValue, rightValue, out var leftInt, out var rightInt))
            return new Vb6Value(Math.Pow(leftInt, rightInt));
        if (TryUnpack<float>(leftValue, rightValue, out var leftFloat, out var rightFloat))
            return new Vb6Value(Math.Pow(leftFloat, rightFloat));
        if (TryUnpack<double>(leftValue, rightValue, out var leftDouble, out var rightDouble))
            return new Vb6Value(Math.Pow(leftDouble, rightDouble));
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<object?> VisitVsEq(VB6Parser.VsEqContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypesOrNull(context.valueStmt());
        if (leftValue.Type == Vb6Value.ValueType.Null || rightValue.Type == Vb6Value.ValueType.Null)
            return Vb6Value.Null;
        // VB7 M2: `Option Compare Text` makes string = case-insensitive.
        return new Vb6Value(leftValue.Equals(rightValue, interpreter.TextCompare));
    }

    public override async Task<object?> VisitVsNeq(VB6Parser.VsNeqContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypesOrNull(context.valueStmt());
        if (leftValue.Type == Vb6Value.ValueType.Null || rightValue.Type == Vb6Value.ValueType.Null)
            return Vb6Value.Null;
        return new Vb6Value(!leftValue.Equals(rightValue, interpreter.TextCompare));
    }

    // VB7 M2: string <, >, <=, >= were previously a TypeMismatch; they now
    // compare with the module's Option Compare mode (Binary = ordinal,
    // Text = case-insensitive).
    private int CompareStrings(string left, string right) =>
        string.Compare(left, right,
            interpreter.TextCompare ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    public override async Task<object?> VisitVsLt(VB6Parser.VsLtContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypes(context.valueStmt());
        if (TryUnpack(leftValue, rightValue, out string leftStr, out string rightStr))
            return (Vb6Value)(CompareStrings(leftStr, rightStr) < 0);
        if (TryUnpack(leftValue, rightValue, out int leftInt, out int rightInt))
            return (Vb6Value)(leftInt < rightInt);
        if (TryUnpack(leftValue, rightValue, out float leftFloat, out float rightFloat))
            return (Vb6Value)(leftFloat < rightFloat);
        if (TryUnpack(leftValue, rightValue, out double leftDouble, out double rightDouble))
            return (Vb6Value)(leftDouble < rightDouble);
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<object?> VisitVsGt(VB6Parser.VsGtContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypes(context.valueStmt());
        if (TryUnpack(leftValue, rightValue, out string leftStr, out string rightStr))
            return (Vb6Value)(CompareStrings(leftStr, rightStr) > 0);
        if (TryUnpack(leftValue, rightValue, out int leftInt, out int rightInt))
            return (Vb6Value)(leftInt > rightInt);
        if (TryUnpack(leftValue, rightValue, out float leftFloat, out float rightFloat))
            return (Vb6Value)(leftFloat > rightFloat);
        if (TryUnpack(leftValue, rightValue, out double leftDouble, out double rightDouble))
            return (Vb6Value)(leftDouble > rightDouble);
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<object?> VisitVsLeq(VB6Parser.VsLeqContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypes(context.valueStmt());
        if (TryUnpack(leftValue, rightValue, out string leftStr, out string rightStr))
            return (Vb6Value)(CompareStrings(leftStr, rightStr) <= 0);
        if (TryUnpack(leftValue, rightValue, out int leftInt, out int rightInt))
            return (Vb6Value)(leftInt <= rightInt);
        if (TryUnpack(leftValue, rightValue, out float leftFloat, out float rightFloat))
            return (Vb6Value)(leftFloat <= rightFloat);
        if (TryUnpack(leftValue, rightValue, out double leftDouble, out double rightDouble))
            return (Vb6Value)(leftDouble <= rightDouble);
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<object?> VisitVsGeq(VB6Parser.VsGeqContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypes(context.valueStmt());
        if (TryUnpack(leftValue, rightValue, out string leftStr, out string rightStr))
            return (Vb6Value)(CompareStrings(leftStr, rightStr) >= 0);
        if (TryUnpack(leftValue, rightValue, out int leftInt, out int rightInt))
            return (Vb6Value)(leftInt >= rightInt);
        if (TryUnpack(leftValue, rightValue, out float leftFloat, out float rightFloat))
            return (Vb6Value)(leftFloat >= rightFloat);
        if (TryUnpack(leftValue, rightValue, out double leftDouble, out double rightDouble))
            return (Vb6Value)(leftDouble >= rightDouble);
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<object?> VisitVsAnd(VB6Parser.VsAndContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypes(context.valueStmt());
        if (TryUnpack(leftValue, rightValue, out int leftInt, out int rightInt))
            return (Vb6Value)(leftInt & rightInt);
        if (TryUnpack(leftValue, rightValue, out bool leftBool, out bool rightBool))
            return (Vb6Value)(leftBool && rightBool);
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<object?> VisitVsOr(VB6Parser.VsOrContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypes(context.valueStmt());
        if (TryUnpack(leftValue, rightValue, out int leftInt, out int rightInt))
            return (Vb6Value)(leftInt | rightInt);
        if (TryUnpack(leftValue, rightValue, out bool leftBool, out bool rightBool))
            return (Vb6Value)(leftBool || rightBool);
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<object?> VisitVsXor(VB6Parser.VsXorContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypes(context.valueStmt());
        if (TryUnpack(leftValue, rightValue, out int leftInt, out int rightInt))
            return (Vb6Value)(leftInt ^ rightInt);
        if (TryUnpack(leftValue, rightValue, out bool leftBool, out bool rightBool))
            return (Vb6Value)(leftBool ^ rightBool);
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<object?> VisitVsNegation(VB6Parser.VsNegationContext context)
    {
        var value = await EvaluateValue(context.valueStmt());
        if (value.Type == Vb6Value.ValueType.Null)
            return Vb6Value.Null;
        if (TryUnpack(value, out int leftInt))
            return (Vb6Value)(-leftInt);
        if (TryUnpack(value, out float leftFloat))
            return (Vb6Value)(-leftFloat);
        if (TryUnpack(value, out double leftDouble))
            return (Vb6Value)(-leftDouble);
        if (TryUnpack(value, out bool leftBool))
            return (Vb6Value)(!leftBool);
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<object?> VisitVsNot(VB6Parser.VsNotContext context)
    {
        var value = await EvaluateValue(context.valueStmt());
        if (value.Type == Vb6Value.ValueType.Null)
            return Vb6Value.Null;
        if (TryUnpack(value, out int leftInt))
            return (Vb6Value)(~leftInt);
        if (TryUnpack(value, out bool leftBool))
            return (Vb6Value)(!leftBool);
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<object?> VisitVsEqv(VB6Parser.VsEqvContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypesOrNull(context.valueStmt());
        if (leftValue.Type == Vb6Value.ValueType.Null || rightValue.Type == Vb6Value.ValueType.Null)
            return Vb6Value.Null;
        if (TryUnpack(leftValue, rightValue, out int leftInt, out int rightInt))
            return (Vb6Value)(Eqv(leftInt, rightInt));
        if (TryUnpack(leftValue, rightValue, out bool leftBool, out bool rightBool))
            return (Vb6Value)(leftBool == rightBool);
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<object?> VisitVsImp(VB6Parser.VsImpContext context)
    {
        var (leftValue, rightValue) = await GetTwoValuesSameTypesOrNull(context.valueStmt());
        if (leftValue.Type == Vb6Value.ValueType.Null &&
            rightValue.Type == Vb6Value.ValueType.Null)
            return Vb6Value.Null;
        if (leftValue.Type == Vb6Value.ValueType.Null && TryUnpack(rightValue, out bool rbool))
            return rbool ? (Vb6Value)true : Vb6Value.Null;
        if (rightValue.Type == Vb6Value.ValueType.Null && TryUnpack(leftValue, out bool lbool))
            return lbool ? Vb6Value.Null : (Vb6Value)true;
        if (TryUnpack(leftValue, rightValue, out bool leftBool, out bool rightBool))
            return (Vb6Value)(!leftBool || rightBool);
        if (TryUnpack(leftValue, rightValue, out int leftint, out int rightint))
            return (Vb6Value)(Imp(leftint, rightint));
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override Task<object?> VisitVsAddressOf(VB6Parser.VsAddressOfContext context) => throw new NotImplementedException("ADDRESSOF is not implemented");

    public override async Task<object?> VisitVsStruct(VB6Parser.VsStructContext context)
    {
        if (context.valueStmt().Length != 1)
            throw new NotImplementedException("Only single element supported");

        return await Visit(context.valueStmt(0));
    }

    // VB7 M6 phase 2: read a member of a class instance (`obj.Field`,
    // `obj.Prop`, `obj.Method()` / `obj.Method` as a value). `args` is
    // null for a member read without parentheses; with arguments it is a
    // method call (or an indexed Property Get). A Sub used as a value is
    // a VB6 compile error; a missing or private member is error 438.
    private async Task<Vb6Value> ReadClassMember(VBClassInstance instance, string memberName,
        List<CallArg>? args, VB6Parser.VsICSContext context)
    {
        var allowPrivate = CurrentClass != null && CurrentClass == instance.Definition;
        var resolvedName = instance.Definition.ResolveMemberName(memberName, interpreter.ExecutionContext.ClassRegistry);
        var owner = instance.Definition.Owner;
        if (args == null)
        {
            // A public field.
            var field = instance.Definition.FindField(memberName);
            if (field != null && VBClassDefinition.IsReachable(field.IsPublic, allowPrivate))
                return instance.GetField(memberName);
            // A Property Get with no arguments.
            if (instance.Definition.TryGetPropertyGet(resolvedName, out var propGet)
                && VBClassDefinition.IsReachable(propGet.IsPublic, allowPrivate))
            {
                return await owner.InvokeProcedure(propGet, [], this, instance)
                    ?? new Vb6Value(Vb6Value.ValueType.EmptyVariant);
            }
            // A zero-argument Function called without parentheses.
            if (instance.Definition.PrePass.Procedures.TryGetValue(resolvedName, out var func)
                && func.Kind == VBProcedureKind.Function
                && VBClassDefinition.IsReachable(func.IsPublic, allowPrivate))
            {
                return await owner.InvokeProcedure(func, [], this, instance)
                    ?? new Vb6Value(Vb6Value.ValueType.EmptyVariant);
            }
            throw new VBMethodOrDataMemberNotFoundException(memberName, Vb6Value.ValueType.ClassInstance);
        }
        // A method call (Sub or Function), or an indexed Property Get.
        if (instance.Definition.PrePass.Procedures.TryGetValue(resolvedName, out var proc)
            && proc.Kind is VBProcedureKind.Sub or VBProcedureKind.Function
            && VBClassDefinition.IsReachable(proc.IsPublic, allowPrivate))
        {
            if (proc.Kind == VBProcedureKind.Sub)
                throw new VBCompileErrorException($"Sub '{memberName}' cannot be used as a value (a Function was expected)");
            return await owner.InvokeProcedure(proc, args, this, instance)
                ?? new Vb6Value(Vb6Value.ValueType.EmptyVariant);
        }
        if (instance.Definition.TryGetPropertyGet(resolvedName, out var indexedPropGet)
            && VBClassDefinition.IsReachable(indexedPropGet.IsPublic, allowPrivate))
        {
            return await owner.InvokeProcedure(indexedPropGet, args, this, instance)
                ?? new Vb6Value(Vb6Value.ValueType.EmptyVariant);
        }
        throw new VBMethodOrDataMemberNotFoundException(memberName, Vb6Value.ValueType.ClassInstance);
    }

    public override async Task<object?> VisitVsNew(VB6Parser.VsNewContext context)
    {
        // VB7 M6 phase 2: `New <ClassName>` creates a class instance (and
        // runs Class_Initialize). VB6 has no constructor arguments, so
        // `New Foo(...)` with arguments is a compile error.
        if (context.valueStmt() is VB6Parser.VsICSContext ics)
        {
            var inStmt = ics.implicitCallStmt_InStmt();
            if (inStmt.iCS_S_VariableOrProcedureCall() is { } varCall
                && varCall.dictionaryCallStmt() == null && varCall.typeHint() == null)
            {
                var className = varCall.ambiguousIdentifier().GetText();
                return new Vb6Value(await interpreter.NewClassInstance(className));
            }
            // `New MyClass()` with empty parentheses: same as `New MyClass`.
            if (inStmt.iCS_S_ProcedureOrArrayCall() is { } procCall
                && procCall.ambiguousIdentifier() != null
                && procCall.argsCall().Length == 0)
            {
                var className = procCall.ambiguousIdentifier().GetText();
                return new Vb6Value(await interpreter.NewClassInstance(className));
            }
        }
        throw new VBCompileErrorException("New requires a class name (constructor arguments are not supported)");
    }

    public override Task<object?> VisitVsTypeOf(VB6Parser.VsTypeOfContext context) => throw new NotImplementedException("TypeOf is not implemented");

    public override Task<object?> VisitVsAssign(VB6Parser.VsAssignContext context) => throw new NotImplementedException("Assign is not implemented");

    // VB7 M2 phase 3a: VB6 Like pattern matching. `*` matches any run of
    // characters (including none), `?` any single character, `#` any
    // single digit, `[charlist]` a listed character or range (`a-z`),
    // `[!charlist]` any character not listed. Case handling follows the
    // module's Option Compare mode. Null propagates, like `=`.
    public override async Task<object?> VisitVsLike(VB6Parser.VsLikeContext context)
    {
        var (leftValue, rightValue) = await GetTwoValues(context.valueStmt());
        if (leftValue.IsNull || rightValue.IsNull)
            return Vb6Value.Null;
        var input = leftValue.Value?.ToString() ?? "";
        var pattern = rightValue.Value?.ToString() ?? "";
        return new Vb6Value(LikeMatches(input, pattern, interpreter.TextCompare));
    }

    private static bool LikeMatches(string input, string pattern, bool textCompare)
    {
        var memo = new Dictionary<(int, int), bool>();
        return Match(0, 0);

        bool Match(int si, int pi)
        {
            if (memo.TryGetValue((si, pi), out var cached))
                return cached;
            bool result;
            if (pi == pattern.Length)
                result = si == input.Length;
            else if (pattern[pi] == '*')
            {
                // Collapse a run of '*' (equivalent to one) and try every split.
                var nextPi = pi;
                while (nextPi < pattern.Length && pattern[nextPi] == '*')
                    nextPi++;
                result = false;
                for (var k = si; k <= input.Length && !result; k++)
                    result = Match(k, nextPi);
            }
            else if (si == input.Length)
                result = false;
            else if (pattern[pi] == '?')
                result = Match(si + 1, pi + 1);
            else if (pattern[pi] == '#')
                result = char.IsDigit(input[si]) && Match(si + 1, pi + 1);
            else if (pattern[pi] == '[')
            {
                if (TryParseCharList(pattern, pi, textCompare, out var length, out var matches))
                    result = matches(input[si]) && Match(si + 1, pi + length);
                else
                    // Unterminated '[': treat it as a literal '['.
                    result = CharsEqual(input[si], '[', textCompare) && Match(si + 1, pi + 1);
            }
            else
                result = CharsEqual(input[si], pattern[pi], textCompare) && Match(si + 1, pi + 1);
            memo[(si, pi)] = result;
            return result;
        }
    }

    private static bool CharsEqual(char a, char b, bool textCompare) =>
        textCompare ? char.ToLowerInvariant(a) == char.ToLowerInvariant(b) : a == b;

    // Parse `[charlist]` / `[!charlist]` at pattern[start]. On success
    // returns the length of the bracket expression and a predicate for one
    // input character. A ']' as the first list character is a literal
    // member; '-' between two characters is a range; anything else is a
    // literal member. Returns false for an unterminated '['.
    private static bool TryParseCharList(string pattern, int start, bool textCompare,
        out int length, out Func<char, bool> matches)
    {
        length = 0;
        matches = _ => false;
        var i = start + 1;
        var negated = false;
        if (i < pattern.Length && pattern[i] == '!')
        {
            negated = true;
            i++;
        }
        var items = new List<(char from, char to)>();
        var first = true;
        while (i < pattern.Length)
        {
            if (pattern[i] == ']' && !first)
            {
                length = i - start + 1;
                var captured = items;
                matches = c =>
                {
                    var inside = false;
                    foreach (var (from, to) in captured)
                    {
                        if (textCompare)
                        {
                            if (char.ToLowerInvariant(c) >= char.ToLowerInvariant(from) &&
                                char.ToLowerInvariant(c) <= char.ToLowerInvariant(to))
                            {
                                inside = true;
                                break;
                            }
                        }
                        else if (c >= from && c <= to)
                        {
                            inside = true;
                            break;
                        }
                    }
                    return negated ? !inside : inside;
                };
                return true;
            }
            if (i + 2 < pattern.Length && pattern[i + 1] == '-' && pattern[i + 2] != ']')
            {
                items.Add((pattern[i], pattern[i + 2]));
                i += 3;
            }
            else
            {
                items.Add((pattern[i], pattern[i]));
                i++;
            }
            first = false;
        }
        return false;
    }

    public override async Task<object?> VisitVsIs(VB6Parser.VsIsContext context)
    {
        // VB7 M6 phase 2: `x Is y` / `x Is Nothing` compares object
        // references (class instances, .NET objects, controls). Two
        // variables holding the same instance are Is-equal; a Nothing
        // variable Is Nothing. `Is` on non-object values is a type
        // mismatch, as in VB6.
        var left = await EvaluateValue(context.valueStmt(0));
        var right = await EvaluateValue(context.valueStmt(1));
        if (!IsObjectValue(left) || !IsObjectValue(right))
            throw new VBRunTimeException(context, VBStandardError.TypeMismatch, "Is requires object references");
        return new Vb6Value(ReferenceEquals(left.Value, right.Value));
    }

    private static bool IsObjectValue(Vb6Value value) =>
        value.Type == Vb6Value.ValueType.ClassInstance
        || value.Type == Vb6Value.ValueType.Nothing
        || value.Type == Vb6Value.ValueType.CSharpProxyObject
        || value.Type == Vb6Value.ValueType.Control;

    public override async Task<object?> VisitVsMid(VB6Parser.VsMidContext context)
    {
        var args = await EvaluateCallArgs(context.midStmt().argsCall());
        return await interpreter.BuiltIns.EvaluateBuiltInFunction("Mid", args);
    }

    private static int Eqv(int expression1, int expression2) => ~(expression1 ^ expression2);
    private static int Imp(int expression1, int expression2) => ~expression1 | expression2;


    public override async Task<object?> VisitBlockStmt(VB6Parser.BlockStmtContext context)
    {
        return await base.VisitBlockStmt(context);
    }
}