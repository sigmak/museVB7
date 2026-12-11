using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AvaloniaVisualBasic.Runtime.BuiltinControls;
using AvaloniaVisualBasic.Runtime.BuiltinTypes;
using AvaloniaVisualBasic.Runtime.Components;
using AvaloniaVisualBasic.Runtime.Interpreter;
using AvaloniaVisualBasic.Runtime.Utils;

namespace AvaloniaVisualBasic.Runtime.AvaloniaInterop;

public static class AvaloniaInteroperability
{
    private static List<IAvaloniaBinding> bindings = new();

    private static Dictionary<PropertyClass, List<IAvaloniaBinding>> bindingsByProperty = new();

    private interface IAvaloniaBinding
    {
        public PropertyClass UntypedProperty { get; }

        public object? GetUntyped(Control control);

        public void SetUntyped(Control control, object? val);

        public bool IsValidControl(Control control);
    }

    private class AvaloniaBinding<TControl, TProperty> : IAvaloniaBinding
    {
        public PropertyClass<TProperty> Property { get; }
        public Func<TControl, TProperty> Getter { get; }
        public Action<TControl, TProperty> Setter { get; }

        public AvaloniaBinding(PropertyClass<TProperty> property,
            Func<TControl, TProperty> getter,
            Action<TControl, TProperty> setter)
        {
            Property = property;
            Getter = getter;
            Setter = setter;
        }

        public TProperty Get(TControl control) => Getter(control);

        public void Set(TControl control, TProperty val) => Setter(control, val);

        public PropertyClass UntypedProperty => Property;

        public object? GetUntyped(Control control)
        {
            if (control is TControl t)
                return Get(t);
            throw new Exception("Invalid type for getting " + Property.Name + ", got " + control.GetType() +
                                " expected " + typeof(TControl));
        }

        public void SetUntyped(Control control, object? val)
        {
            if (control is not TControl t)
                throw new Exception("Invalid type for setting " + Property.Name + ", got " + control.GetType() +
                                    " expected " + typeof(TControl));
            if (val is int && typeof(TProperty).IsEnum)
                val = Enum.ToObject(typeof(TProperty), val);
            // VB7 M3 phase 1: VB6 lets you write a Boolean to a
            // CheckBox/OptionButton Value (`Check1.Value = True`).
            // VBCheckValue is an enum, so map True/False to Checked/Unchecked.
            if (val is bool boolVal && typeof(TProperty) == typeof(VBCheckValue))
                val = boolVal ? VBCheckValue.Checked : VBCheckValue.Unchecked;
            // VB7 M3 phase 2: VB6 colors are Long values (`BackColor =
            // vbRed`, `RGB(255, 0, 0)`), while color properties are
            // VBColor-typed. Coerce integer colors here so assignments
            // work for BackColor / ForeColor / FillColor alike.
            if (typeof(TProperty) == typeof(VBColor) && val is not VBColor)
            {
                if (val is int intVal)
                    val = VBColor.FromOle(intVal);
                else if (val is long longVal)
                    val = VBColor.FromOle((int)longVal);
                else if (val is double doubleVal)
                    val = VBColor.FromOle((int)doubleVal);
            }
            // VB7 M3 phase 2: VB6 numbers are Integer/Long, but several
            // properties are Double (`CurrentX`, `Left`, `Width`, ...).
            // Coerce numerically instead of rejecting
            // `Picture1.CurrentX = 42` (and the reverse for int
            // properties such as `ListIndex`).
            if (typeof(TProperty) == typeof(double) && val is not double)
            {
                if (val is int intVal)
                    val = (double)intVal;
                else if (val is long longVal)
                    val = (double)longVal;
                else if (val is float floatVal)
                    val = (double)floatVal;
            }
            if (typeof(TProperty) == typeof(int) && val is not int)
            {
                if (val is double doubleVal)
                    val = (int)Math.Round(doubleVal);
                else if (val is long longVal)
                    val = (int)longVal;
                else if (val is float floatVal)
                    val = (int)Math.Round(floatVal);
            }
            if (val is not TProperty v)
                throw new Exception("Invalid value type for setting " + Property.Name + ", got " + val?.GetType() +
                                    " expected " + typeof(TProperty));
            Set(t, v);
        }

        public bool IsValidControl(Control control)
        {
            return control is TControl;
        }
    }

    static AvaloniaInteroperability()
    {
        Register<Control, double>(VBProperties.LeftProperty, w => Canvas.GetLeft(w).OrZero(), Canvas.SetLeft);
        Register<Control, double>(VBProperties.TopProperty, w => Canvas.GetTop(w).OrZero(), Canvas.SetTop);
        Register<Control, double>(VBProperties.WidthProperty, Layoutable.WidthProperty);
        Register<Control, StandardCursorType, Cursor?>(VBProperties.MousePointerProperty, InputElement.CursorProperty, x => new Cursor(x), x => (StandardCursorType)(Enum.ToObject(typeof(StandardCursorType), x?.ToString() ?? "Arrow")));
        Register<Control, bool, FlowDirection>(VBProperties.RightToLeftProperty, Visual.FlowDirectionProperty, x => x ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, x => x == FlowDirection.RightToLeft);
        Register<Control, double>(VBProperties.HeightProperty, Layoutable.HeightProperty);
        Register<Control, bool>(VBProperties.VisibleProperty, Visual.IsVisibleProperty);
        Register<Control, bool>(VBProperties.EnabledProperty, InputElement.IsEnabledProperty);
        Register<Control, object?>(VBProperties.TagProperty, Control.TagProperty);
        Register<TemplatedControl, VBColor, VBColor?>(VBProperties.BackColorProperty, AttachedProperties.BackColorProperty, x => x, x=> x ?? default);
        Register<TemplatedControl, VBColor, VBColor?>(VBProperties.ForeColorProperty, AttachedProperties.ForeColorProperty, x => x, x=> x ?? default);
        Register<TemplatedControl, VBFont, VBFont?>(VBProperties.FontProperty, AttachedProperties.FontProperty, x => x, x=> x ?? default);
        Register<Window, string>(VBProperties.CaptionProperty, (window) => window.Title ?? "", (window, value) => window.Title = value);

        Register<VBCheckBox, VBAppearance>(VBProperties.AppearanceProperty, VBCheckBox.AppearanceProperty);
        Register<VBCheckBox, VBCheckValue>(VBProperties.CheckValueProperty, VBCheckBox.ValueProperty);
        // VB7 M3 phase 1: OptionButton shares the VBCheckValue Value
        // property; without this, `Option1.Value` failed at run time
        // (no binding matched the control).
        Register<VBOptionButton, VBCheckValue>(VBProperties.CheckValueProperty, VBOptionButton.ValueProperty);

        Register<VBLabel, string, string?>(VBProperties.CaptionProperty, VBLabel.TextProperty, x => x, x => x ?? "");
        Register<VBCheckBox, string, object?>(VBProperties.CaptionProperty, ContentControl.ContentProperty, x => x, x => x as string ?? "");
        Register<VBOptionButton, string, object?>(VBProperties.CaptionProperty, ContentControl.ContentProperty, x => x, x => x as string ?? "");
        Register<VBCommandButton, string, object?>(VBProperties.CaptionProperty, ContentControl.ContentProperty, x => x, x => x as string ?? "");

        Register<VBTextBox, string, string?>(VBProperties.TextProperty, TextBox.TextProperty, x => x, x => x ?? "");
        // VB7 M3 phase 1: ComboBox text (the editable part in VB6).
        Register<VBComboBox, string, string?>(VBProperties.TextProperty, ComboBox.TextProperty, x => x, x => x ?? "");

        // VB7 M3 phase 1: TextBox behaviour properties.
        Register<VBTextBox, bool>(VBProperties.MultiLineProperty, w => w.AcceptsReturn, (w, v) => w.AcceptsReturn = v);
        Register<VBTextBox, int>(VBProperties.MaxLengthProperty, w => w.MaxLength, (w, v) => w.MaxLength = v);
        Register<VBTextBox, string, char>(VBProperties.PasswordCharProperty, TextBox.PasswordCharProperty,
            s => string.IsNullOrEmpty(s) ? '\0' : s[0],
            c => c == '\0' ? "" : c.ToString());
        Register<VBTextBox, int>(VBProperties.SelStartProperty, w => w.SelectionStart, (w, v) => w.SelectionStart = v);
        Register<VBTextBox, int>(VBProperties.SelLengthProperty,
            w => Math.Max(0, w.SelectionEnd - w.SelectionStart),
            (w, v) => w.SelectionEnd = w.SelectionStart + Math.Max(0, v));
        Register<VBTextBox, string>(VBProperties.SelTextProperty, w => w.SelectedText, (w, v) => w.SelectedText = v);
        Register<VBTextBox, bool>(VBProperties.LockedProperty, w => w.IsReadOnly, (w, v) => w.IsReadOnly = v);

        // VB7 M3 phase 1: CommandButton Default / Cancel.
        Register<VBCommandButton, bool>(VBProperties.DefaultProperty, w => w.IsDefault, (w, v) => w.IsDefault = v);
        Register<VBCommandButton, bool>(VBProperties.CancelProperty, w => w.IsCancel, (w, v) => w.IsCancel = v);

        // VB7 M3 phase 1: Frame caption (HeaderedContentControl.Header).
        Register<VBFrame, string, object?>(VBProperties.CaptionProperty, HeaderedContentControl.HeaderProperty, x => x, x => x as string ?? "");

        // VB7 M3 phase 1: scroll bar range / step properties. The Avalonia
        // RangeBase values are double; VB6 uses Integer.
        Register<VBScrollBar, int, double>(VBProperties.MinProperty, RangeBase.MinimumProperty, x => x, x => (int)x);
        Register<VBScrollBar, int, double>(VBProperties.MaxProperty, RangeBase.MaximumProperty, x => x, x => (int)x);
        Register<VBScrollBar, int, double>(VBProperties.SmallChangeProperty, RangeBase.SmallChangeProperty, x => x, x => (int)x);
        Register<VBScrollBar, int, double>(VBProperties.LargeChangeProperty, RangeBase.LargeChangeProperty, x => x, x => (int)x);

        // VB7 M3 phase 1: ListCount is read-only in VB6; assigning it
        // throws (a VB6 compile error in real VB6).
        Register<ComboBox, int>(VBProperties.ListCountProperty, w => w.Items.Count,
            (_, _) => throw new NotSupportedException("ListCount is read-only"));
        Register<ListBox, int>(VBProperties.ListCountProperty, w => w.Items.Count,
            (_, _) => throw new NotSupportedException("ListCount is read-only"));

        Register<VBScrollBar, int, double>(VBProperties.ValueProperty, RangeBase.ValueProperty, x => x, x => (int)x);

        // VB7 M3 phase 2: MenuItem bindings. Enabled / Visible are covered
        // by the Control-level bindings above; WindowList has no binding
        // (MDI is not implemented, so it stays design-time only).
        Register<MenuItem, string, object?>(VBProperties.CaptionProperty, HeaderedItemsControl.HeaderProperty, x => x, x => x as string ?? "");
        Register<MenuItem, bool>(VBProperties.CheckedProperty, w => w.IsChecked,
            (w, v) =>
            {
                w.IsChecked = v;
                w.ToggleType = v ? MenuItemToggleType.CheckBox : MenuItemToggleType.None;
            });

        // VB7 M3 phase 2: PictureBox picture / graphics properties.
        // Coordinates are pixels, matching Width/Height (not VB6 twips).
        Register<VBPictureBox, string>(VBProperties.PictureProperty,
            w => w.PicturePath ?? "",
            (w, v) => w.SetPicture(string.IsNullOrEmpty(v) ? null : v));
        Register<VBPictureBox, bool>(VBProperties.AutoSizeProperty, w => w.AutoSize, (w, v) => w.AutoSize = v);
        Register<VBPictureBox, VBColor>(VBProperties.FillColorProperty, w => w.FillColor, (w, v) => w.FillColor = v);
        Register<VBPictureBox, FillStyles>(VBProperties.FillStyleProperty, w => w.FillStyle, (w, v) => w.FillStyle = v);
        Register<VBPictureBox, double>(VBProperties.CurrentXProperty, w => w.CurrentX, (w, v) => w.CurrentX = v);
        Register<VBPictureBox, double>(VBProperties.CurrentYProperty, w => w.CurrentY, (w, v) => w.CurrentY = v);
        // ScaleWidth/ScaleHeight are read-only in VB6; assigning them
        // throws, like ListCount above.
        Register<VBPictureBox, double>(VBProperties.ScaleWidthProperty, w => w.ScaleWidth,
            (_, _) => throw new NotSupportedException("ScaleWidth is read-only"));
        Register<VBPictureBox, double>(VBProperties.ScaleHeightProperty, w => w.ScaleHeight,
            (_, _) => throw new NotSupportedException("ScaleHeight is read-only"));

        Register<VBTimer, int>(VBProperties.IntervalProperty, VBTimer.IntervalProperty);

        Register<ComboBox, int>(VBProperties.ListIndexProperty, SelectingItemsControl.SelectedIndexProperty);
        Register<ListBox, int>(VBProperties.ListIndexProperty, SelectingItemsControl.SelectedIndexProperty);

        // VB7 M3 phase 3: DataGrid current cell / data source. Row/Col
        // are the VBDataGrid CLR properties (with VB6 error-381 bounds
        // checks); Text is the current cell value. DataSource accepts a
        // VB6 array and reads back as Null — the array is copied into
        // the grid's rows, not kept as a live reference.
        Register<VBDataGrid, int>(VBProperties.RowProperty, w => w.Row, (w, v) => w.Row = v);
        Register<VBDataGrid, int>(VBProperties.ColProperty, w => w.Col, (w, v) => w.Col = v);
        Register<VBDataGrid, string>(VBProperties.TextProperty, w => w.Text, (w, v) => w.Text = v);
        Register<VBDataGrid, VBArray>(VBProperties.DataSourceProperty, w => null!, (w, v) => w.SetDataSource(v));
    }

    private static VBColor ToVbColor(IBrush? brush)
    {
        if (brush is not SolidColorBrush solidColorBrush)
            return VBColor.Black;

        return VBColor.FromColor(solidColorBrush.Color);
    }

    private static void Register<TControl, TProperty>(PropertyClass<TProperty> property,
        Func<TControl, TProperty> getter,
        Action<TControl, TProperty> setter)
    {
        var binding = new AvaloniaBinding<TControl, TProperty>(property, getter, setter);
        bindings.Add(binding);
        if (!bindingsByProperty.TryGetValue(property, out var prop))
            prop = bindingsByProperty[property] = new();
        prop.Add(binding);
    }

    private static void Register<TControl, TProperty>(PropertyClass<TProperty> vbProperty, AvaloniaProperty<TProperty> avaloniaProperty) where TControl : Control
    {
        Register<TControl, TProperty>(vbProperty, w =>
        {
            if (w.GetValue(avaloniaProperty) is TProperty prop)
                return prop;
            return default!;
        }, (w, v) => w.SetValue(avaloniaProperty, v));
    }

    private static void Register<TControl, TProperty, TAvaProperty>(PropertyClass<TProperty> vbProperty,
        AvaloniaProperty<TAvaProperty> avaloniaProperty,
        Func<TProperty, TAvaProperty> propertyToAva,
        Func<TAvaProperty, TProperty> avaToProperty) where TControl : Control
    {
        Register<TControl, TProperty>(vbProperty, w =>
        {
            if (w.GetValue(avaloniaProperty) is TAvaProperty prop)
                return avaToProperty(prop);
            return default!;
        }, (w, v) => w.SetValue(avaloniaProperty, propertyToAva(v)));
    }

    public static bool TrySet(Control control, PropertyClass property, Vb6Value value)
    {
        if (bindingsByProperty.TryGetValue(property, out var props))
        {
            foreach (var prop in props)
            {
                if (!prop.IsValidControl(control))
                    continue;

                prop.SetUntyped(control, value.Value);
                return true;
            }
        }

        return false;
    }

    public static bool TryGet(Control c, PropertyClass property, out Vb6Value value)
    {
        if (bindingsByProperty.TryGetValue(property, out var props))
        {
            foreach (var prop in props)
            {
                if (!prop.IsValidControl(c))
                    continue;

                var untyped = prop.GetUntyped(c);
                // VB7 M3 phase 1: VB6 defines OptionButton.Value as Boolean
                // (CheckBox.Value is Integer 0/1/2). The interpreter's `If`
                // requires a Boolean-typed value, so the ubiquitous
                // `If Option1.Value Then` only works when this reads back
                // as Boolean.
                if (c is VBOptionButton && ReferenceEquals(property, VBProperties.CheckValueProperty)
                    && untyped is VBCheckValue checkValue)
                {
                    value = new Vb6Value(checkValue == VBCheckValue.Checked);
                    return true;
                }
                value = FromObject(untyped);
                return true;
            }
        }

        value = default!;
        return false;
    }

    private static Vb6Value FromObject(object? untyped)
    {
        if (untyped is null)
            return Vb6Value.Null;
        if (untyped is int i)
            return new Vb6Value(i);
        if (untyped is string s)
            return new Vb6Value(s);
        if (untyped is float f)
            return new Vb6Value(f);
        if (untyped is double d)
            return new Vb6Value(d);
        if (untyped is bool b)
            return new Vb6Value(b);
        // VB7 M3 phase 1: PasswordChar reads back as a one-character
        // string ("" when masking is off, i.e. '\0').
        if (untyped is char c)
            return new Vb6Value(c == '\0' ? "" : c.ToString());
        if (untyped is VBColor col)
            return new Vb6Value(col);
        if (untyped.GetType().IsEnum)
            return new Vb6Value((int)untyped);
        throw new NotImplementedException("Type " + untyped.GetType() + " is not supported yet");
    }
}