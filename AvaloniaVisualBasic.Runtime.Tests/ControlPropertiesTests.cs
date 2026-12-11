using Avalonia.Controls;
using AvaloniaVisualBasic.Runtime.BuiltinControls;
using AvaloniaVisualBasic.Runtime.Components;
using AvaloniaVisualBasic.Runtime.Interpreter;

namespace AvaloniaVisualBasic.Runtime.Tests;

// VB7 M3 phase 1: P0 control properties/events.
//
// Controls are allocated into the interpreter exactly like VBLoader does
// at run time (AllocVariable with a Vb6Value holding the Avalonia
// control), so the VB code below exercises the real member read/write
// and method-call paths. Avalonia controls instantiate headlessly here;
// only visual rendering / focus behaviour is NOT covered (see BUILD-LOG).
public class ControlPropertiesTests : BaseVBTestFixture
{
    private void Alloc(string name, Control control)
    {
        context.AllocVariable(rootEnv, name, new Vb6Value(control));
    }

    [Test]
    public async Task ListBox_AddItem_ListCount_List_Read()
    {
        Alloc("List1", new VBListBox());
        await Run(@"
            List1.AddItem ""apple""
            List1.AddItem ""banana""
            List1.AddItem ""cherry""
            Debug.Print List1.ListCount
            Debug.Print List1.List(0)
            Debug.Print List1.List(1)
            Debug.Print List1.List(2)
        ");

        AssertDebugLog(new List<Vb6Value> { new(3), new("apple"), new("banana"), new("cherry") });
    }

    [Test]
    public async Task ListBox_AddItem_WithIndex_Inserts()
    {
        Alloc("List1", new VBListBox());
        await Run(@"
            List1.AddItem ""apple""
            List1.AddItem ""cherry""
            List1.AddItem ""banana"", 1
            Debug.Print List1.ListCount
            Debug.Print List1.List(1)
        ");

        AssertDebugLog(new List<Vb6Value> { new(3), new("banana") });
    }

    [Test]
    public async Task ListBox_AddItem_WorksWhenItemsSourceIsSet()
    {
        // Regression test: a .frm-loaded list has ItemsSource set, and
        // Avalonia throws InvalidOperationException if you mutate Items
        // while ItemsSource is in use. AddItem must go through the source.
        Alloc("List1", new VBListBox { ItemsSource = new List<string> { "a", "b" } });
        await Run(@"
            List1.AddItem ""c""
            Debug.Print List1.ListCount
            Debug.Print List1.List(2)
        ");

        AssertDebugLog(new List<Vb6Value> { new(3), new("c") });
    }

    [Test]
    public async Task ListBox_RemoveItem_And_Clear()
    {
        Alloc("List1", new VBListBox());
        await Run(@"
            List1.AddItem ""apple""
            List1.AddItem ""banana""
            List1.AddItem ""cherry""
            List1.RemoveItem 0
            Debug.Print List1.ListCount
            Debug.Print List1.List(0)
            List1.Clear
            Debug.Print List1.ListCount
        ");

        AssertDebugLog(new List<Vb6Value> { new(2), new("banana"), new(0) });
    }

    [Test]
    public async Task ListBox_ListIndex_GetAndSet()
    {
        Alloc("List1", new VBListBox());
        await Run(@"
            List1.AddItem ""apple""
            List1.AddItem ""banana""
            Debug.Print List1.ListIndex
            List1.ListIndex = 1
            Debug.Print List1.ListIndex
            Debug.Print List1.List(List1.ListIndex)
        ");

        AssertDebugLog(new List<Vb6Value> { new(-1), new(1), new("banana") });
    }

    [Test]
    public async Task ListBox_ListItem_Write()
    {
        Alloc("List1", new VBListBox());
        await Run(@"
            List1.AddItem ""apple""
            List1.List(0) = ""apricot""
            Debug.Print List1.List(0)
        ");

        AssertDebugLog(new List<Vb6Value> { new("apricot") });
    }

    [Test]
    public async Task ListBox_BadIndex_IsError381()
    {
        Alloc("List1", new VBListBox());
        await Run(@"
            On Error Resume Next
            List1.AddItem ""apple""
            List1.RemoveItem 5
            Debug.Print Err.Number
            Debug.Print List1.List(9)
            Debug.Print Err.Number
        ");

        AssertDebugLog(new List<Vb6Value> { new(381), new(381) });
    }

    [Test]
    public async Task ComboBox_AddItem_ListCount_ListIndex_Text()
    {
        Alloc("Combo1", new VBComboBox());
        await Run(@"
            Combo1.AddItem ""red""
            Combo1.AddItem ""green""
            Debug.Print Combo1.ListCount
            Debug.Print Combo1.List(1)
            Combo1.ListIndex = 0
            Debug.Print Combo1.ListIndex
            Combo1.Text = ""typed""
            Debug.Print Combo1.Text
        ");

        AssertDebugLog(new List<Vb6Value> { new(2), new("green"), new(0), new("typed") });
    }

    [Test]
    public async Task TextBox_Text_MultiLine_MaxLength_PasswordChar()
    {
        Alloc("Text1", new VBTextBox());
        await Run(@"
            Text1.Text = ""hello""
            Debug.Print Text1.Text
            Text1.MultiLine = True
            Debug.Print Text1.MultiLine
            Text1.MaxLength = 5
            Debug.Print Text1.MaxLength
            Text1.PasswordChar = ""*""
            Debug.Print Text1.PasswordChar
            Text1.PasswordChar = """"
            Debug.Print Text1.PasswordChar
        ");

        AssertDebugLog(new List<Vb6Value> { new("hello"), new(true), new(5), new("*"), new("") });
    }

    [Test]
    public async Task TextBox_SelStart_SelLength_SelText()
    {
        Alloc("Text1", new VBTextBox());
        await Run(@"
            Text1.Text = ""hello""
            Text1.SelStart = 1
            Text1.SelLength = 2
            Debug.Print Text1.SelStart
            Debug.Print Text1.SelLength
            Debug.Print Text1.SelText
            Text1.SelText = ""XX""
            Debug.Print Text1.Text
        ");

        AssertDebugLog(new List<Vb6Value> { new(1), new(2), new("el"), new("hXXlo") });
    }

    [Test]
    public async Task TextBox_Locked_IsReadOnly()
    {
        Alloc("Text1", new VBTextBox());
        await Run(@"
            Text1.Locked = True
            Debug.Print Text1.Locked
        ");

        AssertDebugLog(new List<Vb6Value> { new(true) });
    }

    [Test]
    public async Task CheckBox_Value_IntAndBool()
    {
        Alloc("Check1", new VBCheckBox());
        await Run(@"
            Debug.Print Check1.Value
            Check1.Value = 1
            Debug.Print Check1.Value
            Check1.Value = True
            Debug.Print Check1.Value
            Check1.Value = False
            Debug.Print Check1.Value
        ");

        AssertDebugLog(new List<Vb6Value> { new(0), new(1), new(1), new(0) });
    }

    [Test]
    public async Task OptionButton_Value_IsBoolean()
    {
        // VB6 OptionButton.Value is Boolean (unlike CheckBox.Value, which
        // is Integer 0/1/2), so `If Option1.Value Then` must work.
        Alloc("Option1", new VBOptionButton());
        await Run(@"
            Debug.Print Option1.Value
            Option1.Value = True
            Debug.Print Option1.Value
            If Option1.Value Then
                Debug.Print ""on""
            End If
            Option1.Value = 0
            Debug.Print Option1.Value
        ");

        AssertDebugLog(new List<Vb6Value> { new(false), new(true), new("on"), new(false) });
    }

    [Test]
    public async Task CommandButton_Default_Cancel_Enabled()
    {
        Alloc("Command1", new VBCommandButton());
        await Run(@"
            Debug.Print Command1.Default
            Command1.Default = True
            Debug.Print Command1.Default
            Command1.Cancel = True
            Debug.Print Command1.Cancel
            Command1.Enabled = False
            Debug.Print Command1.Enabled
        ");

        AssertDebugLog(new List<Vb6Value> { new(false), new(true), new(true), new(false) });
    }

    [Test]
    public async Task Timer_Interval_Enabled()
    {
        Alloc("Timer1", new VBTimer());
        await Run(@"
            Timer1.Interval = 250
            Debug.Print Timer1.Interval
            Timer1.Enabled = False
            Debug.Print Timer1.Enabled
        ");

        AssertDebugLog(new List<Vb6Value> { new(250), new(false) });
    }

    [Test]
    public async Task ScrollBar_Min_Max_SmallChange_LargeChange_Value()
    {
        Alloc("HScroll1", new VBScrollBar());
        await Run(@"
            HScroll1.Min = 10
            HScroll1.Max = 200
            HScroll1.SmallChange = 2
            HScroll1.LargeChange = 20
            HScroll1.Value = 42
            Debug.Print HScroll1.Min
            Debug.Print HScroll1.Max
            Debug.Print HScroll1.SmallChange
            Debug.Print HScroll1.LargeChange
            Debug.Print HScroll1.Value
        ");

        AssertDebugLog(new List<Vb6Value> { new(10), new(200), new(2), new(20), new(42) });
    }

    [Test]
    public async Task Frame_Caption_GetAndSet()
    {
        Alloc("Frame1", new VBFrame());
        await Run(@"
            Frame1.Caption = ""Options""
            Debug.Print Frame1.Caption
        ");

        AssertDebugLog(new List<Vb6Value> { new("Options") });
    }

    // Full ComponentClass.Instantiate cannot run headlessly: it constructs
    // a Cursor (needs the ICursorFactory platform service) and resolves
    // system-color brushes through Application.Current. So the design-time
    // wiring is verified here at the property-declaration level, and the
    // runtime behaviour (ItemsSource wrapping, SelectedIndex, Text) is
    // covered by the interpreter tests above plus code inspection.
    [Test]
    public void ComponentPropertyLists_DeclareNewM3Properties()
    {
        Assert.That(ComboBoxComponentClass.Instance.PropertiesByName.ContainsKey("ListIndex"), Is.True);
        Assert.That(ComboBoxComponentClass.Instance.PropertiesByName.ContainsKey("ListCount"), Is.True);
        Assert.That(ComboBoxComponentClass.Instance.PropertiesByName.ContainsKey("Text"), Is.True);
        Assert.That(ListBoxComponentClass.Instance.PropertiesByName.ContainsKey("ListIndex"), Is.True);
        Assert.That(ListBoxComponentClass.Instance.PropertiesByName.ContainsKey("ListCount"), Is.True);
        Assert.That(TextBoxComponentClass.Instance.PropertiesByName.ContainsKey("MultiLine"), Is.True);
        Assert.That(TextBoxComponentClass.Instance.PropertiesByName.ContainsKey("MaxLength"), Is.True);
        Assert.That(TextBoxComponentClass.Instance.PropertiesByName.ContainsKey("PasswordChar"), Is.True);
        Assert.That(TextBoxComponentClass.Instance.PropertiesByName.ContainsKey("Locked"), Is.True);
        Assert.That(CommandButtonComponentClass.Instance.PropertiesByName.ContainsKey("Default"), Is.True);
        Assert.That(CommandButtonComponentClass.Instance.PropertiesByName.ContainsKey("Cancel"), Is.True);
    }
}
