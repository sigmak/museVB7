using Avalonia.Controls;
using Avalonia.Data;
using AvaloniaVisualBasic.Runtime.BuiltinControls;
using AvaloniaVisualBasic.Runtime.BuiltinTypes;
using AvaloniaVisualBasic.Runtime.Components;
using AvaloniaVisualBasic.Runtime.Interpreter;
using AvaloniaVisualBasic.Runtime.ProjectElements;
using AvaloniaVisualBasic.Runtime.Serialization;

namespace AvaloniaVisualBasic.Runtime.Tests;

// VB7 M3 phase 3: DataGrid runtime control (VB6 MSDataGridLib.DataGrid
// surface on Avalonia's DataGrid).
//
// Controls are allocated into the interpreter exactly like VBLoader does
// at run time, so the VB code below exercises the real member read/write
// and method-call paths. Avalonia controls instantiate headlessly here;
// visual rendering (column layout, cell editing in the UI, the current-
// cell highlight) is NOT covered — see BUILD-LOG. Column bindings are
// checked structurally instead (header text + binding path).
public class DataGridTests : BaseVBTestFixture
{
    private VBDataGrid Alloc(string name = "DataGrid1")
    {
        var grid = new VBDataGrid();
        context.AllocVariable(rootEnv, name, new Vb6Value(grid));
        return grid;
    }

    private sealed class TestErrorSink : IDeserializeErrorSink
    {
        public List<string> Errors { get; } = new();
        public void LogError(string error) => Errors.Add(error);
    }

    [Test]
    public async Task AddItem_AppendsRows_And_TextReadsCurrentCell()
    {
        var grid = Alloc();
        await Run(@"
            Debug.Print DataGrid1.Row
            Debug.Print DataGrid1.Text
            DataGrid1.AddItem ""a"", ""b"", ""c""
            DataGrid1.AddItem ""d"", ""e"", ""f""
            Debug.Print DataGrid1.Row
            Debug.Print DataGrid1.Col
            Debug.Print DataGrid1.Text
            DataGrid1.Col = 2
            Debug.Print DataGrid1.Text
            DataGrid1.Row = 1
            Debug.Print DataGrid1.Text
        ");

        Assert.That(grid.RowCount, Is.EqualTo(2));
        Assert.That(grid.ColumnCount, Is.EqualTo(3));
        Assert.That(((Avalonia.Controls.DataGridTextColumn)grid.Columns[0]).Header, Is.EqualTo("Column1"));
        Assert.That(((Avalonia.Controls.DataGridTextColumn)grid.Columns[2]).Header, Is.EqualTo("Column3"));
        Assert.That(((Binding)((Avalonia.Controls.DataGridTextColumn)grid.Columns[1]).Binding!).Path, Is.EqualTo("Cells[1]"));
        AssertDebugLog(new List<Vb6Value> { new(-1), new(""), new(0), new(0), new("a"), new("c"), new("f") });
    }

    [Test]
    public async Task Text_Write_UpdatesCurrentCell()
    {
        var grid = Alloc();
        await Run(@"
            DataGrid1.AddItem ""a"", ""b""
            DataGrid1.Col = 1
            DataGrid1.Text = ""B""
            Debug.Print DataGrid1.Text
            DataGrid1.Row = 0
            DataGrid1.Col = 0
            Debug.Print DataGrid1.Text
        ");

        Assert.That(grid.Rows[0].Cells[1], Is.EqualTo("B"));
        AssertDebugLog(new List<Vb6Value> { new("B"), new("a") });
    }

    [Test]
    public async Task RemoveItem_And_Clear()
    {
        var grid = Alloc();
        await Run(@"
            DataGrid1.AddItem ""a"", ""1""
            DataGrid1.AddItem ""b"", ""2""
            DataGrid1.AddItem ""c"", ""3""
            DataGrid1.RemoveItem 0
            Debug.Print DataGrid1.Text
            DataGrid1.Clear
            Debug.Print DataGrid1.Row
            Debug.Print DataGrid1.Text
        ");

        Assert.That(grid.RowCount, Is.EqualTo(0));
        Assert.That(grid.ColumnCount, Is.EqualTo(0));
        AssertDebugLog(new List<Vb6Value> { new("b"), new(-1), new("") });
    }

    [Test]
    public async Task BadRow_Col_RemoveItem_And_TextWrite_AreError381()
    {
        Alloc();
        await Run(@"
            On Error Resume Next
            DataGrid1.AddItem ""a""
            DataGrid1.RemoveItem 5
            Debug.Print Err.Number
            DataGrid1.Row = 5
            Debug.Print Err.Number
            DataGrid1.Col = 9
            Debug.Print Err.Number
            DataGrid1.Clear
            DataGrid1.Text = ""x""
            Debug.Print Err.Number
        ");

        AssertDebugLog(new List<Vb6Value> { new(381), new(381), new(381), new(381) });
    }

    [Test]
    public async Task DataSource_OneDimensionalArray_BindsSingleColumn()
    {
        var grid = Alloc();
        await Run(@"
            Dim names(2) As String
            names(0) = ""ann""
            names(1) = ""bob""
            names(2) = ""cy""
            DataGrid1.DataSource = names
            Debug.Print DataGrid1.Row
            Debug.Print DataGrid1.Col
            Debug.Print DataGrid1.Text
            DataGrid1.Row = 2
            Debug.Print DataGrid1.Text
        ");

        Assert.That(grid.RowCount, Is.EqualTo(3));
        Assert.That(grid.ColumnCount, Is.EqualTo(1));
        AssertDebugLog(new List<Vb6Value> { new(0), new(0), new("ann"), new("cy") });
    }

    [Test]
    public async Task DataSource_TwoDimensionalArray_BindsRowsAndColumns()
    {
        var grid = Alloc();
        await Run(@"
            Dim data(1, 2) As String
            data(0, 0) = ""a""
            data(0, 1) = ""b""
            data(0, 2) = ""c""
            data(1, 0) = ""d""
            data(1, 1) = ""e""
            data(1, 2) = ""f""
            DataGrid1.DataSource = data
            Debug.Print DataGrid1.Text
            DataGrid1.Row = 1
            DataGrid1.Col = 1
            Debug.Print DataGrid1.Text
            DataGrid1.Col = 2
            Debug.Print DataGrid1.Text
        ");

        Assert.That(grid.RowCount, Is.EqualTo(2));
        Assert.That(grid.ColumnCount, Is.EqualTo(3));
        AssertDebugLog(new List<Vb6Value> { new("a"), new("e"), new("f") });
    }

    [Test]
    public async Task DataSource_OneBasedArray_HonoursBounds()
    {
        var grid = Alloc();
        await Run(@"
            Dim data(1 To 2, 1 To 2) As String
            data(1, 1) = ""x""
            data(2, 2) = ""y""
            DataGrid1.DataSource = data
            DataGrid1.Row = 1
            DataGrid1.Col = 1
            Debug.Print DataGrid1.Text
        ");

        Assert.That(grid.RowCount, Is.EqualTo(2));
        Assert.That(grid.ColumnCount, Is.EqualTo(2));
        AssertDebugLog(new List<Vb6Value> { new("y") });
    }

    [Test]
    public void DataSource_CSharpEnumerable_BindsRows()
    {
        var grid = Alloc();
        grid.SetDataSource(new List<List<string>>
        {
            new() { "a", "b" },
            new() { "c", "d", "e" }
        });

        Assert.That(grid.RowCount, Is.EqualTo(2));
        Assert.That(grid.ColumnCount, Is.EqualTo(3));
        Assert.That(grid.Row, Is.EqualTo(0));
        Assert.That(grid.Text, Is.EqualTo("a"));
        grid.Col = 2;
        Assert.That(grid.Text, Is.EqualTo(""));
        grid.Row = 1;
        Assert.That(grid.Text, Is.EqualTo("e"));
    }

    [Test]
    public async Task Refresh_RebuildsColumnsAfterDirectRowChange()
    {
        var grid = Alloc();
        await Run(@"
            DataGrid1.AddItem ""a""
            DataGrid1.Refresh
        ");

        Assert.That(grid.ColumnCount, Is.EqualTo(1));
        grid.Rows.Add(new VBDataGridRow(["x", "y", "z"]));
        Assert.That(grid.ColumnCount, Is.EqualTo(1));
        await Run(@"
            DataGrid1.Refresh
            DataGrid1.Row = 1
            DataGrid1.Col = 2
            Debug.Print DataGrid1.Text
        ");

        Assert.That(grid.ColumnCount, Is.EqualTo(3));
        AssertDebugLog(new List<Vb6Value> { new("z") });
    }

    [Test]
    public void ComponentPropertyLists_DeclareDataGridProperties()
    {
        Assert.That(DataGridComponentClass.Instance.VBTypeName, Is.EqualTo("VB.DataGrid"));
        Assert.That(DataGridComponentClass.Instance.Name, Is.EqualTo("DataGrid"));
        Assert.That(DataGridComponentClass.Instance.PropertiesByName.ContainsKey("Text"), Is.True);
        Assert.That(DataGridComponentClass.Instance.PropertiesByName.ContainsKey("Row"), Is.True);
        Assert.That(DataGridComponentClass.Instance.PropertiesByName.ContainsKey("Col"), Is.True);
    }

    [Test]
    public void Deserialize_VBDataGrid_LoadsFromFrm()
    {
        var project = new ProjectDefinition(VBProjectType.EXE, "Test");
        var sink = new TestErrorSink();
        var form = new FormDeserializer().Deserialize(project, @"
VERSION 5.00
Begin VB.Form Form1
   Caption         =   ""Form1""
   ClientHeight    =   3000
   ClientWidth     =   4000
   Begin VB.DataGrid DataGrid1
      Height          =   1000
      Left            =   0
      Top             =   0
      Width           =   1000
   End
End
", sink);

        Assert.That(form, Is.Not.Null);
        Assert.That(form!.Components.Single(c => c.BaseClass == DataGridComponentClass.Instance), Is.Not.Null);
        Assert.That(sink.Errors, Is.Empty);
    }

    [Test]
    public void Deserialize_MSDataGridLib_Alias_LoadsFromFrm()
    {
        var project = new ProjectDefinition(VBProjectType.EXE, "Test");
        var sink = new TestErrorSink();
        var form = new FormDeserializer().Deserialize(project, @"
VERSION 5.00
Begin VB.Form Form1
   Caption         =   ""Form1""
   ClientHeight    =   3000
   ClientWidth     =   4000
   Begin MSDataGridLib.DataGrid DataGrid1
      Height          =   1000
      Left            =   0
      Top             =   0
      Width           =   1000
   End
End
", sink);

        Assert.That(form, Is.Not.Null);
        Assert.That(form!.Components.Single(c => c.BaseClass == DataGridComponentClass.Instance), Is.Not.Null);
        Assert.That(sink.Errors, Is.Empty);
    }

    [Test]
    public void Instantiate_Applies_BackColor()
    {
        var instance = new ComponentInstance(DataGridComponentClass.Instance, "DataGrid1")
            .SetProperty(VBProperties.BackColorProperty, VBColor.FromColor(255, 0, 0));
        var grid = (VBDataGrid)DataGridComponentClass.Instance.Instantiate(instance);

        Assert.That(AttachedProperties.GetBackColor(grid), Is.EqualTo(VBColor.FromColor(255, 0, 0)));
        Assert.That(grid.AutoGenerateColumns, Is.False);
        Assert.That(grid.ItemsSource, Is.SameAs(grid.Rows));
    }
}
