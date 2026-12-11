using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Antlr4.Runtime.Tree;
using Avalonia.Controls;
using AvaloniaVisualBasic.Runtime.AvaloniaInterop;
using AvaloniaVisualBasic.Runtime.BuiltinControls;
using AvaloniaVisualBasic.Runtime.Components;

#pragma warning disable CS1998 // Async method lacks 'await' operators and will run synchronously

namespace AvaloniaVisualBasic.Runtime.Interpreter;

public partial class StatementExecutor : VB6Visitor<Task<ControlFlow>>
{
    private readonly BasicInterpreter interpreter;
    private readonly ExecutionEnvironment currentEnv;

    // VB7 M6 phase 2: the class instance the currently executing
    // procedure runs on (null for module-level procedures), and its
    // definition. Set by BasicInterpreter.InvokeProcedure; used for `Me`,
    // for RaiseEvent on the instance, and to allow a class's own methods
    // to reach its private members.
    public VBClassInstance? CurrentInstance { get; set; }
    public VBClassDefinition? CurrentClass { get; set; }
    // VB7 M6 phase 2: the procedure currently executing (null at module
    // level). Used so `Set <Name> = ...` inside a Function / Property
    // Get body assigns its return variable instead of invoking a
    // same-named Property Set.
    public VBProcedure? CurrentProcedure { get; set; }

    private ExpressionExecutor expressionExecutor
    {
        get
        {
            var executor = new ExpressionExecutor(interpreter, currentEnv);
            executor.WithStack = withStack;
            executor.CurrentInstance = CurrentInstance;
            executor.CurrentClass = CurrentClass;
            return executor;
        }
    }

    // VB7 M2: `With` block stack for this procedure. The innermost With
    // object is at the end of the list.
    private readonly List<Vb6Value> withStack = new();

    // VB7 M2: On Error handler state, per procedure (one StatementExecutor
    // is created per Execute/ExecuteSub call, so this is per-procedure, as
    // in VB6). The Err object itself lives on the interpreter (shared).
    private enum ErrorHandlerMode { None, ResumeNext, GoToLabel }
    private ErrorHandlerMode errorHandlerMode;
    private string? errorHandlerLabel;
    // True while the handler block is running (after a GoTo jump). While
    // true, a further error propagates instead of re-entering the handler,
    // until Resume / a new On Error statement runs.
    private bool handlingError;
    // Index, within the outermost block, of the statement that raised the
    // error currently being handled (-1 when none).
    private int lastErrorStatementIndex = -1;
    // Target index requested by a Resume statement, consumed by the
    // outermost block loop.
    private int resumeTargetIndex = -1;
    // Label requested by `Resume <label>` (null for Resume / Resume Next).
    private string? resumeLabel;
    // Nesting depth of VisitBlock calls for this executor. Only the
    // outermost block (depth 1) does error handling; nested blocks (If /
    // For / Do / With bodies) let errors propagate to it, so Resume
    // re-executes the whole top-level statement that failed.
    private int blockDepth;

    public StatementExecutor(BasicInterpreter interpreter,
        ExecutionEnvironment currentEnv)
    {
        this.interpreter = interpreter;
        this.currentEnv = currentEnv;
    }

    public override async Task<ControlFlow> VisitBlock(VB6Parser.BlockContext context)
    {
        blockDepth++;
        try
        {
            if (blockDepth == 1)
                return await VisitBlockWithErrorHandling(context);
            return await VisitBlockPlain(context);
        }
        finally
        {
            blockDepth--;
        }
    }

    private async Task<ControlFlow> VisitBlockPlain(VB6Parser.BlockContext context)
    {
        foreach (var stmt in context.blockStmt())
        {
            var ret = await Visit(stmt);
            if (ret != ControlFlow.Nothing)
                return ret;
        }

        return ControlFlow.Nothing;
    }

    // VB7 M2: the outermost block of a procedure, with On Error handling.
    // A VBRunTimeException (or a mapped .NET exception) raised by a
    // statement is caught here when a handler is active and we are not
    // already inside the handler. Compile errors (VBCompileErrorException)
    // and NotImplementedException are never caught: those are not runtime
    // errors in VB6 either.
    private async Task<ControlFlow> VisitBlockWithErrorHandling(VB6Parser.BlockContext context)
    {
        var stmts = context.blockStmt();
        var labels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var labelIndex = 0; labelIndex < stmts.Length; labelIndex++)
        {
            if (stmts[labelIndex].lineLabel() is { } lineLabel)
                labels[lineLabel.ambiguousIdentifier().GetText()] = labelIndex;
        }

        var i = 0;
        while (i < stmts.Length)
        {
            ControlFlow ret;
            try
            {
                ret = await Visit(stmts[i]);
            }
            catch (Exception ex) when (IsRuntimeError(ex))
            {
                if (handlingError || errorHandlerMode == ErrorHandlerMode.None)
                {
                    // An unhandled runtime error escapes as a
                    // VBRunTimeException with the VB6 error number, never
                    // as the raw .NET exception (e.g. DivideByZeroException
                    // becomes run-time error 11).
                    if (ex is VBRunTimeException or VBErrorRaisedException)
                        throw;
                    var (unhandledNumber, unhandledDescription) = MapRuntimeError(ex);
                    throw new VBRunTimeException(context,
                        new VBStandardError(unhandledNumber, unhandledDescription));
                }
                var (number, description) = MapRuntimeError(ex);
                interpreter.ErrorState.Set(number, description);
                lastErrorStatementIndex = i;
                if (errorHandlerMode == ErrorHandlerMode.ResumeNext)
                {
                    i++;
                    continue;
                }
                // GoTo label: jump to the label; the label statement itself
                // is a no-op (VisitLineLabel), execution continues after it.
                if (errorHandlerLabel == null || !labels.TryGetValue(errorHandlerLabel, out var labelIndex))
                    throw new VBCompileErrorException($"Label '{errorHandlerLabel}' not defined");
                handlingError = true;
                i = labelIndex;
                continue;
            }

            if (ret == ControlFlow.Resume)
            {
                // VisitResumeStmt stored the target index (or label). Resume
                // clears Err.
                interpreter.ErrorState.Clear();
                handlingError = false;
                lastErrorStatementIndex = -1;
                if (resumeLabel != null)
                {
                    if (!labels.TryGetValue(resumeLabel, out var labelIndex))
                        throw new VBCompileErrorException($"Label '{resumeLabel}' not defined");
                    i = labelIndex;
                    resumeLabel = null;
                }
                else
                {
                    i = resumeTargetIndex;
                }
                resumeTargetIndex = -1;
                continue;
            }
            if (ret != ControlFlow.Nothing)
                return ret;
            i++;
        }

        return ControlFlow.Nothing;
    }

    private static bool IsRuntimeError(Exception ex) => ex is VBRunTimeException
        or VBErrorRaisedException
        or DivideByZeroException
        or IndexOutOfRangeException
        or ArgumentOutOfRangeException
        or OverflowException
        or FileNotFoundException
        or DirectoryNotFoundException
        or UnauthorizedAccessException
        or IOException;

    // Maps a caught exception to the (Err.Number, Err.Description) VB6
    // reports for it.
    private static (int Number, string Description) MapRuntimeError(Exception ex)
    {
        switch (ex)
        {
            case VBErrorRaisedException raised:
                return (raised.Number, raised.Description);
            case VBRunTimeException runtime when runtime.Error.ErrNo != 0:
                return (runtime.Error.ErrNo, runtime.Error.Description);
            case VBRunTimeException runtime:
                return (0, runtime.Message);
            case DivideByZeroException:
                return (11, "Division by zero");
            case IndexOutOfRangeException:
                return (9, "Subscript out of range");
            // VB7 M3 phase 1: list-control methods (AddItem/RemoveItem with
            // a bad index) raise this; VB6 reports error 381.
            case ArgumentOutOfRangeException:
                return (381, "Invalid property array index");
            case OverflowException:
                return (6, "Overflow");
            case FileNotFoundException:
                return (53, "File not found");
            case DirectoryNotFoundException:
                return (76, "Path not found");
            case UnauthorizedAccessException:
                return (70, "Permission denied");
            case IOException:
                return (57, "Device I/O error");
            default:
                return (5, ex.Message);
        }
    }

    public override async Task<ControlFlow> VisitAppActivateStmt(VB6Parser.AppActivateStmtContext context)
    {
        throw new NotImplementedException("AppActivate not implemented");
    }

    public override async Task<ControlFlow> VisitAttributeStmt(VB6Parser.AttributeStmtContext context)
    {
        // VB7 M6 phase 1: `Attribute VB_Name = "..."` header lines carry
        // no runtime meaning for the interpreter; accept and ignore them
        // (see also PrePass, which ignores them at compile time).
        return ControlFlow.Nothing;
    }

    public override async Task<ControlFlow> VisitBeepStmt(VB6Parser.BeepStmtContext context)
    {
        throw new NotImplementedException("Beep not implemented");
    }

    public override async Task<ControlFlow> VisitChDirStmt(VB6Parser.ChDirStmtContext context)
    {
        var dir = await expressionExecutor.EvaluateValue(context.valueStmt());
        if (TryUnpack(dir, out string str))
            Environment.CurrentDirectory = str;
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<ControlFlow> VisitChDriveStmt(VB6Parser.ChDriveStmtContext context)
    {
        var drive = await expressionExecutor.EvaluateValue(context.valueStmt());
        if (TryUnpack(drive, out string str))
            Environment.CurrentDirectory = str;
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<ControlFlow> VisitCloseStmt(VB6Parser.CloseStmtContext context)
    {
        // VB7 M2: Close [#n[, #m...]] — no file numbers means close all.
        if (context.valueStmt().Length == 0)
        {
            interpreter.FileIO.CloseAll();
            return ControlFlow.Nothing;
        }
        foreach (var valueStmt in context.valueStmt())
        {
            var number = AsType<int>(await expressionExecutor.EvaluateValue(valueStmt));
            interpreter.FileIO.Close(number);
        }
        return ControlFlow.Nothing;
    }

    // VB7 M2: Const defines named constants at the point where the statement
    // executes (top level or inside a Sub/Function). Limitation: a constant
    // used before its Const statement (e.g. as a Dim bound earlier in the
    // module) is not yet defined, and re-assignment is not yet blocked.
    public override async Task<ControlFlow> VisitConstStmt(VB6Parser.ConstStmtContext context)
    {
        foreach (var subStmt in context.constSubStmt())
        {
            if (subStmt.typeHint() != null)
                throw new NotImplementedException("Const type hints not implemented");
            var value = await expressionExecutor.EvaluateValue(subStmt.valueStmt());
            interpreter.ExecutionContext.AllocVariable(currentEnv, subStmt.ambiguousIdentifier().GetText(), value);
        }
        return ControlFlow.Nothing;
    }

    public override async Task<ControlFlow> VisitDateStmt(VB6Parser.DateStmtContext context)
    {
        throw new NotImplementedException("Date not implemented");
    }

    public override async Task<ControlFlow> VisitDeleteSettingStmt(VB6Parser.DeleteSettingStmtContext context)
    {
        throw new NotImplementedException("DeleteSetting not implemented");
    }

    public override async Task<ControlFlow> VisitDeftypeStmt(VB6Parser.DeftypeStmtContext context)
    {
        throw new NotImplementedException("Deftype not implemented");
    }

    public override async Task<ControlFlow> VisitDoBlockLoop(VB6Parser.DoBlockLoopContext context)
    {
        while (true)
        {
            var result = await Visit(context.block());
            if (result == ControlFlow.ExitDo)
                return ControlFlow.Nothing;
            if (result == ControlFlow.ContinueDo)
                continue;
            if (result != ControlFlow.Nothing)
                return result;
        }
    }

    public override async Task<ControlFlow> VisitDoBlockWhileLoop(VB6Parser.DoBlockWhileLoopContext context)
    {
        var until = context.UNTIL() != null;
        while (true)
        {
            var result = await Visit(context.block());
            if (result == ControlFlow.ExitDo)
                return ControlFlow.Nothing;
            if (result == ControlFlow.ContinueDo)
                continue;
            if (result != ControlFlow.Nothing)
                return result;

            var condition = await expressionExecutor.EvaluateValue(context.valueStmt());
            bool conditionMet;
            if (TryUnpack(condition, out bool b))
                conditionMet = b;
            else if (TryUnpack(condition, out int i))
                conditionMet = i != 0;
            else if (condition.IsNull)
                conditionMet = false;
            else
                throw new VBRunTimeException(context, VBStandardError.TypeMismatch);

            if (until && conditionMet)
                return ControlFlow.Nothing;

            if (!until && !conditionMet)
                return ControlFlow.Nothing;
        }
    }

    public override async Task<ControlFlow> VisitDoWhileBlockLoop(VB6Parser.DoWhileBlockLoopContext context)
    {
        var until = context.UNTIL() != null;
        while (true)
        {
            var condition = await expressionExecutor.EvaluateValue(context.valueStmt());
            bool conditionMet;
            if (TryUnpack(condition, out bool b))
                conditionMet = b;
            else if (TryUnpack(condition, out int i))
                conditionMet = i != 0;
            else if (condition.IsNull)
                conditionMet = false;
            else
                throw new VBRunTimeException(context, VBStandardError.TypeMismatch);

            if (until && conditionMet)
                return ControlFlow.Nothing;

            if (!until && !conditionMet)
                return ControlFlow.Nothing;

            var result = await Visit(context.block());
            if (result == ControlFlow.ExitDo)
                return ControlFlow.Nothing;
            if (result == ControlFlow.ContinueDo)
                continue;
            if (result != ControlFlow.Nothing)
                return result;

        }
    }

    public override async Task<ControlFlow> VisitEndStmt(VB6Parser.EndStmtContext context)
    {
        throw new NotImplementedException("End not implemented");
    }

    public override async Task<ControlFlow> VisitEraseStmt(VB6Parser.EraseStmtContext context)
    {
        // VB7 M2: Erase arr[, arr2...]
        //  - fixed-size array: every element is reset to its default value.
        //  - dynamic array (declared `Dim a()` with no bounds): the array
        //    is deallocated (becomes undefined, like a fresh `Dim a()`).
        foreach (var valueStmt in context.valueStmt())
        {
            var name = valueStmt.GetText();
            if (!interpreter.ExecutionContext.TryGetVariable(currentEnv, name, out var value))
                throw new VBCompileErrorException("Unknown variable " + name);
            if (!value.Type.IsArray || value.Value is not VBArray array)
                throw new VBRunTimeException(context, VBStandardError.TypeMismatch, $"'{name}' is not an array");
            if (!array.IsDefined)
                continue; // already deallocated
            var firstElement = array.GetValue(array.FirstIndex());
            var defaultValue = new Vb6Value(firstElement.Type);
            if (array.IsFixedSize)
            {
                array.ResetAll(defaultValue);
            }
            else
            {
                // Dynamic array: deallocate. Keep the element type so a
                // later ReDim works.
                interpreter.ExecutionContext.TryUpdateVariable(currentEnv, name,
                    new Vb6Value(value.Type));
            }
        }
        return ControlFlow.Nothing;
    }

    public override async Task<ControlFlow> VisitErrorStmt(VB6Parser.ErrorStmtContext context)
    {
        // VB7 M2: `Error n` raises runtime error n. A string argument is
        // not supported (VB6's Error statement takes a number here).
        var value = await expressionExecutor.EvaluateValue(context.valueStmt());
        if (!TryUnpack(value, out int number))
            throw new VBRunTimeException(context, VBStandardError.TypeMismatch, "Error statement requires an error number");
        throw new VBErrorRaisedException(number, VBErrorDescriptions.Lookup(number));
    }

    public override async Task<ControlFlow> VisitContinueStmt(VB6Parser.ContinueStmtContext context)
    {
        if (context.CONTINUE_DO() != null)
            return ControlFlow.ContinueDo;
        throw new NotImplementedException("Unexpected " + context);
    }

    public override async Task<ControlFlow> VisitExitStmt(VB6Parser.ExitStmtContext context)
    {
        if (context.EXIT_DO() != null)
            return ControlFlow.ExitDo;
        if (context.EXIT_FOR() != null)
            return ControlFlow.ExitFor;
        if (context.EXIT_FUNCTION() != null)
            return ControlFlow.ExitFunction;
        if (context.EXIT_PROPERTY() != null)
            return ControlFlow.ExitProperty;
        if (context.EXIT_SUB() != null)
            return ControlFlow.ExitSub;
        throw new NotImplementedException("Unexpected " + context);
    }

    private void ThrowIfTypeHint(VB6Parser.TypeHintContext? typeHintContext)
    {
        if (typeHintContext != null)
            throw new NotImplementedException("Type hints not supported");
    }

    public override async Task<ControlFlow> VisitECS_ProcedureCall(VB6Parser.ECS_ProcedureCallContext context)
    {
        // VB7 M2 phase 3b: `Call Foo(...)` — a user procedure is invoked
        // with bound arguments (previously the arguments were dropped by
        // ExecuteSub); a builtin called as a statement discards its result.
        var subName = context.ambiguousIdentifier().GetText();
        ThrowIfTypeHint(context.typeHint());
        var callArgs = await expressionExecutor.EvaluateCallArgsDetailed(context.argsCall());
        if (interpreter.TryGetProcedure(subName, out var proc))
        {
            await interpreter.InvokeProcedure(proc, callArgs, expressionExecutor, CurrentInstance);
            return ControlFlow.Nothing;
        }
        if (await expressionExecutor.EvaluateFunction(subName, callArgs.Select(a => a.Value).ToList()) is { } builtIn)
            return ControlFlow.Nothing;
        throw new VBSubOrFunctionNotDefinedException(subName);
    }

    public override async Task<ControlFlow> VisitECS_MemberProcedureCall(VB6Parser.ECS_MemberProcedureCallContext context)
    {
        // VB7 M4 phase 1: `Call obj.Method(...)` — the explicit-Call form
        // of a member procedure call. Mirrors
        // VisitICS_B_MemberProcedureCall (the implicit form, `obj.Method
        // args`); previously unimplemented, which blocked `Call
        // DotNet.Invoke(...)` and `Call DotNet.Call(...)` as statements.
        Vb6Value value;
        if (context.implicitCallStmt_InStmt() is { } baseCall)
            value = await expressionExecutor.EvaluateValue(baseCall);
        else if (withStack.Count > 0)
            value = withStack[^1];
        else
            throw new VBRunTimeException(context, VBStandardError.ObjectVariableOrWithBlockVariableNotSet,
                "Method call with no object (no With block is active)");
        var identifier = context.ambiguousIdentifier().GetText() ?? throw new VBRunTimeException(context, VBStandardError.ObjectRequired, "Empty method identifier");
        if (value.Type == Vb6Value.ValueType.Control && value.Value is VBPictureBox pictureBox
            && await VBGraphics.TryExecuteStatement(pictureBox, identifier, context.argsCall(), expressionExecutor, context))
            return default;
        // VB7 M6 phase 2: `Call obj.Method(...)` on a class instance.
        if (value.Value is VBClassInstance instance)
        {
            await InvokeClassMethodAsStatement(instance, identifier,
                await expressionExecutor.EvaluateCallArgsDetailed(context.argsCall()));
            return default;
        }
        // VB7 M6 phase 2: a method call on a Nothing object variable is
        // run-time error 91, as in VB6.
        if (value.Type == Vb6Value.ValueType.ClassInstance)
            throw new VBRunTimeException(context, VBStandardError.ObjectVariableOrWithBlockVariableNotSet,
                $"Method '{identifier}' called on a Nothing object variable");
        // VB7 M6 phase 3: `Call DotNet.Call(...)` / `Call dict.TryGetValue(...)`
        // go through the detailed path so `ref`/`out` parameters write
        // back into the caller's variables.
        if (value.Value is DotNetBridgeProxy bridgeProxy)
        {
            var detailedArgs = await expressionExecutor.EvaluateCallArgsDetailed(context.argsCall());
            var (_, bridgeWriteBacks) = bridgeProxy.CallWithDetailedArgs(identifier, detailedArgs);
            DotNetBridge.ApplyWriteBacks(interpreter.ExecutionContext, detailedArgs, bridgeWriteBacks);
            return default;
        }
        if (value.Value is DotNetObjectProxy objectProxy)
        {
            var detailedArgs = await expressionExecutor.EvaluateCallArgsDetailed(context.argsCall());
            var (_, memberWriteBacks) = objectProxy.InvokeWithDetailedArgs(identifier, detailedArgs);
            DotNetBridge.ApplyWriteBacks(interpreter.ExecutionContext, detailedArgs, memberWriteBacks);
            return default;
        }
        var callArgs = await expressionExecutor.EvaluateCallArgs(context.argsCall());

        if (value.Type == Vb6Value.ValueType.CSharpProxyObject)
        {
            ((ICSharpProxy)value.Value!).Call(identifier, callArgs);
        }
        else if (value.Type == Vb6Value.ValueType.Control)
        {
            ((Control)value.Value!).Call(identifier, callArgs);
        }
        else
            throw new VBRunTimeException(context, $"Unknown method {identifier} on {value}");

        return default;
    }

    public override async Task<ControlFlow> VisitExplicitCallStmt(VB6Parser.ExplicitCallStmtContext context) => await base.VisitExplicitCallStmt(context);

    public override async Task<ControlFlow> VisitFilecopyStmt(VB6Parser.FilecopyStmtContext context)
    {
        throw new NotImplementedException("Filecopy not implemented");
    }

    public override async Task<ControlFlow> VisitForEachStmt(VB6Parser.ForEachStmtContext context)
    {
        throw new NotImplementedException("ForEach not implemented");
    }

    public override async Task<ControlFlow> VisitForNextStmt(VB6Parser.ForNextStmtContext context)
    {
        var variable = context.iCS_S_VariableOrProcedureCall().GetText();
        if (context.typeHint().Length != 0)
            throw new NotImplementedException("TypeHints not implemented");
        if (context.asTypeClause() != null)
            throw new NotImplementedException("asTypeClause not implemented");
        var from = await expressionExecutor.EvaluateValue(context.valueStmt(0));
        var to = await expressionExecutor.EvaluateValue(context.valueStmt(1));
        var step = context.valueStmt(2) is { } stepStmt ?
            await expressionExecutor.EvaluateValue(stepStmt)
            : 1;

        if (!expressionExecutor.TryUnpack(from, out int fromInt) ||
            !expressionExecutor.TryUnpack(to, out int toInt) ||
            !expressionExecutor.TryUnpack(step, out int stepInt))
            throw new VBRunTimeException(context,$"from/to/step is not an integer");

        if (!interpreter.ExecutionContext.TryGetVariable(currentEnv, variable, out _))
            interpreter.ExecutionContext.AllocVariable(currentEnv, variable, 0);

        interpreter.ExecutionContext.TryUpdateVariable(currentEnv, variable, fromInt);

        if (stepInt > 0 && fromInt > toInt)
            return default;
        if (stepInt < 0 && fromInt < toInt)
            return default;

        var block = context.block();
        for (int i = fromInt; i != toInt; i += stepInt)
        {
            var ret = await Visit(block);
            if (ret == ControlFlow.ExitFor)
                return ControlFlow.Nothing;
            if (ret != ControlFlow.Nothing)
                return ret;
            interpreter.ExecutionContext.TryUpdateVariable(currentEnv, variable, i + stepInt);
        }
        var ret2 = await Visit(block);
        if (ret2 == ControlFlow.ExitFor)
            return ControlFlow.Nothing;
        if (ret2 != ControlFlow.Nothing)
            return ret2;
        interpreter.ExecutionContext.TryUpdateVariable(currentEnv, variable, toInt + stepInt);

        return default;
    }

    public override async Task<ControlFlow> VisitGetStmt(VB6Parser.GetStmtContext context)
    {
        throw new NotImplementedException("Get not implemented");
    }

    public override async Task<ControlFlow> VisitGoSubStmt(VB6Parser.GoSubStmtContext context)
    {
        throw new NotImplementedException("GoSub not implemented");
    }

    public override async Task<ControlFlow> VisitGoToStmt(VB6Parser.GoToStmtContext context)
    {
        throw new NotImplementedException("GoTo not implemented");
    }

    public override async Task<ControlFlow> VisitBlockIfThenElse(VB6Parser.BlockIfThenElseContext context)
    {
        var val = await expressionExecutor.EvaluateValue(context.ifBlockStmt().ifConditionStmt().valueStmt());
        if (val.Type != Vb6Value.ValueType.Boolean)
            throw new VBRunTimeException(context, "IF doesn't contain a bool expression");
        if (val.Value is true)
            return await Visit(context.ifBlockStmt().block());
        else
        {
            bool matched = false;
            foreach (var elseIf in context.ifElseIfBlockStmt())
            {
                val = await expressionExecutor.EvaluateValue(elseIf.ifConditionStmt().valueStmt());
                if (val.Type != Vb6Value.ValueType.Boolean)
                    throw new VBRunTimeException(context, "IF doesn't contain a bool expression");
                if (val.Value is true)
                {
                    return await Visit(elseIf.block());
                }
            }

            if (!matched)
            {
                if (context.ifElseBlockStmt() != null)
                {
                    return await Visit(context.ifElseBlockStmt().block());
                }
            }
        }

        return default;
    }

    public override async Task<ControlFlow> VisitInlineIfThenElse(VB6Parser.InlineIfThenElseContext context)
    {
        var condition = await expressionExecutor.EvaluateValue(context.ifConditionStmt());
        if (TryUnpack(condition, out bool conditionMet))
        {
            if (conditionMet)
                return await Visit(context.blockStmt(0));
            else
            {
                if (context.blockStmt(1) is { } @else)
                    return await Visit(@else);
            }

            return ControlFlow.Nothing;
        }
        else
            throw new VBRunTimeException(context, VBStandardError.TypeMismatch);
    }

    public override async Task<ControlFlow> VisitImplementsStmt(VB6Parser.ImplementsStmtContext context)
    {
        throw new NotImplementedException("Implements not implemented");
    }

    public override async Task<ControlFlow> VisitInputStmt(VB6Parser.InputStmtContext context)
    {
        // VB7 M2: Input #n, var[, var...] — read comma-separated values.
        var fileNumber = AsType<int>(await expressionExecutor.EvaluateValue(context.valueStmt(0)));
        var values = interpreter.FileIO.Input(fileNumber, context.valueStmt().Length - 1, context);
        for (var i = 1; i < context.valueStmt().Length; i++)
        {
            var target = context.valueStmt(i).GetText();
            if (!interpreter.ExecutionContext.TryUpdateVariable(currentEnv, target, values[i - 1]))
                throw new VBRunTimeException(context, VBStandardError.ObjectRequired, "Variable " + target + " is not declared");
        }
        return ControlFlow.Nothing;
    }

    public override async Task<ControlFlow> VisitKillStmt(VB6Parser.KillStmtContext context)
    {
        throw new NotImplementedException("Kill not implemented");
    }

    public override async Task<ControlFlow> VisitLetStmt(VB6Parser.LetStmtContext context)
    {
        var value = await expressionExecutor.EvaluateValue(context.valueStmt());

        if (context.PLUS_EQ() != null || context.MINUS_EQ() != null)
            throw new NotImplementedException("+-/-= not implemented in variable assignment");

        if (context.implicitCallStmt_InStmt().iCS_S_VariableOrProcedureCall() is { } varOrProcCall)
        {
            var identifier = varOrProcCall.GetText() ?? throw new VBRunTimeException(context, VBStandardError.ObjectRequired, "Null variable name");
            // VB7 M2 phase 3a: a whole-UDT assignment (`p2 = p1`) copies
            // the fields instead of aliasing the value.
            if (value.Value is VBUserType udtValue)
                value = new Vb6Value(udtValue.Clone());
            if (!interpreter.ExecutionContext.TryUpdateVariable(currentEnv, identifier, value))
            {
                // VB7 M2 phase 3b: assigning to a Property Let name
                // invokes the property procedure with the assigned value
                // as its argument (`Count = 5`).
                if (interpreter.PrePass.PropertyLets.TryGetValue(identifier, out var propertyLet))
                {
                    await interpreter.InvokeProcedure(propertyLet,
                        new List<CallArg> { CallArg.FromValue(value) }, expressionExecutor, CurrentInstance);
                    return ControlFlow.Nothing;
                }
                throw new VBRunTimeException(context, VBStandardError.ObjectRequired, "Variable " + identifier + " is not declared");
            }

            return ControlFlow.Nothing;
        }
        else if (context.implicitCallStmt_InStmt().iCS_S_MembersCall() is { } membersCall)
        {
            if (membersCall.dictionaryCallStmt() != null ||
                membersCall.iCS_S_ProcedureOrArrayCall() != null)
                throw new NotImplementedException("dict or procorarray not supported yet");
            // VB7 M2: the base object is either a named variable, the Err
            // object, or (for `.Member = ...` inside With) the With object.
            Vb6Value variable;
            string identifier;
            if (membersCall.iCS_S_VariableOrProcedureCall() is { } memberBaseCall)
            {
                identifier = memberBaseCall.ambiguousIdentifier().GetText() ?? throw new VBRunTimeException(context, VBStandardError.ObjectRequired, "Null variable name");
                if (string.Equals(identifier, "Err", StringComparison.OrdinalIgnoreCase))
                {
                    variable = new Vb6Value(new VBErrObject(interpreter.ErrorState));
                }
                // VB7 M6 phase 2: `Me.Member = ...` inside a class method.
                else if (string.Equals(identifier, "Me", StringComparison.OrdinalIgnoreCase))
                {
                    if (CurrentInstance == null)
                        throw new VBCompileErrorException("Me is only valid inside a class module");
                    variable = new Vb6Value(CurrentInstance);
                }
                else if (!interpreter.ExecutionContext.TryGetVariable(currentEnv, identifier, out variable))
                    throw new VBRunTimeException(context, VBStandardError.ObjectRequired, "Can't find variable " + identifier);
            }
            else if (withStack.Count > 0)
            {
                identifier = "(With)";
                variable = withStack[^1];
            }
            else
                throw new VBRunTimeException(context, VBStandardError.ObjectVariableOrWithBlockVariableNotSet,
                    "Member assignment with no object (no With block is active)");

            if (membersCall.iCS_S_MemberCall().Length != 1)
                throw new NotImplementedException("Only single member call (single dot) is supported as of now");

            // VB7 M6 phase 2: member assignment on a class instance
            // (`obj.Prop = v`, `obj.Item(i) = v`, `Me.Prop = v`). A
            // Nothing instance is run-time error 91, as in VB6.
            if (variable.Value is VBClassInstance classInstance)
            {
                await AssignClassMember(classInstance, membersCall.iCS_S_MemberCall()[0], value, context);
                return ControlFlow.Nothing;
            }
            if (variable.Type == Vb6Value.ValueType.ClassInstance)
                throw new VBRunTimeException(context, VBStandardError.ObjectVariableOrWithBlockVariableNotSet,
                    $"Member assignment on a Nothing object variable '{identifier}'");

            // VB7 M3 phase 1: an indexed member call (`.List(0) = "x"`)
            // parses as a procedure/array call inside the member call.
            // Split the name from its arguments here (see ExpressionExecutor).
            var memberCall = membersCall.iCS_S_MemberCall()[0];
            List<Vb6Value>? memberArgs = null;
            string memberIdentifier;
            if (memberCall.iCS_S_ProcedureOrArrayCall() is { } memberProcCall)
            {
                memberIdentifier = memberProcCall.ambiguousIdentifier().GetText();
                memberArgs = memberProcCall.argsCall().Length == 1
                    ? await expressionExecutor.EvaluateCallArgs(memberProcCall.argsCall(0))
                    : new List<Vb6Value>();
            }
            else
            {
                memberIdentifier = memberCall.GetText().TrimStart('.') ?? throw new VBRunTimeException(context, VBStandardError.ObjectRequired, "Null member name");
            }

            // VB7 M2: Err.Number / Err.Description / Err.Source assignment.
            if (variable.Type == Vb6Value.ValueType.CSharpProxyObject && variable.Value is VBErrObject errObj)
            {
                switch (memberIdentifier.ToLowerInvariant())
                {
                    case "number":
                        interpreter.ErrorState.Set(AsType<int>(value), interpreter.ErrorState.Description, interpreter.ErrorState.Source);
                        return ControlFlow.Nothing;
                    case "description":
                        interpreter.ErrorState.Set(interpreter.ErrorState.Number, value.Value?.ToString() ?? "", interpreter.ErrorState.Source);
                        return ControlFlow.Nothing;
                    case "source":
                        interpreter.ErrorState.Set(interpreter.ErrorState.Number, interpreter.ErrorState.Description, value.Value?.ToString() ?? "");
                        return ControlFlow.Nothing;
                    default:
                        throw new VBRunTimeException(context, VBStandardError.MethodOrDataMemberNotFound, $"Err has no member '{memberIdentifier}'");
                }
            }

            // VB7 M2 phase 3a: field assignment on a user-defined type
            // value (`p.X = 3`). The UDT is a reference type, so mutating
            // its fields updates the variable (and the With object, which
            // arrives here as `variable`) without a write-back.
            if (variable.Value is VBUserType udt)
            {
                if (!udt.Fields.ContainsKey(memberIdentifier))
                    throw new VBRunTimeException(context, VBStandardError.MethodOrDataMemberNotFound, $"Type '{udt.Definition.Name}' has no field '{memberIdentifier}'");
                udt.SetField(memberIdentifier, value);
                return ControlFlow.Nothing;
            }

            // VB7 M4 phase 1: property assignment on a .NET object created
            // by the bridge (`list.Capacity = 10`). Indexed property set
            // is not supported in v0.1.
            if (variable.Value is DotNetObjectProxy objectProxy)
            {
                if (memberArgs != null)
                    throw new VBRunTimeException(context, VBStandardError.MethodOrDataMemberNotFound, $"Variable {identifier} type {variable.Type} doesn't have indexed member {memberIdentifier}");
                objectProxy.SetProperty(memberIdentifier, value);
                return ControlFlow.Nothing;
            }

            if (variable.Type != Vb6Value.ValueType.Control ||
                variable.Value is not Control control)
                throw new VBRunTimeException(context, VBStandardError.MethodOrDataMemberNotFound, $"Variable {identifier} type {variable.Type} doesn't have member {memberIdentifier}");

            // VB7 M3 phase 1: indexed list assignment (`List1.List(0) = "x"`).
            if (memberArgs != null)
            {
                if (string.Equals(memberIdentifier, "List", StringComparison.OrdinalIgnoreCase)
                    && control is ItemsControl itemsControl
                    && memberArgs.Count == 1)
                {
                    try
                    {
                        AvaloniaMethodsInteroperability.SetListItem(itemsControl, AsType<int>(memberArgs[0]), value.Value?.ToString() ?? "");
                    }
                    catch (ArgumentOutOfRangeException)
                    {
                        throw new VBRunTimeException(context, VBStandardError.InvalidPropertyArrayIndex);
                    }
                    return ControlFlow.Nothing;
                }
                throw new VBRunTimeException(context, VBStandardError.MethodOrDataMemberNotFound, $"Variable {identifier} type {variable.Type} doesn't have member {memberIdentifier}");
            }

            var props = VBProperties.PropertiesByName.GetValueOrDefault(memberIdentifier, []);

            foreach (var prop in props)
            {
                if (AvaloniaInteroperability.TrySet(control, prop, value))
                    return default;
            }

            throw new VBRunTimeException(context, VBStandardError.MethodOrDataMemberNotFound, $"Variable {identifier} type {variable.Type} doesn't have member {memberIdentifier}");
        }
        if (context.implicitCallStmt_InStmt().iCS_S_ProcedureOrArrayCall() is { } procedureOrArrayCall)
        {
            if (procedureOrArrayCall.baseType() != null||
                procedureOrArrayCall.iCS_S_NestedProcedureCall() != null ||
                procedureOrArrayCall.typeHint() != null ||
                procedureOrArrayCall.dictionaryCallStmt() != null)
                throw new NotImplementedException();

            if (procedureOrArrayCall.argsCall().Length != 1)
                throw new NotImplementedException();

            var identifier = procedureOrArrayCall.ambiguousIdentifier().GetText() ?? throw new VBRunTimeException(context, VBStandardError.ObjectRequired, "Null variable name");
            // VB7 M2 phase 3b: an indexed Property Let assignment
            // (`Item(3) = "x"`) invokes the property procedure with the
            // index arguments plus the assigned value. (A name that is
            // also a declared array keeps the existing array behaviour.)
            if (interpreter.PrePass.PropertyLets.TryGetValue(identifier, out var propertyLet)
                && (!interpreter.ExecutionContext.TryGetVariable(currentEnv, identifier, out var existingValue) || !existingValue.Type.IsArray))
            {
                var letArgs = await expressionExecutor.EvaluateCallArgsDetailed(procedureOrArrayCall.argsCall(0));
                letArgs.Add(CallArg.FromValue(value));
                await interpreter.InvokeProcedure(propertyLet, letArgs, expressionExecutor, CurrentInstance);
                return ControlFlow.Nothing;
            }
            var indexes = await expressionExecutor.EvaluateCallArgs(procedureOrArrayCall.argsCall(0));
            var indexesAsInt = AsType<int>(indexes);

            if (!interpreter.ExecutionContext.TryGetVariable(currentEnv, identifier, out var array))
                throw new VBRunTimeException(context, VBStandardError.ObjectRequired, "Variable " + identifier + " is not declared");

            if (!array.Type.IsArray || array.Value is not VBArray arr)
                throw new VBCompileErrorException("Expected array");

            try
            {
                arr.SetValue(indexesAsInt, value);
            }
            catch (IndexOutOfRangeException)
            {
                throw new VBRunTimeException(procedureOrArrayCall, VBStandardError.SubscriptOutOfRange);
            }

            return ControlFlow.Nothing;
        }
        else
        {
            throw new NotImplementedException($"{context.implicitCallStmt_InStmt()} is not supported");
        }
    }

    public override async Task<ControlFlow> VisitLineInputStmt(VB6Parser.LineInputStmtContext context)
    {
        // VB7 M2: Line Input #n, var — read a whole line as a string.
        var fileNumber = AsType<int>(await expressionExecutor.EvaluateValue(context.valueStmt(0)));
        var line = interpreter.FileIO.LineInput(fileNumber, context);
        var target = context.valueStmt(1).GetText();
        if (!interpreter.ExecutionContext.TryUpdateVariable(currentEnv, target, new Vb6Value(line)))
            throw new VBRunTimeException(context, VBStandardError.ObjectRequired, "Variable " + target + " is not declared");
        return ControlFlow.Nothing;
    }

    public override async Task<ControlFlow> VisitLineLabel(VB6Parser.LineLabelContext context)
    {
        // VB7 M2: a label (`Handler:`) is a no-op at run time; it only
        // marks the jump target for On Error GoTo / Resume <label>.
        return ControlFlow.Nothing;
    }

    public override async Task<ControlFlow> VisitLoadStmt(VB6Parser.LoadStmtContext context)
    {
        throw new NotImplementedException("Load not implemented");
    }

    public override async Task<ControlFlow> VisitLockStmt(VB6Parser.LockStmtContext context)
    {
        throw new NotImplementedException("Lock not implemented");
    }

    public override async Task<ControlFlow> VisitLsetStmt(VB6Parser.LsetStmtContext context)
    {
        throw new NotImplementedException("Lset not implemented");
    }

    public override async Task<ControlFlow> VisitMacroIfThenElseStmt(VB6Parser.MacroIfThenElseStmtContext context)
    {
        throw new NotImplementedException("MacroIfThenElse not implemented");
    }

    public override async Task<ControlFlow> VisitMidStmt(VB6Parser.MidStmtContext context)
    {
        throw new NotImplementedException("Mid not implemented");
    }

    public override async Task<ControlFlow> VisitMkdirStmt(VB6Parser.MkdirStmtContext context)
    {
        throw new NotImplementedException("Mkdir not implemented");
    }

    public override async Task<ControlFlow> VisitNameStmt(VB6Parser.NameStmtContext context)
    {
        throw new NotImplementedException("Name not implemented");
    }

    public override async Task<ControlFlow> VisitOnErrorStmt(VB6Parser.OnErrorStmtContext context)
    {
        // VB7 M2: On Error GoTo <label> | On Error GoTo 0 | On Error GoTo -1
        // | On Error Resume Next. The handler is per-procedure; the
        // outermost block loop in VisitBlock does the catching.
        // Note: `On Error GoTo 0` disables the handler but does not clear
        // Err; `On Error GoTo -1` disables it and clears Err (VB6).
        if (context.RESUME() != null)
        {
            errorHandlerMode = ErrorHandlerMode.ResumeNext;
            errorHandlerLabel = null;
            handlingError = false;
            return ControlFlow.Nothing;
        }

        // GOTO <value>: a number (0 / -1) or a label name. Labels are not
        // variables, so the text is used directly instead of evaluating it.
        var targetText = context.valueStmt().GetText();
        if (int.TryParse(targetText, out var targetNumber))
        {
            errorHandlerMode = ErrorHandlerMode.None;
            errorHandlerLabel = null;
            handlingError = false;
            if (targetNumber == -1)
                interpreter.ErrorState.Clear();
            return ControlFlow.Nothing;
        }

        errorHandlerMode = ErrorHandlerMode.GoToLabel;
        errorHandlerLabel = targetText;
        handlingError = false;
        return ControlFlow.Nothing;
    }

    public override async Task<ControlFlow> VisitOnGoToStmt(VB6Parser.OnGoToStmtContext context)
    {
        throw new NotImplementedException("OnGoTo not implemented");
    }

    public override async Task<ControlFlow> VisitOnGoSubStmt(VB6Parser.OnGoSubStmtContext context)
    {
        throw new NotImplementedException("OnGoSub not implemented");
    }

    public override async Task<ControlFlow> VisitOpenStmt(VB6Parser.OpenStmtContext context)
    {
        // VB7 M2: Open <path> For Input|Output|Append As #n.
        // Binary / Random modes are not supported (VB6 error 54, Bad file
        // mode); Access / Lock / Len clauses are parsed but ignored.
        var path = await expressionExecutor.EvaluateValue(context.valueStmt(0));
        var fileNumber = AsType<int>(await expressionExecutor.EvaluateValue(context.valueStmt(1)));
        if (!TryUnpack(path, out string pathString))
            throw new VBRunTimeException(context, VBStandardError.TypeMismatch, "Open requires a file path string");
        var mode = context.APPEND() != null ? VBFileMode.Append
            : context.INPUT() != null ? VBFileMode.Input
            : context.OUTPUT() != null ? VBFileMode.Output
            : throw new VBRunTimeException(context, VBStandardError.BadFileMode,
                "Only For Input / Output / Append are supported (Binary and Random are not)");
        interpreter.FileIO.Open(fileNumber, pathString, mode, context);
        return ControlFlow.Nothing;
    }

    public override async Task<ControlFlow> VisitPrintStmt(VB6Parser.PrintStmtContext context)
    {
        // VB7 M2: Print #n, <output list> — sequential text output.
        var fileNumber = AsType<int>(await expressionExecutor.EvaluateValue(context.valueStmt()));
        var items = await EvaluateOutputList(context.outputList());
        interpreter.FileIO.Print(fileNumber, items, context);
        return ControlFlow.Nothing;
    }

    public override async Task<ControlFlow> VisitPutStmt(VB6Parser.PutStmtContext context)
    {
        throw new NotImplementedException("Put not implemented");
    }

    public override async Task<ControlFlow> VisitRaiseEventStmt(VB6Parser.RaiseEventStmtContext context)
    {
        // VB7 M6 phase 1: `RaiseEvent Name[(args)]` dispatches to every
        // `<WithEventsVar>_<Name>` Sub in the same module, in WithEvents
        // declaration order, with the event's declared parameters bound
        // (ByRef by default, as for procedure calls). Raising an event
        // with no handlers is a no-op, as in VB6. Limits: the event must
        // be declared in the same module; handlers in another module and
        // raising an event on a real object instance are not supported
        // (no class model yet). Raising an undeclared event is a compile
        // error, as in VB6.
        var eventName = context.ambiguousIdentifier().GetText();
        if (!interpreter.PrePass.Events.TryGetValue(eventName, out var evt))
            throw new VBCompileErrorException($"Event '{eventName}' is not defined");
        var callArgs = await expressionExecutor.EvaluateCallArgsDetailed(context.argsCall());
        // VB7 M6 phase 2: raising an event on a real instance dispatches
        // to the `<var>_<EventName>` handlers of the client modules
        // subscribed to this instance (a `Dim WithEvents x As <Class>`
        // variable holding it). No subscribers is a no-op, as in VB6.
        if (CurrentInstance != null)
        {
            foreach (var (client, varName) in CurrentInstance.SubscriptionsSnapshot())
            {
                var handlerName = varName + "_" + evt.Name;
                if (client.TryGetProcedure(handlerName, out var handler))
                    await client.InvokeProcedure(handler, callArgs, expressionExecutor);
            }
            return ControlFlow.Nothing;
        }
        foreach (var (varName, _) in interpreter.PrePass.WithEventsVariables)
        {
            var handlerName = varName + "_" + evt.Name;
            if (interpreter.TryGetProcedure(handlerName, out var handler))
                await interpreter.InvokeProcedure(handler, callArgs, expressionExecutor);
        }
        return ControlFlow.Nothing;
    }

    public override async Task<ControlFlow> VisitRandomizeStmt(VB6Parser.RandomizeStmtContext context)
    {
        // VB7 M2 phase 3a: `Randomize [n]` re-seeds the shared Random used
        // by Rnd(). With no argument VB6 seeds from the system timer; with
        // an argument the sequence is deterministic (the same seed
        // reproduces it). Rnd(negative) reseeding is unchanged.
        if (context.valueStmt() != null)
        {
            var value = await expressionExecutor.EvaluateValue(context.valueStmt());
            if (TryUnpack(value, out int seed))
                VB6BuiltIns.SeedRandom(seed);
            else if (TryUnpack(value, out double seedDouble))
                VB6BuiltIns.SeedRandom((int)seedDouble);
            else
                throw new VBRunTimeException(context, VBStandardError.TypeMismatch, "Randomize requires a number");
        }
        else
            VB6BuiltIns.SeedRandomFromTimer();
        return ControlFlow.Nothing;
    }

    public override async Task<ControlFlow> VisitResetStmt(VB6Parser.ResetStmtContext context)
    {
        // VB7 M2: Reset closes all open files.
        interpreter.FileIO.CloseAll();
        return ControlFlow.Nothing;
    }

    public override async Task<ControlFlow> VisitResumeStmt(VB6Parser.ResumeStmtContext context)
    {
        // VB7 M2: Resume [Next | <label>] — only meaningful while handling
        // an error. The outermost block loop consumes the target index and
        // clears Err. Resume without an active error is VB6 error 20.
        if (!handlingError || lastErrorStatementIndex < 0)
            throw new VBRunTimeException(context, VBStandardError.ResumeWithoutError);
        if (context.NEXT() != null)
        {
            resumeTargetIndex = lastErrorStatementIndex + 1;
        }
        else if (context.ambiguousIdentifier() is { } label)
        {
            resumeTargetIndex = -1;
            resumeLabel = label.GetText();
        }
        else
        {
            resumeTargetIndex = lastErrorStatementIndex;
        }
        return ControlFlow.Resume;
    }

    public override async Task<ControlFlow> VisitReturnStmt(VB6Parser.ReturnStmtContext context)
    {
        throw new NotImplementedException("Return not implemented");
    }

    public override async Task<ControlFlow> VisitRmdirStmt(VB6Parser.RmdirStmtContext context)
    {
        throw new NotImplementedException("Rmdir not implemented");
    }

    public override async Task<ControlFlow> VisitRsetStmt(VB6Parser.RsetStmtContext context)
    {
        throw new NotImplementedException("Rset not implemented");
    }

    public override async Task<ControlFlow> VisitSavepictureStmt(VB6Parser.SavepictureStmtContext context)
    {
        throw new NotImplementedException("Savepicture not implemented");
    }

    public override async Task<ControlFlow> VisitSaveSettingStmt(VB6Parser.SaveSettingStmtContext context)
    {
        throw new NotImplementedException("SaveSetting not implemented");
    }

    public override async Task<ControlFlow> VisitSeekStmt(VB6Parser.SeekStmtContext context)
    {
        throw new NotImplementedException("Seek not implemented");
    }

    public override async Task<ControlFlow> VisitSelectCaseStmt(VB6Parser.SelectCaseStmtContext context)
    {
        var value = await expressionExecutor.EvaluateValue(context.valueStmt());
        foreach (var @case in context.sC_Case())
        {
            var cond = @case.sC_Cond();
            if (cond is VB6Parser.CaseCondElseContext)
            {
                return await Visit(@case.block());
            }
            else if (cond is VB6Parser.CaseCondExprContext condExpr)
            {
                foreach (var subCond in condExpr.sC_CondExpr())
                {
                    if (subCond is VB6Parser.CaseCondExprIsContext caseIs)
                    {
                        var val = await expressionExecutor.EvaluateValue(caseIs.valueStmt());
                        if (caseIs.comparisonOperator().LT() != null)
                        {
                            if (value.TryCompareTo(val, interpreter.TextCompare) is < 0)
                                return await Visit(@case.block());
                        }
                        else if (caseIs.comparisonOperator().LEQ() != null)
                        {
                            if (value.TryCompareTo(val, interpreter.TextCompare) is <= 0)
                                return await Visit(@case.block());
                        }
                        else if (caseIs.comparisonOperator().GT() != null)
                        {
                            if (value.TryCompareTo(val, interpreter.TextCompare) is > 0)
                                return await Visit(@case.block());
                        }
                        else if (caseIs.comparisonOperator().GEQ() != null)
                        {
                            if (value.TryCompareTo(val, interpreter.TextCompare) is >= 0)
                                return await Visit(@case.block());
                        }
                        else if (caseIs.comparisonOperator().EQ() != null)
                        {
                            if (value.Equals(val, interpreter.TextCompare))
                                return await Visit(@case.block());
                        }
                        else if (caseIs.comparisonOperator().NEQ() != null)
                        {
                            if (!value.Equals(val, interpreter.TextCompare))
                                return await Visit(@case.block());
                        }
                        else if (caseIs.comparisonOperator().IS() != null)
                        {
                            throw new NotImplementedException("Operator " + caseIs.comparisonOperator().GetText() + " not impleemented");
                        }
                        else if (caseIs.comparisonOperator().LIKE() != null)
                        {
                            throw new NotImplementedException("Operator " + caseIs.comparisonOperator().GetText() + " not impleemented");
                        }
                        else
                            throw new NotImplementedException("Operator " + caseIs.comparisonOperator().GetText() + " not impleemented");
                    }
                    else if (subCond is VB6Parser.CaseCondExprValueContext caseCondExpr)
                    {
                        var val = await expressionExecutor.EvaluateValue(caseCondExpr.valueStmt());
                        if (val.Equals(value, interpreter.TextCompare))
                            return await Visit(@case.block());
                    }
                    else if (subCond is VB6Parser.CaseCondExprToContext caseTo)
                    {
                        var from = await expressionExecutor.EvaluateValue(caseTo.valueStmt(0));
                        var to = await expressionExecutor.EvaluateValue(caseTo.valueStmt(1));
                        if (value.TryCompareTo(from, interpreter.TextCompare) is >= 0 && value.TryCompareTo(to, interpreter.TextCompare) is <= 0)
                        {
                            return await Visit(@case.block());
                        }
                    }
                    else
                    {
                        throw new NotImplementedException($"Unepexected Select-Case");
                    }
                }
            }
            else
                throw new NotImplementedException($"Unepexected Select-Case");
        }

        return ControlFlow.Nothing;
    }

    public override async Task<ControlFlow> VisitSendkeysStmt(VB6Parser.SendkeysStmtContext context)
    {
        throw new NotImplementedException("Sendkeys not implemented");
    }

    public override async Task<ControlFlow> VisitSetattrStmt(VB6Parser.SetattrStmtContext context)
    {
        throw new NotImplementedException("Setattr not implemented");
    }

    public override async Task<ControlFlow> VisitSetStmt(VB6Parser.SetStmtContext context)
    {
        // VB7 M2 phase 3b: `Set <Property> = <object>` invokes a Property
        // Set procedure with the assigned value.
        // VB7 M6 phase 2: `Set obj.Member = <object>` on a class instance
        // invokes the member's Property Set (or assigns a public object
        // field), and `Set` on a WithEvents variable (un)subscribes the
        // instance for RaiseEvent dispatch.
        var value = await expressionExecutor.EvaluateValue(context.valueStmt());
        if (context.implicitCallStmt_InStmt().iCS_S_VariableOrProcedureCall() is { } varOrProcCall)
        {
            var identifier = varOrProcCall.ambiguousIdentifier().GetText();
            // VB7 M6 phase 2: `Set <Name> = ...` inside a Function /
            // Property Get body assigns the return variable (VB6); it
            // does not invoke a Property Set of the same name.
            if (CurrentProcedure is { Kind: VBProcedureKind.Function or VBProcedureKind.PropertyGet }
                && string.Equals(identifier, CurrentProcedure.Name, StringComparison.OrdinalIgnoreCase)
                && interpreter.ExecutionContext.TryUpdateVariable(currentEnv, identifier, value))
                return ControlFlow.Nothing;
            if (interpreter.PrePass.PropertySets.TryGetValue(identifier, out var propertySet))
            {
                await interpreter.InvokeProcedure(propertySet,
                    new List<CallArg> { CallArg.FromValue(value) }, expressionExecutor, CurrentInstance);
                return ControlFlow.Nothing;
            }
            // VB7 M4 phase 1: `Set x = <object>` on a plain variable
            // assigns the object value (e.g. `Set list =
            // DotNet.New(...)`). Property Set still takes precedence
            // above; an undeclared name still falls through to the
            // NotImplementedException below.
            if (interpreter.ExecutionContext.TryGetVariable(currentEnv, identifier, out var oldValue)
                && interpreter.ExecutionContext.TryUpdateVariable(currentEnv, identifier, value))
            {
                // VB7 M6 phase 2: a WithEvents variable's subscription
                // follows its value (see BasicInterpreter).
                interpreter.UpdateWithEventsSubscription(identifier, oldValue, value);
                return ControlFlow.Nothing;
            }
        }
        else if (context.implicitCallStmt_InStmt().iCS_S_ProcedureOrArrayCall() is { } procedureOrArrayCall)
        {
            var identifier = procedureOrArrayCall.ambiguousIdentifier()?.GetText();
            if (identifier != null && interpreter.PrePass.PropertySets.TryGetValue(identifier, out var indexedPropertySet))
            {
                var setArgs = procedureOrArrayCall.argsCall().Length == 1
                    ? await expressionExecutor.EvaluateCallArgsDetailed(procedureOrArrayCall.argsCall(0))
                    : new List<CallArg>();
                setArgs.Add(CallArg.FromValue(value));
                await interpreter.InvokeProcedure(indexedPropertySet, setArgs, expressionExecutor, CurrentInstance);
                return ControlFlow.Nothing;
            }
        }
        else if (context.implicitCallStmt_InStmt().iCS_S_MembersCall() is { } membersCall)
        {
            // VB7 M6 phase 2: `Set obj.Member = <object>` on a class
            // instance. The base is a named variable, `Me`, or the With
            // object; a Nothing instance is run-time error 91.
            Vb6Value baseValue;
            if (membersCall.iCS_S_VariableOrProcedureCall() is { } memberBaseCall)
            {
                var baseName = memberBaseCall.ambiguousIdentifier().GetText();
                if (string.Equals(baseName, "Me", StringComparison.OrdinalIgnoreCase))
                {
                    if (CurrentInstance == null)
                        throw new VBCompileErrorException("Me is only valid inside a class module");
                    baseValue = new Vb6Value(CurrentInstance);
                }
                else if (!interpreter.ExecutionContext.TryGetVariable(currentEnv, baseName, out baseValue))
                    throw new VBRunTimeException(context, VBStandardError.ObjectRequired, "Can't find variable " + baseName);
            }
            else if (withStack.Count > 0)
                baseValue = withStack[^1];
            else
                throw new VBRunTimeException(context, VBStandardError.ObjectVariableOrWithBlockVariableNotSet,
                    "Member assignment with no object (no With block is active)");
            if (membersCall.iCS_S_MemberCall().Length != 1)
                throw new NotImplementedException("Only single member call (single dot) is supported as of now");
            if (baseValue.Value is VBClassInstance setInstance)
            {
                await SetClassMember(setInstance, membersCall.iCS_S_MemberCall()[0], value, context);
                return ControlFlow.Nothing;
            }
            if (baseValue.Type == Vb6Value.ValueType.ClassInstance)
                throw new VBRunTimeException(context, VBStandardError.ObjectVariableOrWithBlockVariableNotSet,
                    "Member assignment on a Nothing object variable");
        }
        throw new NotImplementedException("Set not implemented");
    }

    public override async Task<ControlFlow> VisitStopStmt(VB6Parser.StopStmtContext context)
    {
        throw new NotImplementedException("Stop not implemented");
    }

    public override async Task<ControlFlow> VisitTimeStmt(VB6Parser.TimeStmtContext context)
    {
        throw new NotImplementedException("Time not implemented");
    }

    public override async Task<ControlFlow> VisitUnloadStmt(VB6Parser.UnloadStmtContext context)
    {
        throw new NotImplementedException("Unload not implemented");
    }

    public override async Task<ControlFlow> VisitUnlockStmt(VB6Parser.UnlockStmtContext context)
    {
        throw new NotImplementedException("Unlock not implemented");
    }

    public override async Task<ControlFlow> VisitRedimStmt(VB6Parser.RedimStmtContext context)
    {
        // VB7 M2: ReDim [Preserve] a(n[, ...]) [As Type]. Preserve keeps
        // the elements that still fit in the new bounds; changing the
        // number of dimensions with Preserve is a VB6 error (9). ReDim on
        // a fixed-size array is VB6 error 10.
        var preserve = context.PRESERVE() != null;

        foreach (var redim in context.redimSubStmt())
        {
            if (redim.implicitCallStmt_InStmt().iCS_S_VariableOrProcedureCall() is not { } varOrProcCall)
                throw new NotImplementedException();

            if (varOrProcCall.dictionaryCallStmt() != null)
                throw new NotImplementedException();

            var variableName = varOrProcCall.ambiguousIdentifier().GetText();

            if (!interpreter.ExecutionContext.TryGetVariable(currentEnv, variableName, out var value))
                throw new VBCompileErrorException("Unknown variable " + variableName);

            if (value.Value is VBArray existingArray && existingArray.IsFixedSize)
                throw new VBRunTimeException(context, VBStandardError.ThisArrayIsFixedOrTemporarilyLocked);

            List<(int, int)>? dimensions = await ExtractDimensions(redim.subscripts());
            Vb6Value.ValueType type = redim.asTypeClause() != null ? ExtractType(redim.asTypeClause(), true) : value.Type;

            if (dimensions == null)
                throw new VBCompileErrorException("Dimensions required");

            var newValue = new Vb6Value(type, dimensions);
            if (preserve && value.Value is VBArray oldArray && oldArray.IsDefined)
            {
                if (oldArray.DimensionCount != dimensions.Count)
                    throw new VBRunTimeException(context, VBStandardError.SubscriptOutOfRange,
                        "ReDim Preserve cannot change the number of dimensions");
                ((VBArray)newValue.Value!).CopyOverlappingFrom(oldArray);
            }

            interpreter.ExecutionContext.TryUpdateVariable(currentEnv, variableName, newValue);
        }

        return ControlFlow.Nothing;
    }

    public override async Task<ControlFlow> VisitVariableStmt(VB6Parser.VariableStmtContext context)
    {
        // VB7 M6 phase 1: `Dim WithEvents x As <type>` — PrePass already
        // registered the variable and allocated its placeholder; at run
        // time there is nothing to do unless it is somehow not defined
        // yet (e.g. inside a procedure body), in which case allocate the
        // same placeholder.
        // VB7 M6 phase 2: a WithEvents variable of a class type starts as
        // Nothing (a class instance); any other source type keeps the
        // EmptyVariant placeholder (its type is not resolved).
        if (context.WITHEVENTS() != null)
        {
            foreach (var subStmt in context.variableListStmt().variableSubStmt())
            {
                var name = subStmt.ambiguousIdentifier().GetText();
                if (!interpreter.ExecutionContext.TryGetVariable(currentEnv, name, out _))
                {
                    string? sourceType = subStmt.asTypeClause()?.type().GetText();
                    var value = sourceType != null && interpreter.PrePass.IsClassTypeName(sourceType)
                        ? new Vb6Value(Vb6Value.ValueType.ClassInstance)
                        : new Vb6Value(Vb6Value.ValueType.EmptyVariant);
                    interpreter.ExecutionContext.AllocVariable(currentEnv, name, value);
                }
            }
            return default;
        }

        // VB7 M6 phase 1: module-level `Public` / `Private` variables
        // behave like `Dim` (see PrePass). `Static` is still unsupported.
        if (context.DIM() != null || context.visibility() != null)
        {
            foreach (var subStmt in context.variableListStmt().variableSubStmt())
            {
                if (subStmt.typeHint() != null)
                    throw new NotImplementedException("DIM type hints not implemented");
                // VB7 M2 phase 3b: a variable that already exists in this
                // environment keeps its location and value. PrePass
                // allocates module-level variables before any procedure
                // is registered, so re-allocating here would give the
                // module level and the procedures (which captured the
                // PrePass location) two different slots for one variable.
                // It also matches VB6, where a Dim inside a loop does not
                // re-create the variable on each iteration.
                if (interpreter.ExecutionContext.TryGetVariable(currentEnv, subStmt.ambiguousIdentifier().GetText(), out _))
                    continue;
                bool isArray = false;
                List<(int, int)>? dimensions = null;
                if (subStmt.LPAREN() != null && subStmt.RPAREN() != null) // array
                {
                    isArray = true;
                    dimensions = await ExtractDimensions(subStmt.subscripts());
                }

                // VB7 M2 phase 3a: `Dim x As <EnumType>` is an Integer and
                // `Dim x As <UserType>` creates a UDT value (see
                // PrePass.TryResolveDeclaredType); anything else uses the
                // existing base-type handling, which still throws for
                // unknown complex types.
                // VB7 M6 phase 2: `Dim x As <Class>` starts as Nothing;
                // `Dim x As New <Class>` creates the instance here (and
                // runs Class_Initialize). VB6 creates an As New instance
                // on first use instead; the observable difference is only
                // Class_Initialize timing.
                Vb6Value value;
                if (interpreter.PrePass.TryResolveDeclaredType(subStmt.asTypeClause(), isArray, out var declaredType, out var userType))
                {
                    value = userType != null
                        ? new Vb6Value(userType.CreateInstance())
                        : dimensions != null ? new Vb6Value(declaredType, dimensions) : new Vb6Value(declaredType);
                }
                else if (subStmt.asTypeClause()?.type().complexType() is { } complex
                    && interpreter.PrePass.IsClassTypeName(complex.GetText()))
                {
                    if (isArray)
                        throw new NotImplementedException($"Arrays of class '{complex.GetText()}' are not supported");
                    value = subStmt.asTypeClause().NEW() != null
                        ? new Vb6Value(await interpreter.NewClassInstance(complex.GetText()))
                        : new Vb6Value(Vb6Value.ValueType.ClassInstance);
                }
                else
                {
                    var type = ExtractType(subStmt.asTypeClause(), isArray);
                    value = dimensions != null ? new Vb6Value(type, dimensions) : new Vb6Value(type);
                }
                // VB7 M2: see PrePass — bounds in the Dim make it fixed-size.
                if (value.Value is VBArray declaredArray)
                    declaredArray.IsFixedSize = dimensions != null;

                interpreter.ExecutionContext.AllocVariable(currentEnv, subStmt.ambiguousIdentifier().GetText(), value);
            }
        }
        else
            throw new NotImplementedException("non dim variables not supported");

        return default;
    }

    private async Task<List<(int, int)>?> ExtractDimensions(VB6Parser.SubscriptsContext? subscripts)
    {
        List<(int, int)>? dimensions = null;
        if (subscripts != null)
        {
            dimensions = new List<(int, int)>();
            int arrayLowerBound;
            int arrayUpperBound;
            foreach (var dimension in subscripts.subscript())
            {
                var size = dimension.valueStmt();
                if (size.Length == 2)
                {
                    arrayLowerBound = AsType<int>(await expressionExecutor.EvaluateValue(size[0]));
                    arrayUpperBound = AsType<int>(await expressionExecutor.EvaluateValue(size[1]));
                }
                else if (size.Length == 1)
                {
                    arrayLowerBound = interpreter.PrePass.ArrayBase;
                    arrayUpperBound = AsType<int>(await expressionExecutor.EvaluateValue(size[0]));
                }
                else
                    throw new VBCompileErrorException("Either specify upper bound or lower and upper bound");
                dimensions.Add((arrayLowerBound, arrayUpperBound));
            }
        }

        return dimensions;
    }


    public override async Task<ControlFlow> VisitWhileWendStmt(VB6Parser.WhileWendStmtContext context)
    {
        // VB7 M2: While <condition> ... Wend. There is no Exit While in
        // VB6; Exit Sub / Exit Function still propagate out.
        while (true)
        {
            var condition = await expressionExecutor.EvaluateValue(context.valueStmt());
            bool conditionMet;
            if (TryUnpack(condition, out bool b))
                conditionMet = b;
            else if (TryUnpack(condition, out int i))
                conditionMet = i != 0;
            else if (condition.IsNull)
                conditionMet = false;
            else
                throw new VBRunTimeException(context, VBStandardError.TypeMismatch);

            if (!conditionMet)
                return ControlFlow.Nothing;

            // The grammar has a single optional block (see VB6.g4).
            if (context.block() is { } block)
            {
                var result = await Visit(block);
                if (result != ControlFlow.Nothing)
                    return result;
            }
        }
    }

    public override async Task<ControlFlow> VisitWidthStmt(VB6Parser.WidthStmtContext context)
    {
        throw new NotImplementedException("Width not implemented");
    }

    public override async Task<ControlFlow> VisitWithStmt(VB6Parser.WithStmtContext context)
    {
        // VB7 M2: With <object> ... End With. Member accesses with no base
        // (`.Text`) inside the block resolve against the With object; the
        // stack also supports nested With blocks.
        // VB7 M6 phase 2: `With New <Class> ... End With` creates a fresh
        // instance for the block (the instance is discarded afterwards).
        Vb6Value withObject;
        if (context.NEW() != null)
            withObject = new Vb6Value(await interpreter.NewClassInstance(context.implicitCallStmt_InStmt().GetText()));
        else
            withObject = await expressionExecutor.EvaluateValue(context.implicitCallStmt_InStmt());
        withStack.Add(withObject);
        try
        {
            if (context.block() is { } block)
            {
                var result = await Visit(block);
                if (result != ControlFlow.Nothing)
                    return result;
            }
        }
        finally
        {
            withStack.RemoveAt(withStack.Count - 1);
        }
        return ControlFlow.Nothing;
    }

    public override async Task<ControlFlow> VisitWriteStmt(VB6Parser.WriteStmtContext context)
    {
        // VB7 M2: Write #n, <output list> — comma-separated values.
        var fileNumber = AsType<int>(await expressionExecutor.EvaluateValue(context.valueStmt()));
        var items = await EvaluateOutputList(context.outputList());
        interpreter.FileIO.Write(fileNumber, items, context);
        return ControlFlow.Nothing;
    }

    // Evaluates a Print/Write output list into (value, separator-after)
    // items. Separators: ';' = no space, ',' = next print zone. A trailing
    // separator suppresses the newline in Print #. Spc(n) becomes n spaces;
    // Tab(n) becomes a column-position item.
    private async Task<List<VBFileIO.OutputItem>> EvaluateOutputList(VB6Parser.OutputListContext? outputList)
    {
        var items = new List<VBFileIO.OutputItem>();
        if (outputList == null)
            return items;
        var expressions = outputList.outputList_Expression();
        var separators = new List<char>();
        foreach (var child in outputList.children)
        {
            if (child is Antlr4.Runtime.Tree.ITerminalNode terminal)
            {
                if (terminal.Symbol.Type == VB6Parser.SEMICOLON) separators.Add(';');
                else if (terminal.Symbol.Type == VB6Parser.COMMA) separators.Add(',');
            }
        }
        for (var i = 0; i < expressions.Length; i++)
        {
            var expr = expressions[i];
            var separatorAfter = i < separators.Count ? separators[i] : '\0';
            if (expr.SPC() != null)
            {
                var count = expr.argsCall() == null ? 0 : AsType<int>((await expressionExecutor.EvaluateCallArgs(expr.argsCall()))[0]);
                items.Add(new VBFileIO.OutputItem(new Vb6Value(new string(' ', Math.Max(0, count))), separatorAfter, null));
            }
            else if (expr.TAB() != null)
            {
                var column = expr.argsCall() == null ? 1 : AsType<int>((await expressionExecutor.EvaluateCallArgs(expr.argsCall()))[0]);
                items.Add(new VBFileIO.OutputItem(new Vb6Value(""), separatorAfter, column));
            }
            else
            {
                items.Add(new VBFileIO.OutputItem(await expressionExecutor.EvaluateValue(expr.valueStmt()), separatorAfter, null));
            }
        }
        return items;
    }

    public override async Task<ControlFlow> VisitICS_B_MemberProcedureCall(VB6Parser.ICS_B_MemberProcedureCallContext context)
    {
        // VB7 M2: the base object may be absent (`.Method()` inside With).
        Vb6Value value;
        if (context.implicitCallStmt_InStmt() is { } baseCall)
            value = await expressionExecutor.EvaluateValue(baseCall);
        else if (withStack.Count > 0)
            value = withStack[^1];
        else
            throw new VBRunTimeException(context, VBStandardError.ObjectVariableOrWithBlockVariableNotSet,
                "Method call with no object (no With block is active)");
        var identifier = context.ambiguousIdentifier().GetText() ?? throw new VBRunTimeException(context, VBStandardError.ObjectRequired, "Empty method identifier");
        // VB7 M3 phase 2: graphics methods take coordinate pairs, which
        // the grammar parses as structs — they must be parsed from the
        // syntax tree before normal argument evaluation (which cannot
        // express a `(x, y)` pair or a `(x1, y1)-(x2, y2)` segment).
        if (value.Type == Vb6Value.ValueType.Control && value.Value is VBPictureBox pictureBox
            && await VBGraphics.TryExecuteStatement(pictureBox, identifier, context.argsCall(), expressionExecutor, context))
            return default;
        // VB7 M6 phase 2: `obj.Method args` on a class instance.
        if (value.Value is VBClassInstance instance)
        {
            await InvokeClassMethodAsStatement(instance, identifier,
                await expressionExecutor.EvaluateCallArgsDetailed(context.argsCall()));
            return default;
        }
        // VB7 M6 phase 2: a method call on a Nothing object variable is
        // run-time error 91, as in VB6.
        if (value.Type == Vb6Value.ValueType.ClassInstance)
            throw new VBRunTimeException(context, VBStandardError.ObjectVariableOrWithBlockVariableNotSet,
                $"Method '{identifier}' called on a Nothing object variable");
        // VB7 M6 phase 3: `dict.TryGetValue "k", v` (implicit form) goes
        // through the detailed path so `ref`/`out` parameters write back
        // into the caller's variables.
        if (value.Value is DotNetBridgeProxy bridgeProxy)
        {
            var detailedArgs = await expressionExecutor.EvaluateCallArgsDetailed(context.argsCall());
            var (_, bridgeWriteBacks) = bridgeProxy.CallWithDetailedArgs(identifier, detailedArgs);
            DotNetBridge.ApplyWriteBacks(interpreter.ExecutionContext, detailedArgs, bridgeWriteBacks);
            return default;
        }
        if (value.Value is DotNetObjectProxy objectProxy)
        {
            var detailedArgs = await expressionExecutor.EvaluateCallArgsDetailed(context.argsCall());
            var (_, memberWriteBacks) = objectProxy.InvokeWithDetailedArgs(identifier, detailedArgs);
            DotNetBridge.ApplyWriteBacks(interpreter.ExecutionContext, detailedArgs, memberWriteBacks);
            return default;
        }
        var callArgs = await expressionExecutor.EvaluateCallArgs(context.argsCall());

        if (value.Type == Vb6Value.ValueType.CSharpProxyObject)
        {
            ((ICSharpProxy)value.Value!).Call(identifier, callArgs);
        }
        else if (value.Type == Vb6Value.ValueType.Control)
        {
            ((Control)value.Value!).Call(identifier, callArgs);
        }
        else
            throw new VBRunTimeException(context, $"Unknown method {identifier} on {value}");

        return default;
    }

    // VB7 M6 phase 2: invoke a method (Sub, or a Function whose result is
    // discarded) on a class instance, as a statement (`obj.Method args` /
    // `Call obj.Method(args)`). A Property Get with arguments is also
    // allowed as a statement (evaluated, result discarded). A missing or
    // private member is error 438 (Method or data member not found).
    private async Task InvokeClassMethodAsStatement(VBClassInstance instance, string memberName, List<CallArg> args)
    {
        var allowPrivate = CurrentClass != null && CurrentClass == instance.Definition;
        var resolvedName = instance.Definition.ResolveMemberName(memberName, interpreter.ExecutionContext.ClassRegistry);
        if (instance.Definition.PrePass.Procedures.TryGetValue(resolvedName, out var proc)
            && proc.Kind is VBProcedureKind.Sub or VBProcedureKind.Function
            && VBClassDefinition.IsReachable(proc.IsPublic, allowPrivate))
        {
            await instance.Definition.Owner.InvokeProcedure(proc, args, expressionExecutor, instance);
            return;
        }
        if (instance.Definition.TryGetPropertyGet(resolvedName, out var propGet)
            && VBClassDefinition.IsReachable(propGet.IsPublic, allowPrivate))
        {
            await instance.Definition.Owner.InvokeProcedure(propGet, args, expressionExecutor, instance);
            return;
        }
        throw new VBMethodOrDataMemberNotFoundException(memberName, Vb6Value.ValueType.ClassInstance);
    }

    // VB7 M6 phase 2: split a member call (`.Name` or `.Name(args)`) into
    // its name and its detailed (ByRef-capable) arguments.
    private async Task<(string Name, List<CallArg> Args)> ExtractClassMemberCall(VB6Parser.ICS_S_MemberCallContext memberCall)
    {
        if (memberCall.iCS_S_ProcedureOrArrayCall() is { } memberProcCall)
        {
            var name = memberProcCall.ambiguousIdentifier().GetText();
            var args = memberProcCall.argsCall().Length == 1
                ? await expressionExecutor.EvaluateCallArgsDetailed(memberProcCall.argsCall(0))
                : new List<CallArg>();
            return (name, args);
        }
        return (memberCall.GetText().TrimStart('.'), new List<CallArg>());
    }

    // VB7 M6 phase 2: `obj.Member = <value>` on a class instance (a Let
    // assignment). Object values use Property Set; other values use
    // Property Let; either kind falls back to the other, then to a public
    // field. A missing or private member is run-time error 438.
    private async Task AssignClassMember(VBClassInstance instance, VB6Parser.ICS_S_MemberCallContext memberCall,
        Vb6Value value, VB6Parser.LetStmtContext context)
    {
        var allowPrivate = CurrentClass != null && CurrentClass == instance.Definition;
        var (memberName, memberArgs) = await ExtractClassMemberCall(memberCall);
        var resolvedName = instance.Definition.ResolveMemberName(memberName, interpreter.ExecutionContext.ClassRegistry);
        var owner = instance.Definition.Owner;
        var isObjectValue = value.Value is VBClassInstance or DotNetObjectProxy
            || value.Type == Vb6Value.ValueType.CSharpProxyObject;
        // Object values use Property Set first, other values Property Let
        // first (VB6); the other kind is tried as a fallback.
        var first = isObjectValue ? VBProcedureKind.PropertySet : VBProcedureKind.PropertyLet;
        var second = isObjectValue ? VBProcedureKind.PropertyLet : VBProcedureKind.PropertySet;
        foreach (var kind in new[] { first, second })
        {
            var proc = kind == VBProcedureKind.PropertyLet
                ? instance.Definition.TryGetPropertyLet(resolvedName, out var let) ? let : null
                : instance.Definition.TryGetPropertySet(resolvedName, out var set) ? set : null;
            if (proc != null && VBClassDefinition.IsReachable(proc.IsPublic, allowPrivate))
            {
                var procArgs = new List<CallArg>(memberArgs) { CallArg.FromValue(value) };
                await owner.InvokeProcedure(proc, procArgs, expressionExecutor, instance);
                return;
            }
        }
        // A public field (not an indexed member).
        if (memberArgs.Count == 0)
        {
            var field = instance.Definition.FindField(memberName);
            if (field != null && field.IsPublic)
            {
                instance.SetField(memberName, value);
                return;
            }
        }
        throw new VBRunTimeException(context, VBStandardError.MethodOrDataMemberNotFound,
            $"Class '{instance.Definition.Name}' has no member '{memberName}'");
    }

    // VB7 M6 phase 2: `Set obj.Member = <object>` on a class instance.
    // Requires a Property Set (or a public object field); a Property Let
    // alone is not enough, as in VB6.
    private async Task SetClassMember(VBClassInstance instance, VB6Parser.ICS_S_MemberCallContext memberCall,
        Vb6Value value, VB6Parser.SetStmtContext context)
    {
        var allowPrivate = CurrentClass != null && CurrentClass == instance.Definition;
        var (memberName, memberArgs) = await ExtractClassMemberCall(memberCall);
        var resolvedName = instance.Definition.ResolveMemberName(memberName, interpreter.ExecutionContext.ClassRegistry);
        if (instance.Definition.TryGetPropertySet(resolvedName, out var propSet)
            && VBClassDefinition.IsReachable(propSet.IsPublic, allowPrivate))
        {
            var setArgs = new List<CallArg>(memberArgs) { CallArg.FromValue(value) };
            await instance.Definition.Owner.InvokeProcedure(propSet, setArgs, expressionExecutor, instance);
            return;
        }
        if (memberArgs.Count == 0)
        {
            var field = instance.Definition.FindField(memberName);
            if (field != null && field.IsPublic)
            {
                instance.SetField(memberName, value);
                return;
            }
        }
        throw new VBRunTimeException(context, VBStandardError.MethodOrDataMemberNotFound,
            $"Class '{instance.Definition.Name}' has no member '{memberName}'");
    }

    public override async Task<ControlFlow> VisitICS_B_ProcedureCall(VB6Parser.ICS_B_ProcedureCallContext context)
    {
        // VB7 M2 phase 3b: `Foo args` as a statement — previously only
        // builtins were tried here, so a user Sub called this way did
        // nothing at all. A user procedure is now invoked with bound
        // arguments; a builtin called as a statement discards its result;
        // an unknown name is a compile error, as in VB6.
        var subName = context.certainIdentifier().GetText();
        var callArgs = await expressionExecutor.EvaluateCallArgsDetailed(context.argsCall());
        if (interpreter.TryGetProcedure(subName, out var proc))
        {
            await interpreter.InvokeProcedure(proc, callArgs, expressionExecutor, CurrentInstance);
            return ControlFlow.Nothing;
        }
        if (await expressionExecutor.EvaluateFunction(subName, callArgs.Select(a => a.Value).ToList()) is { } builtIn)
            return ControlFlow.Nothing;
        throw new VBSubOrFunctionNotDefinedException(subName);
    }

    public override async Task<ControlFlow> VisitImplicitCallStmt_InBlock(VB6Parser.ImplicitCallStmt_InBlockContext context) => await base.VisitImplicitCallStmt_InBlock(context);

    public async Task Execute(VB6Parser.BlockContext block)
    {
        await Visit(block);
    }

    public override async Task<ControlFlow> VisitChildren(IRuleNode node)
    {
        ControlFlow result = default;
        int childCount = node.ChildCount;
        for (int i = 0; i < childCount; ++i) // && this.ShouldVisitNextChild(node, result)
        {
            ControlFlow nextResult = await node.GetChild(i).Accept<Task<ControlFlow>>((IParseTreeVisitor<Task<ControlFlow>>) this);
            result = nextResult; //this.AggregateResult(result, Task.FromResult(nextResult));
        }
        return result;
    }
}