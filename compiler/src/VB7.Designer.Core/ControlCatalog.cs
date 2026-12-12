using VB7.Compiler;

namespace VB7.Designer;

// ---------------------------------------------------------------------
// Control catalog (roadmap phase 3B): the palette, per-type property
// descriptors for the Object Inspector, and per-type event lists.
// Pure data + formatting/parsing of VB6 property values; no UI types,
// so the whole designer core is testable headless on Linux.
//
// Only controls/events the phase-3A WinForms codegen maps are offered:
// the designer never creates something vb7c would reject.
// ---------------------------------------------------------------------

/// <summary>How a property value is edited in the Object Inspector.</summary>
public enum PropertyKind
{
    Text,
    Integer,
    Number,
    Boolean,   // VB6 -1/0 with a 'True/'False comment
    Color,     // OLE color: &H00BBGGRR& or &H800000xx& system color
    Enum,      // integer with named choices
}

/// <summary>One editable property of a control type.</summary>
public sealed record PropertyDescriptor(
    string Name,
    PropertyKind Kind,
    string[]? Choices = null)
{
    /// <summary>Display text for an enum choice, e.g. "2 - Dropdown List".</summary>
    public string ChoiceText(int value) =>
        Choices is not null && value >= 0 && value < Choices.Length
            ? $"{value} - {Choices[value]}"
            : value.ToString();
}

/// <summary>One palette entry (Delphi-style grouped component palette).</summary>
public sealed record PaletteItem(
    string TypeName,          // as written in .frm, e.g. "VB.CommandButton"
    string DisplayName,       // palette label, e.g. "CommandButton"
    string Group,             // "Standard" / "Additional"
    string NameBase,          // VB6 default naming base: Command -> Command1
    int DefaultWidth,         // twips
    int DefaultHeight)        // twips
{
    public string ShortType => TypeName[(TypeName.LastIndexOf('.') + 1)..];
}

/// <summary>One event a control can raise, with its VB6 handler signature.</summary>
public sealed record EventDescriptor(
    string Name,
    string Parameters,        // e.g. "KeyAscii As Integer"; "" when none
    bool IsDefault = false);

public static class ControlCatalog
{
    public const string StandardGroup = "Standard";
    public const string AdditionalGroup = "Additional";

    /// <summary>Palette contents, grouped. Sizes are VB6-ish defaults
    /// in twips (15 twips = 1px at 96 DPI).</summary>
    public static IReadOnlyList<PaletteItem> Palette { get; } = new[]
    {
        new PaletteItem("VB.Label", "Label", StandardGroup, "Label", 1215, 255),
        new PaletteItem("VB.TextBox", "TextBox", StandardGroup, "Text", 1215, 285),
        new PaletteItem("VB.CommandButton", "CommandButton", StandardGroup, "Command", 1215, 375),
        new PaletteItem("VB.CheckBox", "CheckBox", StandardGroup, "Check", 1215, 255),
        new PaletteItem("VB.OptionButton", "OptionButton", StandardGroup, "Option", 1215, 255),
        new PaletteItem("VB.ComboBox", "ComboBox", StandardGroup, "Combo", 1215, 315),
        new PaletteItem("VB.ListBox", "ListBox", StandardGroup, "List", 1215, 645),
        new PaletteItem("VB.Frame", "Frame", StandardGroup, "Frame", 2415, 1215),
        new PaletteItem("VB.PictureBox", "PictureBox", StandardGroup, "Picture", 1215, 1215),
        new PaletteItem("VB.Timer", "Timer", StandardGroup, "Timer", 480, 480),
        new PaletteItem("VB.HScrollBar", "HScrollBar", StandardGroup, "HScroll", 1215, 255),
        new PaletteItem("VB.VScrollBar", "VScrollBar", StandardGroup, "VScroll", 255, 1215),
        new PaletteItem("VB.Menu", "Menu", AdditionalGroup, "mnu", 0, 0),
        new PaletteItem("MSDataGridLib.DataGrid", "DataGrid", AdditionalGroup, "DataGrid", 3615, 1815),
        new PaletteItem("VB.Shape", "Shape", AdditionalGroup, "Shape", 1215, 1215),
        new PaletteItem("VB.Line", "Line", AdditionalGroup, "Line", 1215, 1215),
        new PaletteItem("VB.Image", "Image", AdditionalGroup, "Image", 1215, 1215),
    };

    public static PaletteItem? FindPaletteItem(string typeName) =>
        Palette.FirstOrDefault(p =>
            p.TypeName.Equals(typeName, StringComparison.OrdinalIgnoreCase) ||
            p.ShortType.Equals(typeName, StringComparison.OrdinalIgnoreCase));

    public static bool IsContainer(FrmControl control) =>
        control.IsForm || control.ShortType is "Frame" or "PictureBox";

    /// <summary>Controls with no Left/Top/Width/Height on the canvas.</summary>
    public static bool HasGeometry(FrmControl control) =>
        !control.IsMenu;

    // ---- property descriptors ----------------------------------------

    private static PropertyDescriptor T(string n) => new(n, PropertyKind.Text);
    private static PropertyDescriptor I(string n) => new(n, PropertyKind.Integer);
    private static PropertyDescriptor B(string n) => new(n, PropertyKind.Boolean);
    private static PropertyDescriptor C(string n) => new(n, PropertyKind.Color);
    private static PropertyDescriptor E(string n, params string[] choices) =>
        new(n, PropertyKind.Enum, choices);

    private static readonly PropertyDescriptor[] Geometry =
        { I("Left"), I("Top"), I("Width"), I("Height") };

    private static readonly PropertyDescriptor[] Common =
    {
        B("Enabled"), B("Visible"), C("BackColor"), C("ForeColor"),
        I("TabIndex"), B("TabStop"), T("ToolTipText"), T("Tag"),
        I("MousePointer"), I("Index"),
    };

    /// <summary>Inspector rows for a control type (Name is handled
    /// separately by the session; it is not a .frm property).</summary>
    public static IReadOnlyList<PropertyDescriptor> PropertiesFor(string shortType)
    {
        var list = new List<PropertyDescriptor>();
        switch (shortType.ToLowerInvariant())
        {
            case "form":
                list.AddRange(new[]
                {
                    T("Caption"), I("ClientWidth"), I("ClientHeight"),
                    I("Left"), I("Top"), C("BackColor"), C("ForeColor"),
                    E("BorderStyle", "None", "Fixed Single", "Sizable",
                        "Fixed Dialog", "Fixed ToolWindow", "Sizable ToolWindow"),
                    B("ControlBox"), B("MinButton"), B("MaxButton"),
                    B("ShowInTaskbar"), B("KeyPreview"),
                    E("StartUpPosition", "Manual", "CenterOwner",
                        "CenterScreen", "Windows Default"),
                    E("WindowState", "Normal", "Minimized", "Maximized"),
                    I("ScaleMode"), T("Tag"), I("MousePointer"),
                });
                break;
            case "menu":
                list.AddRange(new[]
                {
                    T("Caption"), B("Checked"), B("Enabled"), B("Visible"),
                    I("Shortcut"), I("Index"),
                });
                break;
            case "timer":
                list.AddRange(new[] { I("Left"), I("Top"), I("Interval"), B("Enabled"), I("Index") });
                break;
            case "line":
                list.AddRange(new[]
                {
                    I("X1"), I("Y1"), I("X2"), I("Y2"), C("BorderColor"),
                    I("BorderWidth"), E("BorderStyle", "Transparent", "Solid",
                        "Dash", "Dot", "Dash-Dot", "Dash-Dot-Dot", "Inside Solid"),
                    B("Visible"), I("Index"),
                });
                break;
            default:
                list.AddRange(Geometry);
                switch (shortType.ToLowerInvariant())
                {
                    case "label":
                        list.AddRange(new[]
                        {
                            T("Caption"),
                            E("Alignment", "Left Justify", "Right Justify", "Center"),
                            E("BackStyle", "Transparent", "Opaque"),
                            B("AutoSize"), B("WordWrap"),
                            E("BorderStyle", "None", "Fixed Single"),
                        });
                        break;
                    case "textbox":
                        list.AddRange(new[]
                        {
                            T("Text"), B("MultiLine"), B("Locked"),
                            T("PasswordChar"), I("MaxLength"),
                            E("Alignment", "Left Justify", "Right Justify", "Center"),
                            E("ScrollBars", "None", "Horizontal", "Vertical", "Both"),
                            E("BorderStyle", "None", "Fixed Single"),
                        });
                        break;
                    case "commandbutton":
                        list.AddRange(new[]
                        {
                            T("Caption"), B("Default"), B("Cancel"),
                            E("Style", "Standard", "Graphical"),
                        });
                        break;
                    case "checkbox":
                        list.AddRange(new[]
                        {
                            T("Caption"),
                            E("Value", "Unchecked", "Checked", "Grayed"),
                            E("Alignment", "Left Justify", "Right Justify"),
                            E("Style", "Standard", "Graphical"),
                        });
                        break;
                    case "optionbutton":
                        list.AddRange(new[]
                        {
                            T("Caption"), B("Value"),
                            E("Alignment", "Left Justify", "Right Justify"),
                            E("Style", "Standard", "Graphical"),
                        });
                        break;
                    case "combobox":
                        list.AddRange(new[]
                        {
                            T("Text"),
                            E("Style", "Dropdown Combo", "Simple Combo", "Dropdown List"),
                            B("Locked"), B("Sorted"),
                        });
                        break;
                    case "listbox":
                        list.AddRange(new[]
                        {
                            E("MultiSelect", "None", "Simple", "Extended"),
                            B("Sorted"), B("IntegralHeight"),
                            E("Style", "Standard", "Checkbox"),
                        });
                        break;
                    case "frame":
                        list.AddRange(new[]
                        {
                            T("Caption"),
                            E("BorderStyle", "None", "Fixed Single"),
                        });
                        break;
                    case "picturebox":
                        list.AddRange(new[]
                        {
                            B("AutoSize"), B("AutoRedraw"),
                            E("BorderStyle", "None", "Fixed Single"),
                            E("ScaleMode", "User", "Twips", "Point", "Pixel",
                                "Character", "Inch", "Millimeter", "Centimeter"),
                            C("FillColor"),
                            E("FillStyle", "Solid", "Transparent", "Horizontal Line",
                                "Vertical Line", "Upward Diagonal", "Downward Diagonal",
                                "Cross", "Diagonal Cross"),
                        });
                        break;
                    case "image":
                        list.AddRange(new[]
                        {
                            B("Stretch"),
                            E("BorderStyle", "None", "Fixed Single"),
                        });
                        break;
                    case "shape":
                        list.AddRange(new[]
                        {
                            E("Shape", "Rectangle", "Square", "Oval", "Circle",
                                "Rounded Rectangle", "Rounded Square"),
                            C("FillColor"), C("BorderColor"),
                            E("FillStyle", "Solid", "Transparent", "Horizontal Line",
                                "Vertical Line", "Upward Diagonal", "Downward Diagonal",
                                "Cross", "Diagonal Cross"),
                            E("BackStyle", "Transparent", "Opaque"),
                            I("BorderWidth"),
                        });
                        break;
                    case "hscrollbar":
                    case "vscrollbar":
                        list.AddRange(new[]
                        {
                            I("Min"), I("Max"), I("Value"),
                            I("SmallChange"), I("LargeChange"),
                        });
                        break;
                    case "datagrid":
                        list.AddRange(new[] { T("Caption") });
                        break;
                }
                list.AddRange(Common);
                break;
        }
        // De-duplicate while keeping order (e.g. Caption before Common).
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return list.Where(p => seen.Add(p.Name)).ToList();
    }

    public static PropertyDescriptor? FindProperty(string shortType, string name) =>
        PropertiesFor(shortType).FirstOrDefault(p =>
            p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    // ---- events --------------------------------------------------------

    private const string MouseParams =
        "Button As Integer, Shift As Integer, X As Single, Y As Single";
    private const string KeyParams = "KeyCode As Integer, Shift As Integer";

    private static EventDescriptor Ev(string name, string parameters = "",
        bool isDefault = false) => new(name, parameters, isDefault);

    private static readonly EventDescriptor[] MouseKeyEvents =
    {
        Ev("Click"), Ev("DblClick"),
        Ev("MouseDown", MouseParams), Ev("MouseUp", MouseParams),
        Ev("MouseMove", MouseParams),
        Ev("KeyDown", KeyParams), Ev("KeyUp", KeyParams),
        Ev("KeyPress", "KeyAscii As Integer"),
        Ev("GotFocus"), Ev("LostFocus"),
    };

    /// <summary>Events offered in the inspector's Events tab. Only
    /// events the WinForms codegen wires are listed.</summary>
    public static IReadOnlyList<EventDescriptor> EventsFor(string shortType)
    {
        EventDescriptor[] WithDefault(string defaultEvent,
            IEnumerable<EventDescriptor> rest) =>
            rest.Select(e => e.Name == defaultEvent
                ? e with { IsDefault = true } : e).ToArray();

        return shortType.ToLowerInvariant() switch
        {
            "form" => new[]
            {
                Ev("Load", "", true), Ev("Initialize"), Ev("Activate"),
                Ev("Deactivate"), Ev("Resize"), Ev("Paint"),
                Ev("QueryUnload", "Cancel As Integer, UnloadMode As Integer"),
                Ev("Unload", "Cancel As Integer"), Ev("Terminate"),
                Ev("Click"), Ev("DblClick"),
                Ev("KeyDown", KeyParams), Ev("KeyUp", KeyParams),
                Ev("KeyPress", "KeyAscii As Integer"),
                Ev("MouseDown", MouseParams), Ev("MouseUp", MouseParams),
                Ev("MouseMove", MouseParams),
            },
            "menu" => new[] { Ev("Click", "", true) },
            "timer" => new[] { Ev("Timer", "", true) },
            "textbox" => WithDefault("Change",
                new[] { Ev("Change") }.Concat(MouseKeyEvents)),
            "combobox" => WithDefault("Change",
                new[] { Ev("Change"), Ev("DropDown") }.Concat(MouseKeyEvents)),
            "label" => WithDefault("Click",
                new[] { Ev("Change") }.Concat(MouseKeyEvents)),
            "checkbox" or "optionbutton" => WithDefault("Click",
                new[] { Ev("Change") }.Concat(MouseKeyEvents)),
            "hscrollbar" or "vscrollbar" => new[]
            {
                Ev("Change", "", true), Ev("Scroll"),
                Ev("GotFocus"), Ev("LostFocus"),
                Ev("KeyDown", KeyParams), Ev("KeyUp", KeyParams),
            },
            "picturebox" => WithDefault("Click",
                MouseKeyEvents.Concat(new[] { Ev("Resize"), Ev("Paint") })),
            "shape" or "line" or "image" => new[] { Ev("Click", "", true), Ev("DblClick") },
            _ => WithDefault("Click", MouseKeyEvents),
        };
    }

    // ---- VB6 value formatting / parsing -------------------------------

    /// <summary>VB6 named colors accepted in the inspector.</summary>
    public static readonly IReadOnlyDictionary<string, int> NamedColors =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["vbBlack"] = 0x000000, ["vbRed"] = 0x0000FF,
            ["vbGreen"] = 0x00FF00, ["vbYellow"] = 0x00FFFF,
            ["vbBlue"] = 0xFF0000, ["vbMagenta"] = 0xFF00FF,
            ["vbCyan"] = 0xFFFF00, ["vbWhite"] = 0xFFFFFF,
            ["vbScrollBars"] = unchecked((int)0x80000000),
            ["vbDesktop"] = unchecked((int)0x80000001),
            ["vbActiveTitleBar"] = unchecked((int)0x80000002),
            ["vbInactiveTitleBar"] = unchecked((int)0x80000003),
            ["vbMenuBar"] = unchecked((int)0x80000004),
            ["vbWindowBackground"] = unchecked((int)0x80000005),
            ["vbWindowFrame"] = unchecked((int)0x80000006),
            ["vbMenuText"] = unchecked((int)0x80000007),
            ["vbWindowText"] = unchecked((int)0x80000008),
            ["vbButtonFace"] = unchecked((int)0x8000000F),
            ["vbButtonShadow"] = unchecked((int)0x80000010),
            ["vbGrayText"] = unchecked((int)0x80000011),
            ["vbButtonText"] = unchecked((int)0x80000012),
            ["vbHighlight"] = unchecked((int)0x8000000D),
            ["vbHighlightText"] = unchecked((int)0x8000000E),
        };

    /// <summary>OLE color integer -> .frm source text (&amp;H00BBGGRR&amp;).</summary>
    public static string FormatColor(int ole) =>
        "&H" + unchecked((uint)ole).ToString("X8") + "&";

    /// <summary>Inspector display text for a stored property value.</summary>
    public static string FormatValue(PropertyDescriptor descriptor, FrmValue? value)
    {
        if (value is null) return "";
        return descriptor.Kind switch
        {
            PropertyKind.Boolean when value is FrmValue.Number n =>
                n.Value != 0 ? "True" : "False",
            PropertyKind.Color when value is FrmValue.Number n =>
                FormatColor((int)n.Value),
            PropertyKind.Enum when value is FrmValue.Number n =>
                descriptor.ChoiceText((int)n.Value),
            _ => value switch
            {
                FrmValue.String s => s.Value,
                FrmValue.Number n => n.SourceText,
                FrmValue.FrxReference f => $"\"{f.File}\":{f.Offset}",
                FrmValue.Raw r => r.Text,
                _ => "",
            },
        };
    }

    /// <summary>
    /// Parse inspector text into a .frm value, in VB6 formats:
    /// booleans True/False/-1/0, colors &amp;H…&amp; / #RRGGBB / vbRed /
    /// decimal OLE, enums by number or choice text, numbers, strings.
    /// Throws FormatException with a user-readable message.
    /// </summary>
    public static FrmValue ParseValue(PropertyDescriptor descriptor, string text)
    {
        text = text.Trim();
        switch (descriptor.Kind)
        {
            case PropertyKind.Text:
                // Accept an optionally quoted string.
                if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
                    text = text[1..^1].Replace("\"\"", "\"");
                return new FrmValue.String(text);
            case PropertyKind.Boolean:
                if (text.Equals("True", StringComparison.OrdinalIgnoreCase) ||
                    text == "-1" || text == "1")
                    return FrmValue.Number.OfBool(true);
                if (text.Equals("False", StringComparison.OrdinalIgnoreCase) ||
                    text == "0")
                    return FrmValue.Number.OfBool(false);
                throw new FormatException(
                    $"{descriptor.Name}: expected True or False, got '{text}'");
            case PropertyKind.Color:
                return new FrmValue.Number(ParseColor(text, descriptor.Name),
                    FormatColor(ParseColor(text, descriptor.Name)));
            case PropertyKind.Enum:
            {
                // "2", "2 - Dropdown List", or "Dropdown List".
                var head = text.Split('-')[0].Trim();
                if (int.TryParse(head, out var byNumber))
                    return FrmValue.Number.Of(byNumber);
                if (descriptor.Choices is not null)
                    for (var i = 0; i < descriptor.Choices.Length; i++)
                        if (descriptor.Choices[i].Equals(text,
                                StringComparison.OrdinalIgnoreCase))
                            return FrmValue.Number.Of(i);
                throw new FormatException(
                    $"{descriptor.Name}: '{text}' is not a valid choice");
            }
            case PropertyKind.Integer:
                if (TryParseVbNumber(text, out var integer) &&
                    integer == Math.Truncate(integer))
                    return FrmValue.Number.Of(integer);
                throw new FormatException(
                    $"{descriptor.Name}: expected an integer, got '{text}'");
            default: // Number
                if (TryParseVbNumber(text, out var number))
                    return FrmValue.Number.Of(number);
                throw new FormatException(
                    $"{descriptor.Name}: expected a number, got '{text}'");
        }
    }

    /// <summary>Parse an OLE color in any inspector-accepted form.</summary>
    public static int ParseColor(string text, string propertyName = "Color")
    {
        text = text.Trim();
        if (NamedColors.TryGetValue(text, out var named)) return named;
        if (text.StartsWith('#') && text.Length == 7 &&
            int.TryParse(text[1..], System.Globalization.NumberStyles.HexNumber,
                null, out var rgb))
        {
            // #RRGGBB (web order) -> OLE &H00BBGGRR.
            var r = (rgb >> 16) & 0xFF;
            var g = (rgb >> 8) & 0xFF;
            var b = rgb & 0xFF;
            return r | (g << 8) | (b << 16);
        }
        if (TryParseVbNumber(text, out var value))
            return unchecked((int)value);
        throw new FormatException(
            $"{propertyName}: expected a color (&H00BBGGRR&, #RRGGBB, vbRed…), got '{text}'");
    }

    /// <summary>VB6 numeric literal: decimal, &amp;H hex, &amp;O octal,
    /// optional trailing &amp; (Long marker).</summary>
    public static bool TryParseVbNumber(string text, out double value)
    {
        value = 0;
        var body = text.Trim();
        if (body.EndsWith('&') && body.Length > 2) body = body[..^1];
        var negative = body.StartsWith('-');
        var unsigned = negative ? body[1..] : body;
        if (unsigned.StartsWith("&H", StringComparison.OrdinalIgnoreCase))
        {
            if (!uint.TryParse(unsigned[2..],
                    System.Globalization.NumberStyles.HexNumber, null, out var u))
                return false;
            value = negative ? -unchecked((int)u) : unchecked((int)u);
            return true;
        }
        if (unsigned.StartsWith("&O", StringComparison.OrdinalIgnoreCase))
        {
            var result = 0;
            foreach (var digit in unsigned[2..])
            {
                if (digit is < '0' or > '7') return false;
                result = result * 8 + (digit - '0');
            }
            value = negative ? -result : result;
            return true;
        }
        return double.TryParse(body,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out value);
    }
}
