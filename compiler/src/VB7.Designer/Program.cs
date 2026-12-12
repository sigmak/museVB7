namespace VB7.Designer;

// VB7 form designer (roadmap phase 3B).
// usage: VB7.Designer [Form1.frm]
// Modern designer UX (component palette + Object Inspector, after
// Delphi; snap guides / multi-select / searchable properties after
// modern IDEs) over the VB6 .frm format — not a VB6 IDE replica.
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        var session = args.Length > 0 && File.Exists(args[0])
            ? DesignerSession.Open(args[0])
            : DesignerSession.NewForm();
        Application.Run(new MainForm(session));
    }
}

/// <summary>Flat light theme with one accent color. Deliberately not
/// the VB6 gray look: compatibility is the file format, not the UI.</summary>
internal static class Theme
{
    public static readonly Color Accent = Color.FromArgb(0x25, 0x63, 0xEB);
    public static readonly Color AccentSoft = Color.FromArgb(0xDB, 0xEA, 0xFE);
    public static readonly Color Background = Color.FromArgb(0xF3, 0xF4, 0xF6);
    public static readonly Color Surface = Color.White;
    public static readonly Color Border = Color.FromArgb(0xE5, 0xE7, 0xEB);
    public static readonly Color Text = Color.FromArgb(0x11, 0x18, 0x27);
    public static readonly Color Muted = Color.FromArgb(0x6B, 0x72, 0x80);
    public static readonly Color CanvasDots = Color.FromArgb(0xD1, 0xD5, 0xDB);
    public static readonly Font Ui = new("Segoe UI", 9f);
    public static readonly Font UiSmall = new("Segoe UI", 8.5f);
    public static readonly Font UiBold = new("Segoe UI", 9f, FontStyle.Bold);
    public static readonly Font Mono = new("Consolas", 9f);
}
