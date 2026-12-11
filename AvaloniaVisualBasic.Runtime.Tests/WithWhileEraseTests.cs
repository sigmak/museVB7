using AvaloniaVisualBasic.Runtime.Interpreter;

namespace AvaloniaVisualBasic.Runtime.Tests;

// VB7 M2 phase 2: With blocks, While...Wend, Erase, ReDim Preserve.
public class WithWhileEraseTests : BaseVBTestFixture
{
    [Test]
    public async Task With_DebugPrint_UsesWithObject()
    {
        var code = @"
            With Debug
                .Print ""inside""
            End With
            Debug.Print ""outside""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("inside"), new("outside") });
    }

    [Test]
    public async Task With_NestedBlocks_ResolveInnermostFirst()
    {
        var code = @"
            With Debug
                .Print ""outer""
                With Debug
                    .Print ""inner""
                End With
                .Print ""outer again""
            End With
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("outer"), new("inner"), new("outer again") });
    }

    [Test]
    public async Task MemberCallWithoutWith_RaisesError91()
    {
        var code = @"
            On Error GoTo Handler
            .Print ""x""
            Debug.Print ""not reached""
            Exit Sub
        Handler:
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(91) });
    }

    [Test]
    public async Task WhileWend_CountsUp()
    {
        var code = @"
            Dim i
            i = 0
            While i < 5
                Debug.Print i
                i = i + 1
            Wend
            Debug.Print ""done""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value>
        {
            new(0), new(1), new(2), new(3), new(4), new("done")
        });
    }

    [Test]
    public async Task WhileWend_FalseCondition_RunsZeroTimes()
    {
        var code = @"
            Dim i
            i = 10
            While i < 5
                Debug.Print ""never""
            Wend
            Debug.Print ""done""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("done") });
    }

    [Test]
    public async Task WhileWend_ExitSub_PropagatesOut()
    {
        var code = @"
            Dim i
            i = 0
            While i < 10
                If i = 3 Then
                    Exit Sub
                End If
                Debug.Print i
                i = i + 1
            Wend
            Debug.Print ""not reached""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(0), new(1), new(2) });
    }

    [Test]
    public async Task Erase_FixedArray_ResetsElementsToDefault()
    {
        var code = @"
            Dim a(2) As Integer
            a(0) = 10
            a(1) = 20
            a(2) = 30
            Erase a
            Debug.Print a(0)
            Debug.Print a(1)
            Debug.Print a(2)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(0), new(0), new(0) });
    }

    [Test]
    public async Task Erase_DynamicArray_Deallocates()
    {
        var code = @"
            Dim a() As Integer
            ReDim a(2)
            a(0) = 10
            Erase a
            On Error GoTo Handler
            Debug.Print a(0)
            Debug.Print ""not reached""
            Exit Sub
        Handler:
            Debug.Print Err.Number
        ";

        await Run(code);

        // Accessing a deallocated dynamic array is a runtime error.
        AssertDebugLog(new List<Vb6Value> { new(9) });
    }

    [Test]
    public async Task Erase_NonArray_RaisesTypeMismatch()
    {
        var code = @"
            Dim x
            x = 5
            On Error GoTo Handler
            Erase x
            Debug.Print ""not reached""
            Exit Sub
        Handler:
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(13) });
    }

    [Test]
    public async Task ReDimPreserve_KeepsExistingValues()
    {
        var code = @"
            Dim a() As Integer
            ReDim a(2)
            a(0) = 10
            a(1) = 20
            a(2) = 30
            ReDim Preserve a(4)
            Debug.Print a(0)
            Debug.Print a(1)
            Debug.Print a(2)
            Debug.Print a(3)
            Debug.Print a(4)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(10), new(20), new(30), new(0), new(0) });
    }

    [Test]
    public async Task ReDimPreserve_Shrink_TruncatesValues()
    {
        var code = @"
            Dim a() As Integer
            ReDim a(3)
            a(0) = 1
            a(1) = 2
            a(2) = 3
            a(3) = 4
            ReDim Preserve a(1)
            Debug.Print a(0)
            Debug.Print a(1)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(1), new(2) });
    }

    [Test]
    public async Task ReDimPreserve_ChangeDimensions_RaisesError9()
    {
        var code = @"
            Dim a() As Integer
            ReDim a(2)
            On Error GoTo Handler
            ReDim Preserve a(1, 2)
            Debug.Print ""not reached""
            Exit Sub
        Handler:
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(9) });
    }

    [Test]
    public async Task ReDim_FixedArray_RaisesError10()
    {
        var code = @"
            Dim a(2) As Integer
            On Error GoTo Handler
            ReDim a(5)
            Debug.Print ""not reached""
            Exit Sub
        Handler:
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(10) });
    }
}
