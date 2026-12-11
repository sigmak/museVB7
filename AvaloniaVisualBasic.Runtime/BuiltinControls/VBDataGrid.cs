using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Data;
using AvaloniaVisualBasic.Runtime.Interpreter;

namespace AvaloniaVisualBasic.Runtime.BuiltinControls;

// VB7 M3 phase 3: VB6-style DataGrid (MSDataGridLib.DataGrid) backed by
// Avalonia's DataGrid.
//
// VB6's DataGrid is a bound control: rows come from a data source
// (an ADO Recordset in real VB6). There is no ADO layer in VB7 yet, so
// the data source here is a VB6 array (`DataGrid1.DataSource = arr` — a
// 1-D array binds as one column, a 2-D array as rows x columns) or, from
// C#, any IEnumerable of rows. Columns are auto-generated text columns
// (DataGridTextColumn, header "Column1", "Column2", ...) sized by the
// widest row; there is no design-time column editor.
//
// The grid is editable: editing a cell writes back into the row through
// the column binding, and `Text` reads/writes the current cell
// (`Row`/`Col`, both 0-based; Row is -1 when no row is selected).
// `AddItem`/`RemoveItem`/`Clear`/`Refresh` are VB6-style helpers on top
// of the row list — Avalonia's DataGrid has no such methods, and real
// VB6's DataGrid has no AddItem either (its rows come from the
// recordset); they exist here so unbound grids can be filled from code.
// See BUILD-LOG.md (M3 phase 3) for what is deliberately not covered:
// the Columns collection object, ADO binding, RowColChange events.
public class VBDataGridRow : INotifyPropertyChanged
{
    public VBDataGridRow(IEnumerable<string> cells)
    {
        Cells = cells.ToList();
    }

    // The cell values, in column order. The auto-generated columns bind
    // to `Cells[i]`; the indexer raises PropertyChanged so a `Text`
    // write (or an edit) refreshes the displayed cell.
    public List<string> Cells { get; }

    public string this[int index]
    {
        get => Cells[index];
        set
        {
            Cells[index] = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Cells"));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public class VBDataGrid : Avalonia.Controls.DataGrid
{
    protected override Type StyleKeyOverride => typeof(Avalonia.Controls.DataGrid);

    static VBDataGrid()
    {
        AttachedEvents.AttachClick<VBDataGrid>();
    }

    private int currentColumnIndex;

    public VBDataGrid()
    {
        // Never auto-generate columns from VBDataGridRow's properties
        // (that would show one "Cells" column); columns are built by
        // RefreshColumns from the widest row.
        AutoGenerateColumns = false;
        Rows = new AvaloniaList<VBDataGridRow>();
        ItemsSource = Rows;
    }

    // The rows behind the grid. ItemsSource is this list, so AddItem /
    // RemoveItem / Clear update the visible grid.
    public AvaloniaList<VBDataGridRow> Rows { get; }

    public int RowCount => Rows.Count;

    public int ColumnCount => Columns.Count;

    // VB6 `Row`: the current row, 0-based; -1 means no row is selected.
    public int Row
    {
        get => SelectedIndex;
        set
        {
            if (value != -1 && (value < 0 || value >= Rows.Count))
                throw new ArgumentOutOfRangeException(nameof(value),
                    "Invalid property array index (VB6 run-time error 381)");
            SelectedIndex = value;
        }
    }

    // VB6 `Col`: the current column, 0-based. Backed by a field (not by
    // CurrentColumn) because setting CurrentColumn needs a realised
    // template, and CurrentColumn is a plain CLR property, so a mouse
    // click on another column in the real UI does not update it — the
    // value VB code sets is what Text reads/writes (see BUILD-LOG).
    public int Col
    {
        get => currentColumnIndex;
        set
        {
            if (value < 0 || value >= Columns.Count)
                throw new ArgumentOutOfRangeException(nameof(value),
                    "Invalid property array index (VB6 run-time error 381)");
            currentColumnIndex = value;
            if (Application.Current != null)
                CurrentColumn = Columns[value];
        }
    }

    // VB6 `Text`: the value of the current cell ("" when there is no
    // current cell); writing it updates the cell.
    public string Text
    {
        get
        {
            if (SelectedIndex < 0 || SelectedIndex >= Rows.Count)
                return "";
            var cells = Rows[SelectedIndex].Cells;
            return currentColumnIndex < cells.Count ? cells[currentColumnIndex] : "";
        }
        set
        {
            if (SelectedIndex < 0 || SelectedIndex >= Rows.Count
                || currentColumnIndex >= Rows[SelectedIndex].Cells.Count)
                throw new ArgumentOutOfRangeException(nameof(value),
                    "Invalid property array index (VB6 run-time error 381)");
            Rows[SelectedIndex][currentColumnIndex] = value;
        }
    }

    // VB6 `DataSource` (array form): a 1-D array binds as a single
    // column (one row per element), a 2-D array as rows x columns.
    // Array bounds are honoured (Dim a(1 To 3) works). Values are
    // converted with the VB6 string conversion.
    public void SetDataSource(VBArray array)
    {
        var rows = new List<VBDataGridRow>();
        if (array.DimensionCount == 1)
        {
            var (lbound, ubound) = array.Bounds[0];
            for (var i = lbound; i <= ubound; i++)
                rows.Add(new VBDataGridRow([ToCellString(array.GetValue([i]))]));
        }
        else if (array.DimensionCount == 2)
        {
            var (rowLbound, rowUbound) = array.Bounds[0];
            var (colLbound, colUbound) = array.Bounds[1];
            for (var r = rowLbound; r <= rowUbound; r++)
            {
                var cells = new List<string>();
                for (var c = colLbound; c <= colUbound; c++)
                    cells.Add(ToCellString(array.GetValue([r, c])));
                rows.Add(new VBDataGridRow(cells));
            }
        }
        else
        {
            throw new ArgumentException(
                "DataSource must be a 1- or 2-dimensional array (VB6 run-time error 13, type mismatch)");
        }
        ReplaceRows(rows);
    }

    // C# data sources: each item is one row — a VBDataGridRow as-is, an
    // IEnumerable of cell values, or a single value (one-cell row).
    public void SetDataSource(IEnumerable rows)
    {
        var gridRows = new List<VBDataGridRow>();
        foreach (var item in rows)
        {
            if (item is VBDataGridRow row)
                gridRows.Add(row);
            else if (item is IEnumerable cells && item is not string)
                gridRows.Add(new VBDataGridRow(cells.Cast<object>().Select(ToCellString)));
            else
                gridRows.Add(new VBDataGridRow([ToCellString(item)]));
        }
        ReplaceRows(gridRows);
    }

    private void ReplaceRows(List<VBDataGridRow> rows)
    {
        Rows.Clear();
        foreach (var row in rows)
            Rows.Add(row);
        RefreshColumns();
        currentColumnIndex = 0;
        // VB6 selects the first row of a newly bound grid, so Text is
        // readable right after setting DataSource.
        SelectedIndex = Rows.Count > 0 ? 0 : -1;
    }

    // One row of cell values, appended at the end.
    public void AddRow(IEnumerable<string> cells)
    {
        Rows.Add(new VBDataGridRow(cells));
        RefreshColumns();
        if (Rows.Count == 1)
            SelectedIndex = 0;
    }

    public void RemoveRowAt(int index)
    {
        if (index < 0 || index >= Rows.Count)
            throw new ArgumentOutOfRangeException(nameof(index),
                "Invalid property array index (VB6 run-time error 381)");
        Rows.RemoveAt(index);
        if (SelectedIndex >= Rows.Count)
            SelectedIndex = Rows.Count - 1;
    }

    public void ClearRows()
    {
        Rows.Clear();
        RefreshColumns();
        currentColumnIndex = 0;
        SelectedIndex = -1;
    }

    // VB6 `Refresh`: rebuild the auto-generated columns from the rows
    // (e.g. after rows were added/removed directly, or cells widened a
    // row). Column headers are "Column1", "Column2", ...
    public void Refresh() => RefreshColumns();

    public void RefreshColumns()
    {
        var columnCount = Rows.Count == 0 ? 0 : Rows.Max(r => r.Cells.Count);
        // Dropping a column the UI has as CurrentColumn would leave a
        // dangling reference; clear it first (real UI only — headless
        // there is no template to trip over).
        if (Application.Current != null && columnCount < Columns.Count)
            CurrentColumn = null;
        while (Columns.Count < columnCount)
        {
            var index = Columns.Count;
            Columns.Add(new Avalonia.Controls.DataGridTextColumn
            {
                Header = $"Column{index + 1}",
                Binding = new Binding($"Cells[{index}]")
            });
        }
        while (Columns.Count > columnCount)
            Columns.RemoveAt(Columns.Count - 1);
    }

    private static string ToCellString(object? value) => value switch
    {
        null => "",
        Vb6Value vbValue => vbValue.Value?.ToString() ?? "",
        _ => value.ToString() ?? ""
    };
}
