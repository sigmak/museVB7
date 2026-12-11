using AvaloniaVisualBasic.Runtime.Interpreter;
using NUnit.Framework;

namespace AvaloniaVisualBasic.Runtime.Tests;

// VB7 M6 phase 2: class modules (.cls files), instance members,
// Implements, and events on real instances. A class is a separate module
// (a `VERSION 1.0 CLASS` header plus `Attribute VB_Name`), loaded with
// Run(classCode) before the module that uses it; see
// VBClass.cs for the load-order rule.
// Limits, stated here rather than silently guessed:
// - `Class_Terminate` is never called (no deterministic destruction).
// - `Const` declared at class-module level is not visible inside the
//   class's methods (same pre-existing limit as module-level Const
//   inside Subs in standard modules).
// - `Dim x As New <Class>` creates the instance at the Dim statement
//   (VB6 creates it on first use); only Class_Initialize timing differs.
// - A class module's Public variables in a standard module are not
//   visible to a class (there is no cross-module global sharing yet).
// - `Set <Prop> = ...` inside a Property Get body assigns the return
//   variable; returning an object from a Property Get is therefore
//   written `Child = m_Child` (Let form) in these tests, not
//   `Set Child = m_Child`.
public class M6Phase2Tests : BaseVBTestFixture
{
    private async Task RunWithClasses(string mainCode, params string[] classCodes)
    {
        foreach (var classCode in classCodes)
            await Run(classCode);
        await Run(mainCode);
    }

    private const string CounterClass = @"
VERSION 1.0 CLASS
Attribute VB_Name = ""Counter""
Private m_Count As Integer
Public Sub Increment()
    m_Count = m_Count + 1
End Sub
Public Function GetCount() As Integer
    GetCount = m_Count
End Function
Public Property Get Count() As Integer
    Count = m_Count
End Property
Public Property Let Count(value As Integer)
    m_Count = value
End Property
Public Sub AddTo(ByRef n As Integer)
    n = n + m_Count
End Sub
";

    [Test]
    public async Task Class_DimAsNewCreatesInstanceAndMethodsWork()
    {
        await RunWithClasses(@"
Dim c As New Counter
Sub Main()
    c.Increment
    c.Increment
    Debug.Print c.GetCount()
    Debug.Print c.GetCount
    Debug.Print c.Count
End Sub
Main
", CounterClass);
        AssertDebugLog([new Vb6Value(2), new Vb6Value(2), new Vb6Value(2)]);
    }

    [Test]
    public async Task Class_SetNewAssignment()
    {
        await RunWithClasses(@"
Dim c As Counter
Sub Main()
    Set c = New Counter
    c.Increment
    Debug.Print c.Count
End Sub
Main
", CounterClass);
        AssertDebugLog([new Vb6Value(1)]);
    }

    [Test]
    public async Task Class_InstancesHaveSeparateState()
    {
        await RunWithClasses(@"
Dim a As New Counter
Dim b As New Counter
Sub Main()
    a.Increment
    a.Increment
    b.Increment
    Debug.Print a.Count
    Debug.Print b.Count
End Sub
Main
", CounterClass);
        AssertDebugLog([new Vb6Value(2), new Vb6Value(1)]);
    }

    [Test]
    public async Task Class_PublicVariableAsInstanceMember()
    {
        const string personClass = @"
VERSION 1.0 CLASS
Attribute VB_Name = ""Person""
Public Name As String
Public Age As Integer
";
        await RunWithClasses(@"
Dim p As New Person
Sub Main()
    p.Name = ""bob""
    p.Age = 30
    Debug.Print p.Name
    Debug.Print p.Age
End Sub
Main
", personClass);
        AssertDebugLog([new Vb6Value("bob"), new Vb6Value(30)]);
    }

    [Test]
    public void Class_PrivateFieldNotAccessibleFromOutside()
    {
        Assert.ThrowsAsync<VBMethodOrDataMemberNotFoundException>(() => RunWithClasses(@"
Dim c As New Counter
Sub Main()
    Debug.Print c.m_Count
End Sub
Main
", CounterClass));
    }

    [Test]
    public async Task Class_PropertyGetLet()
    {
        await RunWithClasses(@"
Dim c As New Counter
Sub Main()
    c.Count = 5
    c.Count = c.Count + 1
    Debug.Print c.Count
End Sub
Main
", CounterClass);
        AssertDebugLog([new Vb6Value(6)]);
    }

    [Test]
    public async Task Class_ClassInitializeRunsAtCreation()
    {
        const string seededClass = @"
VERSION 1.0 CLASS
Attribute VB_Name = ""SeededCounter""
Private m_Count As Integer
Private Sub Class_Initialize()
    m_Count = 10
End Sub
Public Property Get Count() As Integer
    Count = m_Count
End Property
";
        await RunWithClasses(@"
Dim c As New SeededCounter
Sub Main()
    Debug.Print c.Count
End Sub
Main
", seededClass);
        AssertDebugLog([new Vb6Value(10)]);
    }

    [Test]
    public async Task Class_MethodWithByRefArgument()
    {
        await RunWithClasses(@"
Dim c As New Counter
Sub Main()
    Dim x As Integer
    c.Count = 5
    x = 1
    c.AddTo x
    Debug.Print x
End Sub
Main
", CounterClass);
        AssertDebugLog([new Vb6Value(6)]);
    }

    [Test]
    public async Task Class_CallMethodWithEmptyParentheses()
    {
        await RunWithClasses(@"
Dim c As New Counter
Sub Main()
    Call c.Increment()
    Debug.Print c.Count
End Sub
Main
", CounterClass);
        AssertDebugLog([new Vb6Value(1)]);
    }

    [Test]
    public void Class_NothingInstanceMemberAccessIsError91()
    {
        var ex = Assert.ThrowsAsync<VBRunTimeException>(() => RunWithClasses(@"
Dim c As Counter
Sub Main()
    c.Increment
End Sub
Main
", CounterClass));
        Assert.That(ex!.Error.ErrNo, Is.EqualTo(91));
    }

    [Test]
    public async Task Class_IsNothingCheck()
    {
        await RunWithClasses(@"
Dim c As Counter
Sub Main()
    If c Is Nothing Then
        Debug.Print ""nothing""
    End If
    Set c = New Counter
    If c Is Nothing Then
        Debug.Print ""nothing""
    Else
        Debug.Print ""something""
    End If
End Sub
Main
", CounterClass);
        AssertDebugLog([new Vb6Value("nothing"), new Vb6Value("something")]);
    }

    [Test]
    public async Task Class_IsSameInstance()
    {
        await RunWithClasses(@"
Dim a As New Counter
Dim b As Counter
Sub Main()
    Set b = a
    If a Is b Then
        Debug.Print ""same""
    End If
    If a Is Nothing Then
        Debug.Print ""nothing""
    End If
End Sub
Main
", CounterClass);
        AssertDebugLog([new Vb6Value("same")]);
    }

    [Test]
    public async Task Class_MeRefersToInstance()
    {
        const string selfCounterClass = @"
VERSION 1.0 CLASS
Attribute VB_Name = ""SelfCounter""
Private m_Count As Integer
Public Property Get Count() As Integer
    Count = m_Count
End Property
Public Property Let Count(value As Integer)
    m_Count = value
End Property
Public Sub Bump()
    Me.Count = Me.Count + 1
End Sub
";
        await RunWithClasses(@"
Dim c As New SelfCounter
Sub Main()
    c.Bump
    c.Bump
    Debug.Print c.Count
End Sub
Main
", selfCounterClass);
        AssertDebugLog([new Vb6Value(2)]);
    }

    [Test]
    public async Task Class_WithBlockWorksOnInstance()
    {
        await RunWithClasses(@"
Dim c As New Counter
Sub Main()
    With c
        .Increment
        .Count = 7
        Debug.Print .Count
    End With
End Sub
Main
", CounterClass);
        AssertDebugLog([new Vb6Value(7)]);
    }

    [Test]
    public async Task Class_WithNewWorks()
    {
        await RunWithClasses(@"
Sub Main()
    With New Counter
        .Increment
        Debug.Print .Count
    End With
End Sub
Main
", CounterClass);
        AssertDebugLog([new Vb6Value(1)]);
    }

    [Test]
    public async Task Class_PrivateMethodCallableFromWithinClass()
    {
        const string helperClass = @"
VERSION 1.0 CLASS
Attribute VB_Name = ""Helper""
Private m_Count As Integer
Private Sub AddOne()
    m_Count = m_Count + 1
End Sub
Public Sub AddTwo()
    AddOne
    AddOne
End Sub
Public Property Get Count() As Integer
    Count = m_Count
End Property
";
        await RunWithClasses(@"
Dim h As New Helper
Sub Main()
    h.AddTwo
    Debug.Print h.Count
End Sub
Main
", helperClass);
        AssertDebugLog([new Vb6Value(2)]);
    }

    [Test]
    public void Class_PrivateMethodNotCallableFromOutside()
    {
        Assert.ThrowsAsync<VBMethodOrDataMemberNotFoundException>(() => RunWithClasses(@"
Dim h As New Helper
Sub Main()
    h.AddOne
End Sub
Main
", @"
VERSION 1.0 CLASS
Attribute VB_Name = ""Helper""
Private Sub AddOne()
End Sub
"));
    }

    [Test]
    public async Task Class_IndexedProperty()
    {
        const string itemsClass = @"
VERSION 1.0 CLASS
Attribute VB_Name = ""Items""
Private m_Items(2) As String
Public Property Get Item(index As Integer) As String
    Item = m_Items(index)
End Property
Public Property Let Item(index As Integer, value As String)
    m_Items(index) = value
End Property
";
        await RunWithClasses(@"
Dim t As New Items
Sub Main()
    t.Item(0) = ""a""
    t.Item(1) = ""b""
    Debug.Print t.Item(0)
    Debug.Print t.Item(1)
End Sub
Main
", itemsClass);
        AssertDebugLog([new Vb6Value("a"), new Vb6Value("b")]);
    }

    [Test]
    public async Task Class_PropertySetObjectMember()
    {
        // `Set Child = m_Child` inside the Property Get would invoke the
        // Property Set; the return variable is assigned with the Let form
        // instead (see the file header).
        const string nodeClass = @"
VERSION 1.0 CLASS
Attribute VB_Name = ""Node""
Public Name As String
Private m_Child As Node
Public Property Get Child() As Node
    Child = m_Child
End Property
Public Property Set Child(value As Node)
    Set m_Child = value
End Property
";
        await RunWithClasses(@"
Dim n As New Node
Dim c2 As Node
Sub Main()
    Dim kid As New Node
    kid.Name = ""kid""
    Set n.Child = kid
    Set c2 = n.Child
    Debug.Print c2.Name
End Sub
Main
", nodeClass);
        AssertDebugLog([new Vb6Value("kid")]);
    }

    [Test]
    public async Task Class_FunctionReturningClass()
    {
        const string factoryClass = @"
VERSION 1.0 CLASS
Attribute VB_Name = ""CounterFactory""
Public Function Make() As Counter
    Set Make = New Counter
End Function
";
        await RunWithClasses(@"
Dim f As New CounterFactory
Dim c As Counter
Sub Main()
    Set c = f.Make()
    c.Increment
    Debug.Print c.Count
End Sub
Main
", CounterClass, factoryClass);
        AssertDebugLog([new Vb6Value(1)]);
    }

    [Test]
    public async Task Class_MethodTakingClassParameter()
    {
        const string userClass = @"
VERSION 1.0 CLASS
Attribute VB_Name = ""CounterUser""
Public Function ReadCount(c As Counter) As Integer
    ReadCount = c.Count
End Function
";
        await RunWithClasses(@"
Dim c As New Counter
Dim u As New CounterUser
Sub Main()
    c.Count = 3
    Debug.Print u.ReadCount(c)
End Sub
Main
", CounterClass, userClass);
        AssertDebugLog([new Vb6Value(3)]);
    }

    [Test]
    public void Class_UnknownMethodIsError438()
    {
        Assert.ThrowsAsync<VBMethodOrDataMemberNotFoundException>(() => RunWithClasses(@"
Dim c As New Counter
Sub Main()
    Debug.Print c.Nope
End Sub
Main
", CounterClass));
    }

    [Test]
    public void Class_SubUsedAsValueIsCompileError()
    {
        Assert.ThrowsAsync<VBCompileErrorException>(() => RunWithClasses(@"
Dim c As New Counter
Sub Main()
    Debug.Print c.Increment()
End Sub
Main
", CounterClass));
    }

    [Test]
    public void Class_UnknownClassInNewIsCompileError()
    {
        Assert.ThrowsAsync<VBCompileErrorException>(() => Run(@"
Sub Main()
    Dim c As Object
    Set c = New NoSuchClass
End Sub
Main
"));
    }

    [Test]
    public async Task Class_ModuleLevelDimAsNew()
    {
        await RunWithClasses(@"
Dim c As New Counter
Sub Main()
    c.Increment
    Debug.Print c.Count
End Sub
Main
", CounterClass);
        AssertDebugLog([new Vb6Value(1)]);
    }

    // ---- Implements ----

    private const string AnimalInterface = @"
VERSION 1.0 CLASS
Attribute VB_Name = ""IAnimal""
Public Function Speak() As String
End Function
";

    private const string DogClass = @"
VERSION 1.0 CLASS
Attribute VB_Name = ""Dog""
Implements IAnimal
Public Function IAnimal_Speak() As String
    IAnimal_Speak = ""woof""
End Function
";

    [Test]
    public async Task Implements_CallThroughInterfaceTypedVariable()
    {
        await RunWithClasses(@"
Dim d As IAnimal
Sub Main()
    Set d = New Dog
    Debug.Print d.Speak()
End Sub
Main
", AnimalInterface, DogClass);
        AssertDebugLog([new Vb6Value("woof")]);
    }

    [Test]
    public async Task Implements_InterfaceMethodReachableThroughClassVariableToo()
    {
        // Leniency vs VB6 (which requires the interface-typed variable):
        // interface dispatch falls back the same way for a class-typed
        // variable holding the implementer.
        await RunWithClasses(@"
Dim d As Dog
Sub Main()
    Set d = New Dog
    Debug.Print d.Speak()
End Sub
Main
", AnimalInterface, DogClass);
        AssertDebugLog([new Vb6Value("woof")]);
    }

    [Test]
    public void Implements_MissingMemberIsCompileErrorAtInstantiation()
    {
        const string catClass = @"
VERSION 1.0 CLASS
Attribute VB_Name = ""Cat""
Implements IAnimal
";
        Assert.ThrowsAsync<VBCompileErrorException>(() => RunWithClasses(@"
Dim c As Cat
Sub Main()
    Set c = New Cat
End Sub
Main
", AnimalInterface, catClass));
    }

    [Test]
    public async Task Implements_InterfacePropertyGet()
    {
        const string namedInterface = @"
VERSION 1.0 CLASS
Attribute VB_Name = ""INamed""
Public Property Get Name() As String
End Property
";
        const string namedThingClass = @"
VERSION 1.0 CLASS
Attribute VB_Name = ""NamedThing""
Implements INamed
Private m_Name As String
Private Sub Class_Initialize()
    m_Name = ""thing""
End Sub
Public Property Get INamed_Name() As String
    INamed_Name = m_Name
End Property
";
        await RunWithClasses(@"
Dim n As INamed
Sub Main()
    Set n = New NamedThing
    Debug.Print n.Name
End Sub
Main
", namedInterface, namedThingClass);
        AssertDebugLog([new Vb6Value("thing")]);
    }

    // ---- Events on real instances ----

    private const string ClickerClass = @"
VERSION 1.0 CLASS
Attribute VB_Name = ""Clicker""
Public Event Clicked()
Public Event Changed(value As Integer)
Public Sub Fire()
    RaiseEvent Clicked()
End Sub
Public Sub ChangeIt(v As Integer)
    RaiseEvent Changed(v)
End Sub
";

    [Test]
    public async Task EventsOnInstance_WithEventsHandlerRuns()
    {
        await RunWithClasses(@"
Dim WithEvents c As Clicker
Sub Main()
    Set c = New Clicker
    c.Fire
    c.ChangeIt 42
End Sub
Sub c_Clicked()
    Debug.Print ""clicked""
End Sub
Sub c_Changed(value As Integer)
    Debug.Print value
End Sub
Main
", ClickerClass);
        AssertDebugLog([new Vb6Value("clicked"), new Vb6Value(42)]);
    }

    [Test]
    public async Task EventsOnInstance_NoSubscriberIsNoOp()
    {
        await RunWithClasses(@"
Dim c As Clicker
Sub Main()
    Set c = New Clicker
    c.Fire
    Debug.Print ""ok""
End Sub
Main
", ClickerClass);
        AssertDebugLog([new Vb6Value("ok")]);
    }

    [Test]
    public async Task EventsOnInstance_ReassigningWithEventsVarUnsubscribesOldInstance()
    {
        await RunWithClasses(@"
Dim WithEvents c As Clicker
Dim first As Clicker
Sub Main()
    Set first = New Clicker
    Set c = first
    Set c = New Clicker
    first.Fire
    Debug.Print ""done""
End Sub
Sub c_Clicked()
    Debug.Print ""clicked""
End Sub
Main
", ClickerClass);
        AssertDebugLog([new Vb6Value("done")]);
    }

    [Test]
    public void EventsOnInstance_WithEventsAsNewIsCompileError()
    {
        Assert.ThrowsAsync<VBCompileErrorException>(() => RunWithClasses(@"
Dim WithEvents c As New Clicker
Sub Main()
End Sub
Main
", ClickerClass));
    }
}
