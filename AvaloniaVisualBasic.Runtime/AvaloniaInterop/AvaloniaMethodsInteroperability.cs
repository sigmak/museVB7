using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using AvaloniaVisualBasic.Runtime.BuiltinControls;
using AvaloniaVisualBasic.Runtime.Interpreter;

namespace AvaloniaVisualBasic.Runtime.AvaloniaInterop;

// VB7 M3 phase 1: VB6 methods on list controls (ComboBox / ListBox).
// VB7 M3 phase 3: VB6-style methods on the DataGrid (AddItem /
// RemoveItem / Clear / Refresh). Avalonia's DataGrid has none of these;
// they operate on the grid's row list. (Real VB6's DataGrid has no
// AddItem either — its rows come from the recordset — but unbound grids
// filled from code need a way to add rows.)
//
// The list a .frm file loads is set as ItemsSource, and Avalonia throws
// InvalidOperationException if you mutate Items while ItemsSource is in
// use — so every method below operates on the ItemsSource list when one
// is set, and on Items otherwise. Items are stored as strings, as in
// VB6 (AddItem converts its argument with the VB6 string conversion).
public static class AvaloniaMethodsInteroperability
{
    public static Vb6Value Call(this Control c, string method, IReadOnlyList<Vb6Value> args)
    {
        // VB7 M3 phase 2: `Cls` clears a PictureBox's drawn graphics.
        // (Line/Circle/PSet need coordinate pairs from the syntax tree
        // and are intercepted in StatementExecutor via VBGraphics.)
        if (c is VBPictureBox pictureBox
            && method.Equals("cls", StringComparison.OrdinalIgnoreCase))
        {
            pictureBox.ClearGraphics();
            return Vb6Value.Nothing;
        }

        // VB7 M3 phase 3: DataGrid row methods. Every AddItem argument
        // is one cell value (there is no index form — unlike ListBox,
        // the last argument cannot be told apart from a cell value).
        if (c is VBDataGrid grid)
        {
            if (method.Equals("additem", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Count == 0)
                    throw new ArgumentException("AddItem requires at least one cell value");
                grid.AddRow(args.Select(a => a.Value?.ToString() ?? ""));
                return Vb6Value.Nothing;
            }
            else if (method.Equals("removeitem", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Count == 0)
                    throw new ArgumentException("RemoveItem requires a row index argument");
                grid.RemoveRowAt(ToIndex(args[0]));
                return Vb6Value.Nothing;
            }
            else if (method.Equals("clear", StringComparison.OrdinalIgnoreCase))
            {
                grid.ClearRows();
                return Vb6Value.Nothing;
            }
            else if (method.Equals("refresh", StringComparison.OrdinalIgnoreCase))
            {
                grid.Refresh();
                return Vb6Value.Nothing;
            }
        }

        if (c is ItemsControl itemsControl)
        {
            if (method.Equals("additem", StringComparison.OrdinalIgnoreCase))
            {
                AddItem(itemsControl, args);
                return Vb6Value.Nothing;
            }
            else if (method.Equals("removeitem", StringComparison.OrdinalIgnoreCase))
            {
                RemoveItem(itemsControl, args);
                return Vb6Value.Nothing;
            }
            else if (method.Equals("clear", StringComparison.OrdinalIgnoreCase))
            {
                GetItemsList(itemsControl).Clear();
                return Vb6Value.Nothing;
            }
        }

        throw new Exception($"Unknown method {method} on {c}");
    }

    // The mutable list behind an ItemsControl: its ItemsSource when one is
    // set (the .frm-loaded case), Items otherwise.
    public static IList GetItemsList(ItemsControl control)
    {
        if (control.ItemsSource is IList sourceList)
            return sourceList;
        return control.Items;
    }

    public static int GetItemsCount(ItemsControl control) => GetItemsList(control).Count;

    private static void AddItem(ItemsControl control, IReadOnlyList<Vb6Value> args)
    {
        if (args.Count == 0)
            throw new ArgumentException("AddItem requires an item argument");
        var item = args[0].Value?.ToString() ?? "";
        var items = GetItemsList(control);
        if (args.Count > 1)
        {
            var index = ToIndex(args[1]);
            if (index < 0 || index > items.Count)
                throw new ArgumentOutOfRangeException(nameof(args),
                    "Invalid property array index (VB6 run-time error 381)");
            items.Insert(index, item);
        }
        else
        {
            items.Add(item);
        }
    }

    private static void RemoveItem(ItemsControl control, IReadOnlyList<Vb6Value> args)
    {
        if (args.Count == 0)
            throw new ArgumentException("RemoveItem requires an index argument");
        var items = GetItemsList(control);
        var index = ToIndex(args[0]);
        if (index < 0 || index >= items.Count)
            throw new ArgumentOutOfRangeException(nameof(args),
                "Invalid property array index (VB6 run-time error 381)");
        items.RemoveAt(index);
    }

    // VB6 `List(i)` read: `x = List1.List(0)`.
    public static string GetListItem(ItemsControl control, int index)
    {
        var items = GetItemsList(control);
        if (index < 0 || index >= items.Count)
            throw new ArgumentOutOfRangeException(nameof(index),
                "Invalid property array index (VB6 run-time error 381)");
        return items[index]?.ToString() ?? "";
    }

    // VB6 `List(i)` write: `List1.List(0) = "x"`.
    public static void SetListItem(ItemsControl control, int index, string value)
    {
        var items = GetItemsList(control);
        if (index < 0 || index >= items.Count)
            throw new ArgumentOutOfRangeException(nameof(index),
                "Invalid property array index (VB6 run-time error 381)");
        items[index] = value;
    }

    private static int ToIndex(Vb6Value value)
    {
        return value.Value switch
        {
            int i => i,
            double d => (int)d,
            float f => (int)f,
            long l => (int)l,
            string s when int.TryParse(s, out var parsed) => parsed,
            _ => throw new ArgumentException("List index must be an Integer"),
        };
    }
}
