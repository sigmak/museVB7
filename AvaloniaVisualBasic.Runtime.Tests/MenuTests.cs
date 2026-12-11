using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using AvaloniaVisualBasic.Runtime.BuiltinControls;
using AvaloniaVisualBasic.Runtime.Components;
using AvaloniaVisualBasic.Runtime.Interpreter;
using AvaloniaVisualBasic.Runtime.ProjectElements;
using AvaloniaVisualBasic.Runtime.Serialization;

namespace AvaloniaVisualBasic.Runtime.Tests;

// VB7 M3 phase 2: Menu Click / runtime bindings / submenu handling.
//
// The Click dispatch is tested end to end: the menu item lives under a
// test execution root (a Canvas implementing IModuleExecutionRoot that
// forwards to the interpreter), exactly like a real form window does.
// Visual rendering of the menu bar is NOT covered here (see BUILD-LOG).
public class MenuTests : BaseVBTestFixture
{
    private const string MenuForm = @"
VERSION 5.00
Begin VB.Form Form1
   Caption         =   ""Form1""
   ClientHeight    =   3000
   ClientLeft      =   0
   ClientTop       =   0
   ClientWidth     =   4000
   Begin VB.Menu mnuFile
      Caption         =   ""&File""
      Begin VB.Menu mnuNew
         Caption         =   ""&New""
      End
      Begin VB.Menu mnuOpen
         Caption         =   ""&Open""
      End
      Begin VB.Menu mnuSep
         Caption         =   ""-""
      End
      Begin VB.Menu mnuExit
         Caption         =   ""E&xit""
      End
   End
   Begin VB.Menu mnuHelp
      Caption         =   ""&Help""
      Begin VB.Menu mnuAbout
         Caption         =   ""&About...""
      End
   End
End
";

    private sealed class TestErrorSink : IDeserializeErrorSink
    {
        public List<string> Errors { get; } = new();
        public void LogError(string error) => Errors.Add(error);
    }

    // A form window stand-in: the execution root a control's Click
    // handler looks for up the visual tree.
    private sealed class TestExecutionRoot : Canvas, IModuleExecutionRoot
    {
        private readonly BasicInterpreter interpreter;

        public TestExecutionRoot(BasicInterpreter interpreter) => this.interpreter = interpreter;

        public void ExecuteSub(string name) =>
            interpreter.ExecuteSub(name, null, true).GetAwaiter().GetResult();
    }

    private FormDefinition DeserializeMenuForm()
    {
        var project = new ProjectDefinition(VBProjectType.EXE, "Test");
        var form = new FormDeserializer().Deserialize(project, MenuForm, new TestErrorSink());
        Assert.That(form, Is.Not.Null);
        return form!;
    }

    private static ComponentInstance MenuInstance(string name) =>
        new ComponentInstance(MenuComponentClass.Instance, name);

    [Test]
    public void Deserialize_NestedMenus_PopulateSubItems()
    {
        var form = DeserializeMenuForm();

        var file = form.Components.Single(c => c.GetPropertyOrDefault(VBProperties.NameProperty) == "mnuFile");
        var fileSubItems = file.GetPropertyOrDefault(MenuComponentClass.SubItemsProperty);
        Assert.That(fileSubItems, Is.Not.Null);
        Assert.That(fileSubItems!.Select(c => c.GetPropertyOrDefault(VBProperties.NameProperty)).ToList(),
            Is.EqualTo(new List<string?> { "mnuNew", "mnuOpen", "mnuSep", "mnuExit" }));

        var help = form.Components.Single(c => c.GetPropertyOrDefault(VBProperties.NameProperty) == "mnuHelp");
        var helpSubItems = help.GetPropertyOrDefault(MenuComponentClass.SubItemsProperty);
        Assert.That(helpSubItems!.Select(c => c.GetPropertyOrDefault(VBProperties.NameProperty)).ToList(),
            Is.EqualTo(new List<string?> { "mnuAbout" }));

        var exit = form.Components.Single(c => c.GetPropertyOrDefault(VBProperties.NameProperty) == "mnuExit");
        Assert.That(exit.GetPropertyOrDefault(MenuComponentClass.SubItemsProperty), Is.Null);
    }

    [Test]
    public void Instantiate_BuildsMenuTree_AndSeparator()
    {
        var file = MenuInstance("mnuFile")
            .SetProperty(VBProperties.CaptionProperty, "&File")
            .SetProperty(MenuComponentClass.SubItemsProperty, new List<ComponentInstance>
            {
                MenuInstance("mnuNew").SetProperty(VBProperties.CaptionProperty, "&New"),
                MenuInstance("mnuSep").SetProperty(VBProperties.CaptionProperty, "-"),
                MenuInstance("mnuExit").SetProperty(VBProperties.CaptionProperty, "E&xit")
                    .SetProperty(VBProperties.CheckedProperty, true),
            });

        var item = (MenuItem)MenuComponentClass.Instance.Instantiate(file);
        Assert.That(item.Header, Is.EqualTo("&File"));
        Assert.That(item.Items.Count, Is.EqualTo(3));
        Assert.That(((MenuItem)item.Items[0]!).Header, Is.EqualTo("&New"));
        // A "-" caption is a separator line, not a clickable item.
        Assert.That(item.Items[1], Is.InstanceOf<Separator>());
        var exit = (MenuItem)item.Items[2]!;
        Assert.That(exit.Header, Is.EqualTo("E&xit"));
        Assert.That(exit.IsChecked, Is.True);
        Assert.That(exit.ToggleType, Is.EqualTo(MenuItemToggleType.CheckBox));
    }

    [Test]
    public async Task RuntimeBindings_Caption_Enabled_Checked_Visible()
    {
        var item = (MenuItem)MenuComponentClass.Instance.Instantiate(
            MenuInstance("mnuFile").SetProperty(VBProperties.CaptionProperty, "&File"));
        context.AllocVariable(rootEnv, "mnuFile", new Vb6Value(item));
        await Run(@"
            mnuFile.Caption = ""&File!""
            mnuFile.Enabled = False
            mnuFile.Checked = True
            mnuFile.Visible = False
            Debug.Print mnuFile.Caption
            Debug.Print mnuFile.Enabled
            Debug.Print mnuFile.Checked
            Debug.Print mnuFile.Visible
        ");

        AssertDebugLog(new List<Vb6Value> { new("&File!"), new(false), new(true), new(false) });
        Assert.That(item.ToggleType, Is.EqualTo(MenuItemToggleType.CheckBox));
    }

    [Test]
    public async Task Click_DispatchesToHandler()
    {
        var interpreter = await RunAndKeepInterpreter(@"
            Private Sub mnuExit_Click()
                Debug.Print ""exit-clicked""
            End Sub
        ");
        var root = new TestExecutionRoot(interpreter);
        var menu = new Menu();
        root.Children.Add(menu);
        var item = (MenuItem)MenuComponentClass.Instance.Instantiate(
            MenuInstance("mnuExit").SetProperty(VBProperties.CaptionProperty, "E&xit"));
        menu.Items.Add(item);

        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        AssertDebugLog(new List<Vb6Value> { new("exit-clicked") });
    }

    [Test]
    public async Task Click_WithoutHandler_DoesNothing()
    {
        var interpreter = await RunAndKeepInterpreter(@"
            Private Sub mnuOther_Click()
                Debug.Print ""other""
            End Sub
        ");
        var root = new TestExecutionRoot(interpreter);
        var menu = new Menu();
        root.Children.Add(menu);
        var item = (MenuItem)MenuComponentClass.Instance.Instantiate(
            MenuInstance("mnuNoHandler").SetProperty(VBProperties.CaptionProperty, "Nope"));
        menu.Items.Add(item);

        // No mnuNoHandler_Click sub exists; the click must be ignored,
        // not crash (VBWindowContext uses ignoreMissing).
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        AssertDebugLog(new List<Vb6Value>());
    }

    [Test]
    public void VBLoader_SpawnsMenuBar_WithSubmenus()
    {
        var form = DeserializeMenuForm();
        var spawned = VBLoader.SpawnComponents(form, context, rootEnv);

        var dockPanel = (DockPanel)spawned;
        // A menu bar plus the canvas.
        Assert.That(dockPanel.Children.Count, Is.EqualTo(2));
        var menu = (Menu)dockPanel.Children[0];
        Assert.That(menu.Items.Count, Is.EqualTo(2));
        var file = (MenuItem)menu.Items[0]!;
        Assert.That(file.Header, Is.EqualTo("&File"));
        Assert.That(file.Items.Count, Is.EqualTo(4));
        Assert.That(((MenuItem)file.Items[3]!).Header, Is.EqualTo("E&xit"));
        var help = (MenuItem)menu.Items[1]!;
        Assert.That(help.Header, Is.EqualTo("&Help"));
        Assert.That(help.Items.Count, Is.EqualTo(1));

        // Menu items are variables, like other controls.
        Assert.That(context.TryGetVariable(rootEnv, "mnuFile", out var fileVar), Is.True);
        Assert.That(fileVar.Value, Is.SameAs(file));
        Assert.That(context.TryGetVariable(rootEnv, "mnuExit", out _), Is.True);
    }

    [Test]
    public void VBLoader_FormWithoutMenus_HasNoMenuBar()
    {
        var project = new ProjectDefinition(VBProjectType.EXE, "Test");
        var form = new FormDeserializer().Deserialize(project, @"
VERSION 5.00
Begin VB.Form Form1
   Caption         =   ""Form1""
   ClientHeight    =   3000
   ClientWidth     =   4000
End
", new TestErrorSink());
        Assert.That(form, Is.Not.Null);
        var spawned = VBLoader.SpawnComponents(form!, context, rootEnv);

        var dockPanel = (DockPanel)spawned;
        Assert.That(dockPanel.Children.Count, Is.EqualTo(1));
        Assert.That(dockPanel.Children[0], Is.InstanceOf<Canvas>());
    }
}
