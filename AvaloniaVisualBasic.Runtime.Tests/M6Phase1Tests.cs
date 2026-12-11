using AvaloniaVisualBasic.Runtime.Interpreter;
using NUnit.Framework;

namespace AvaloniaVisualBasic.Runtime.Tests;

// VB7 M6 phase 1: Event / RaiseEvent / WithEvents, Attribute statements,
// module-level Public/Private variables, Call <plain Sub>(), and variable
// file numbers (#f / the FreeFile idiom). One test per feature, plus
// error-path tests where sensible.
public class M6Phase1Tests : BaseVBTestFixture
{
    [Test]
    public async Task Event_RaiseDispatchesWithEventsHandler()
    {
        await Run(@"
Dim WithEvents src As MyClass
Event DataChanged(value As Integer)
Sub Main()
    RaiseEvent DataChanged(42)
End Sub
Sub src_DataChanged(value As Integer)
    Debug.Print value
End Sub
Main
");
        AssertDebugLog([new Vb6Value(42)]);
    }

    [Test]
    public async Task Event_NoArgumentEvent()
    {
        await Run(@"
Dim WithEvents src As MyClass
Event Ping()
Sub Main()
    RaiseEvent Ping()
End Sub
Sub src_Ping()
    Debug.Print ""pong""
End Sub
Main
");
        AssertDebugLog([new Vb6Value("pong")]);
    }

    [Test]
    public async Task Event_RaiseWithNoHandlerIsNoOp()
    {
        // VB6: raising an event nobody handles does nothing.
        await Run(@"
Event DataChanged(value As Integer)
Sub Main()
    RaiseEvent DataChanged(1)
    Debug.Print ""ok""
End Sub
Main
");
        AssertDebugLog([new Vb6Value("ok")]);
    }

    [Test]
    public async Task Event_TwoWithEventsVarsBothHandlersRunInOrder()
    {
        await Run(@"
Dim WithEvents first As MyClass
Dim WithEvents second As MyClass
Event Changed(value As Integer)
Sub Main()
    RaiseEvent Changed(7)
End Sub
Sub first_Changed(value As Integer)
    Debug.Print ""first""
    Debug.Print value
End Sub
Sub second_Changed(value As Integer)
    Debug.Print ""second""
    Debug.Print value
End Sub
Main
");
        AssertDebugLog([new Vb6Value("first"), new Vb6Value(7), new Vb6Value("second"), new Vb6Value(7)]);
    }

    [Test]
    public async Task Event_HandlerCanModifyByRefArgument()
    {
        // Event parameters are ByRef by default, as for procedures.
        await Run(@"
Dim WithEvents src As MyClass
Event Adjust(n As Integer)
Sub Main()
    Dim x As Integer
    x = 1
    RaiseEvent Adjust(x)
    Debug.Print x
End Sub
Sub src_Adjust(n As Integer)
    n = n + 10
End Sub
Main
");
        AssertDebugLog([new Vb6Value(11)]);
    }

    [Test]
    public void Event_RaiseUndeclaredEventIsCompileError()
    {
        Assert.ThrowsAsync<VBCompileErrorException>(() => Run(@"
Sub Main()
    RaiseEvent NoSuchEvent(1)
End Sub
Main
"));
    }

    [Test]
    public async Task Attribute_HeaderLinesAreIgnored()
    {
        // Real VB6 .frm/.bas header lines, at the top of the module and
        // inside a procedure body: they carry no runtime meaning.
        await Run(@"
Attribute VB_Name = ""Form1""
Attribute VB_GlobalNameSpace = False
Attribute VB_Creatable = False
Attribute VB_PredeclaredId = True
Attribute VB_Exposed = False
Dim x As Integer
Sub Main()
    Attribute VB_Name = ""ignored here too""
    x = 5
    Debug.Print x
End Sub
Main
");
        AssertDebugLog([new Vb6Value(5)]);
    }

    [Test]
    public async Task PublicAndPrivateModuleVariables_BehaveLikeDim()
    {
        await Run(@"
Public greeting As String
Private counter As Integer
Sub Main()
    greeting = ""hi""
    counter = 3
    Bump
    Debug.Print greeting
    Debug.Print counter
End Sub
Sub Bump()
    counter = counter + 1
End Sub
Main
");
        AssertDebugLog([new Vb6Value("hi"), new Vb6Value(4)]);
    }

    [Test]
    public async Task Call_PlainSubWithEmptyParentheses()
    {
        await Run(@"
Sub Main()
    Call cmdAdd_Click()
    Call Helper()
End Sub
Sub cmdAdd_Click()
    Debug.Print ""clicked""
End Sub
Sub Helper()
    Debug.Print ""helped""
End Sub
Main
");
        AssertDebugLog([new Vb6Value("clicked"), new Vb6Value("helped")]);
    }

    [Test]
    public async Task Call_MemberProcedureWithEmptyParentheses()
    {
        await Run(@"
Dim sb As Object
Sub Main()
    Set sb = DotNet.New(""System.Text.StringBuilder"")
    Call DotNet.Invoke(sb, ""Append"", ""abc"")
    Call sb.Clear()
    Debug.Print DotNet.Invoke(sb, ""ToString"")
End Sub
Main
");
        AssertDebugLog([new Vb6Value("")]);
    }

    [Test]
    public async Task VariableFileNumber_FreeFileIdiom()
    {
        var path = Path.Combine(Path.GetTempPath(), "vb7_m6_" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            await Run($@"
Dim f As Integer
Sub Main()
    f = FreeFile
    Open ""{path}"" For Output As #f
    Print #f, ""hello""
    Close #f
    f = FreeFile
    Open ""{path}"" For Input As #f
    Dim s As String
    Line Input #f, s
    Close #f
    Debug.Print s
End Sub
Main
");
            AssertDebugLog([new Vb6Value("hello")]);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Test]
    public void VariableFileNumber_UndefinedVariableIsError()
    {
        Assert.ThrowsAsync<VBVariableNotDefinedException>(() => Run(@"
Sub Main()
    Print #z, ""x""
End Sub
Main
"));
    }

    [Test]
    public void VariableFileNumber_NonIntegerVariableIsTypeMismatch()
    {
        Assert.ThrowsAsync<VBRunTimeException>(() => Run(@"
Dim f As String
Sub Main()
    f = ""abc""
    Open ""C:\nonexistent_vb7_m6.txt"" For Output As #f
End Sub
Main
"));
    }
}
