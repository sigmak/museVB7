namespace AvaloniaVisualBasic.Runtime.Interpreter;

#pragma warning disable CS1998
public enum ControlFlow
{
    Nothing,
    ExitDo,
    ExitFor,
    ExitFunction,
    ExitProperty,
    ExitSub,
    ContinueDo,
    // VB7 M2: a Resume statement executed. The target statement index is
    // held by StatementExecutor (resumeTargetIndex); the outermost block
    // loop consumes it. Only produced by VisitResumeStmt.
    Resume
}