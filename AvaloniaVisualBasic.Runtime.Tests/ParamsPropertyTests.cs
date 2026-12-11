using AvaloniaVisualBasic.Runtime.Interpreter;

namespace AvaloniaVisualBasic.Runtime.Tests;

// VB7 M2 phase 3b: parameter binding, user-defined Functions, ByRef /
// ByVal, ParamArray, and module-level Property Get / Let / Set.
// Limits, stated here rather than silently guessed:
//  - There is no class-module / instance model yet, so properties are
//    module-level only: `obj.Prop` (instance member access) is not
//    supported, and `Dim x As New MyClass` is not supported.
//  - A ByRef argument that is a UDT field (`p.X`) behaves as ByVal;
//    plain variables and array elements are the supported ByRef targets.
//  - Named arguments (`Foo x:=1`) are not supported by the grammar.
public class ParamsPropertyTests : BaseVBTestFixture
{
    // ---- Functions and parameter binding ----

    [Test]
    public async Task Function_WithParameters_ReturnsValue()
    {
        var code = @"
            Function Add(a As Integer, b As Integer) As Integer
                Add = a + b
            End Function
            Dim x As Integer
            x = Add(3, 4)
            Debug.Print x
            Debug.Print Add(10, -2)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(7), new(8) });
    }

    [Test]
    public async Task Function_ZeroArgs_CalledWithParensAndBare()
    {
        var code = @"
            Function Answer() As Integer
                Answer = 42
            End Function
            Debug.Print Answer()
            Debug.Print Answer
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(42), new(42) });
    }

    [Test]
    public async Task Function_Recursion()
    {
        var code = @"
            Function Fact(n As Integer) As Integer
                If n <= 1 Then
                    Fact = 1
                Else
                    Fact = n * Fact(n - 1)
                End If
            End Function
            Debug.Print Fact(5)
            Debug.Print Fact(0)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(120), new(1) });
    }

    [Test]
    public async Task Function_ExitFunction_StopsBody()
    {
        var code = @"
            Function FirstPositive(a As Integer, b As Integer) As Integer
                If a > 0 Then
                    FirstPositive = a
                    Exit Function
                End If
                FirstPositive = b
            End Function
            Debug.Print FirstPositive(3, 9)
            Debug.Print FirstPositive(-1, 9)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(3), new(9) });
    }

    [Test]
    public async Task Function_ReturnsTypeDefaultWhenNeverAssigned()
    {
        var code = @"
            Function NeverSet() As Integer
            End Function
            Function NeverSetString() As String
            End Function
            Debug.Print NeverSet()
            Debug.Print NeverSetString()
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(0), new("") });
    }

    [Test]
    public async Task Function_LocalVariables_DoNotLeakToCaller()
    {
        var code = @"
            Function DoubleIt(n As Integer) As Integer
                Dim y As Integer
                y = n * 2
                DoubleIt = y
            End Function
            Debug.Print DoubleIt(21)
            Debug.Print y
        ";

        Assert.ThrowsAsync<VBVariableNotDefinedException>(async () => await Run(code));
    }

    [Test]
    public async Task Function_CanReadAndWriteModuleVariable()
    {
        var code = @"
            Dim total As Integer
            Sub AddToTotal(n As Integer)
                total = total + n
            End Sub
            AddToTotal 5
            AddToTotal 3
            Debug.Print total
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(8) });
    }

    [Test]
    public async Task Sub_WithParameters_StatementCallForms()
    {
        var code = @"
            Sub Greet(name As String)
                Debug.Print name
            End Sub
            Greet ""Bob""
            Call Greet(""Alice"")
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("Bob"), new("Alice") });
    }

    [Test]
    public async Task Function_CalledAsStatement_DiscardsReturnValue()
    {
        var code = @"
            Function Noisy(x As Integer) As Integer
                Debug.Print x
                Noisy = x * 2
            End Function
            Call Noisy(21)
            Noisy 22
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(21), new(22) });
    }

    [Test]
    public async Task OptionalParameter_UsesDefaultWhenOmitted()
    {
        var code = @"
            Function Greet(Optional name As String = ""World"") As String
                Greet = ""Hi "" & name
            End Function
            Debug.Print Greet()
            Debug.Print Greet(""Bob"")
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("Hi World"), new("Hi Bob") });
    }

    [Test]
    public async Task OptionalParameter_WithoutDefault_UsesTypeDefault()
    {
        var code = @"
            Function GetN(Optional n As Integer) As Integer
                GetN = n
            End Function
            Debug.Print GetN()
            Debug.Print GetN(7)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(0), new(7) });
    }

    [Test]
    public async Task WrongArgCount_ThrowsArgumentCountMismatch()
    {
        var tooFew = @"
            Function Add(a As Integer, b As Integer) As Integer
                Add = a + b
            End Function
            Debug.Print Add(1)
        ";
        var tooMany = @"
            Function Add(a As Integer, b As Integer) As Integer
                Add = a + b
            End Function
            Debug.Print Add(1, 2, 3)
        ";

        Assert.ThrowsAsync<VBCompileErrorException>(async () => await Run(tooFew));
        Assert.ThrowsAsync<VBCompileErrorException>(async () => await Run(tooMany));
    }

    [Test]
    public async Task SubUsedAsValue_ThrowsCompileError()
    {
        var code = @"
            Sub DoNothing()
            End Sub
            Dim x As Integer
            x = DoNothing()
        ";

        Assert.ThrowsAsync<VBCompileErrorException>(async () => await Run(code));
    }

    // ---- ByRef / ByVal ----

    [Test]
    public async Task ByRef_ReflectsAssignmentToCallerVariable()
    {
        var code = @"
            Sub Inc(ByRef n As Integer)
                n = n + 1
            End Sub
            Dim x As Integer
            x = 5
            Inc x
            Debug.Print x
            Call Inc(x)
            Debug.Print x
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(6), new(7) });
    }

    [Test]
    public async Task ByVal_DoesNotReflectAssignment()
    {
        var code = @"
            Sub Inc(ByVal n As Integer)
                n = n + 1
            End Sub
            Dim x As Integer
            x = 5
            Inc x
            Debug.Print x
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(5) });
    }

    [Test]
    public async Task DefaultPassing_IsByRef()
    {
        // VB6 passes ByRef when neither keyword is given.
        var code = @"
            Sub Inc(n As Integer)
                n = n + 1
            End Sub
            Dim x As Integer
            x = 5
            Inc x
            Debug.Print x
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(6) });
    }

    [Test]
    public async Task ByRef_ExpressionArgument_BehavesAsByVal()
    {
        var code = @"
            Sub Inc(ByRef n As Integer)
                n = n + 1
            End Sub
            Dim x As Integer
            x = 5
            Call Inc(x + 1)
            Debug.Print x
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(5) });
    }

    [Test]
    public async Task ByRef_CallSiteByVal_ForcesCopy()
    {
        var code = @"
            Sub Inc(ByRef n As Integer)
                n = n + 1
            End Sub
            Dim x As Integer
            x = 5
            Call Inc(ByVal x)
            Debug.Print x
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(5) });
    }

    [Test]
    public async Task ByRef_ArrayElement_WritesBack()
    {
        var code = @"
            Sub Bump(ByRef v As Integer)
                v = v + 10
            End Sub
            Dim a(2) As Integer
            a(1) = 5
            Call Bump(a(1))
            Debug.Print a(1)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(15) });
    }

    [Test]
    public async Task ByRef_ChainsThroughNestedCall()
    {
        var code = @"
            Sub Inner(ByRef n As Integer)
                n = n * 2
            End Sub
            Sub Outer(ByRef n As Integer)
                Inner n
            End Sub
            Dim x As Integer
            x = 3
            Outer x
            Debug.Print x
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(6) });
    }

    // ---- ParamArray ----

    [Test]
    public async Task ParamArray_SumsExtraArguments()
    {
        var code = @"
            Function SumAll(ParamArray nums() As Variant) As Integer
                Dim i As Integer
                Dim total As Integer
                total = 0
                For i = LBound(nums) To UBound(nums)
                    total = total + nums(i)
                Next
                SumAll = total
            End Function
            Debug.Print SumAll(1, 2, 3)
            Debug.Print SumAll(10)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(6), new(10) });
    }

    [Test]
    public async Task ParamArray_WithFixedParamsBeforeIt()
    {
        var code = @"
            Function JoinParts(sep As String, ParamArray parts() As Variant) As String
                Dim r As String
                Dim i As Integer
                r = """"
                For i = LBound(parts) To UBound(parts)
                    If i > LBound(parts) Then r = r & sep
                    r = r & parts(i)
                Next
                JoinParts = r
            End Function
            Debug.Print JoinParts(""-"", ""a"", ""b"", ""c"")
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("a-b-c") });
    }

    [Test]
    public async Task ParamArray_Empty_GivesUnallocatedArray()
    {
        // UBound of an unallocated array is VB6 error 9; On Error Resume
        // Next turns that into the observable "no arguments" case.
        var code = @"
            Function HowMany(ParamArray a() As Variant) As Integer
                On Error Resume Next
                ' Err is shared across calls, so clear it: a previous
                ' call's error 9 must not leak into this call.
                Err.Clear
                HowMany = UBound(a) + 1
                If Err.Number <> 0 Then HowMany = 0
            End Function
            Debug.Print HowMany()
            Debug.Print HowMany(1, 2)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(0), new(2) });
    }

    // ---- Property Get / Let / Set (module-level only) ----

    [Test]
    public async Task PropertyGet_ReturnsValueAsExpression()
    {
        var code = @"
            Dim mCount As Integer
            Property Get Count() As Integer
                Count = mCount
            End Property
            Debug.Print Count
            Dim x As Integer
            x = Count
            Debug.Print x
            Debug.Print Count + 10
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(0), new(0), new(10) });
    }

    [Test]
    public async Task PropertyLet_AssignsThroughProcedure()
    {
        var code = @"
            Dim mCount As Integer
            Property Get Count() As Integer
                Count = mCount
            End Property
            Property Let Count(ByVal v As Integer)
                mCount = v
            End Property
            Count = 5
            Debug.Print Count
            Count = Count + 2
            Debug.Print Count
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(5), new(7) });
    }

    [Test]
    public async Task PropertyGetAndLet_WithIndexParameter()
    {
        var code = @"
            Dim mItems(2) As String
            Property Get Item(Index As Integer) As String
                Item = mItems(Index)
            End Property
            Property Let Item(Index As Integer, ByVal v As String)
                mItems(Index) = v
            End Property
            Item(1) = ""hello""
            Debug.Print Item(1)
            Item(2) = ""world""
            Debug.Print Item(2)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("hello"), new("world") });
    }

    [Test]
    public async Task PropertySet_InvokedBySetStatement()
    {
        // No class instances exist yet, so the Set value here is Nothing;
        // the test proves the Set procedure runs and receives the value.
        var code = @"
            Dim setCalled As Boolean
            Dim stored As Variant
            Property Set Thing(v)
                setCalled = True
                stored = v
            End Property
            Property Get Thing() As Variant
                Thing = stored
            End Property
            Set Thing = Nothing
            Debug.Print setCalled
            Debug.Print Thing
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(true), Vb6Value.Nothing });
    }

    [Test]
    public async Task PropertyAssignWithoutLet_Throws()
    {
        // A Get-only property cannot be assigned to.
        var code = @"
            Dim mCount As Integer
            Property Get Count() As Integer
                Count = mCount
            End Property
            Count = 5
        ";

        Assert.ThrowsAsync<VBRunTimeException>(async () => await Run(code));
    }
}
