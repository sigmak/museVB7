using AvaloniaVisualBasic.Runtime.Interpreter;

namespace AvaloniaVisualBasic.Runtime.Tests;

// VB7 M2 phase 2: On Error / Resume / Err.
public class ErrorHandlingTests : BaseVBTestFixture
{
    [Test]
    public async Task OnErrorGoTo_DivisionByZero_JumpsToHandlerAndResumeNextContinues()
    {
        var code = @"
            On Error GoTo Handler
            Debug.Print 10 \ 0
            Debug.Print ""continued""
            Exit Sub
        Handler:
            Debug.Print Err.Number
            Resume Next
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(11), new("continued") });
    }

    [Test]
    public async Task OnErrorResumeNext_SkipsEachFailingStatement()
    {
        var code = @"
            On Error Resume Next
            Debug.Print 10 \ 0
            Debug.Print Err.Number
            Debug.Print 10 \ 0
            Debug.Print Err.Number
            Debug.Print ""done""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value>
        {
            new(11), new(11), new("done")
        });
    }

    [Test]
    public async Task OnErrorGoTo0_DisablesHandler_ErrorPropagates()
    {
        var code = @"
            On Error GoTo Handler
            On Error GoTo 0
            Debug.Print 10 \ 0
            Exit Sub
        Handler:
            Debug.Print ""should not reach handler""
        ";

        Assert.ThrowsAsync<VBRunTimeException>(async () => await Run(code));
    }

    [Test]
    public async Task Resume_RetriesFailingStatement()
    {
        var code = @"
            Dim x
            Dim retried
            x = 0
            retried = 0
            On Error GoTo Handler
            Debug.Print 10 \ x
            Debug.Print ""after""
        Handler:
            If retried = 0 Then
                retried = 1
                x = 2
                Resume
            End If
            Debug.Print ""handler-end""
        ";
        // Note: no Exit Sub before the label — after Resume succeeds the
        // flow falls through into the handler once more (retried = 1, so
        // it prints "handler-end" and ends instead of resuming again).

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(5), new("after"), new("handler-end") });
    }

    [Test]
    public async Task ResumeNext_JumpsPastFailingStatement()
    {
        var code = @"
            On Error GoTo Handler
            Debug.Print 10 \ 0
            Debug.Print ""continued""
            Exit Sub
        Handler:
            Debug.Print Err.Number
            Resume Next
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(11), new("continued") });
    }

    [Test]
    public async Task ResumeLabel_JumpsToNamedLabel()
    {
        var code = @"
            Dim x
            x = 0
            On Error GoTo Handler
            Debug.Print 10 \ x
            Debug.Print ""after""
            Exit Sub
        RetryPoint:
            Debug.Print ""retried""
            Exit Sub
        Handler:
            x = 2
            Resume RetryPoint
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("retried") });
    }

    [Test]
    public async Task Err_Description_ReportsDivisionByZero()
    {
        var code = @"
            On Error GoTo Handler
            Debug.Print 10 \ 0
            Exit Sub
        Handler:
            Debug.Print Err.Description
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("Division by zero") });
    }

    [Test]
    public async Task Err_Clear_ResetsNumberAndDescription()
    {
        var code = @"
            On Error Resume Next
            Debug.Print 10 \ 0
            Debug.Print Err.Number
            Err.Clear
            Debug.Print Err.Number
            Debug.Print Err.Description
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(11), new(0), new("") });
    }

    [Test]
    public async Task Err_Raise_TriggersHandlerWithGivenNumber()
    {
        var code = @"
            On Error GoTo Handler
            Err.Raise 53
            Debug.Print ""not reached""
            Exit Sub
        Handler:
            Debug.Print Err.Number
            Debug.Print Err.Description
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(53), new("File not found") });
    }

    [Test]
    public async Task ErrorStatement_RaisesGivenError()
    {
        var code = @"
            On Error GoTo Handler
            Error 6
            Debug.Print ""not reached""
            Exit Sub
        Handler:
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(6) });
    }

    [Test]
    public async Task Err_NumberAssignment_SetsNumber()
    {
        var code = @"
            On Error Resume Next
            Debug.Print 10 \ 0
            Err.Number = 42
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(42) });
    }

    [Test]
    public async Task OnErrorGoTo_UndefinedLabel_ThrowsCompileError()
    {
        var code = @"
            On Error GoTo Nowhere
            Debug.Print 10 \ 0
        ";

        Assert.ThrowsAsync<VBCompileErrorException>(async () => await Run(code));
    }

    [Test]
    public async Task ResumeWithoutError_RaisesTrappableError20()
    {
        // VB6: Resume with no active error is error 20, and it is
        // trappable by the active handler.
        var code = @"
            On Error GoTo Handler
            Resume
            Exit Sub
        Handler:
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(20) });
    }

    [Test]
    public async Task ErrorInHandler_PropagatesWithoutRehandling()
    {
        var code = @"
            On Error GoTo Handler
            Debug.Print 10 \ 0
            Exit Sub
        Handler:
            Debug.Print 10 \ 0
        ";

        Assert.ThrowsAsync<VBRunTimeException>(async () => await Run(code));
    }
}
