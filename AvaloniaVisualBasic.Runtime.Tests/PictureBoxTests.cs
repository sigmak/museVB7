using System.IO.Compression;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using AvaloniaVisualBasic.Runtime.BuiltinControls;
using AvaloniaVisualBasic.Runtime.BuiltinTypes;
using AvaloniaVisualBasic.Runtime.Components;
using AvaloniaVisualBasic.Runtime.Interpreter;
using AvaloniaVisualBasic.Runtime.ProjectElements;
using AvaloniaVisualBasic.Runtime.Serialization;

namespace AvaloniaVisualBasic.Runtime.Tests;

// VB7 M3 phase 2: PictureBox Picture / AutoSize / graphics methods.
//
// Shape assertions read the control's state directly (the same objects
// the template's drawing surface renders); property round-trips go
// through VB code. Visual rendering itself is NOT covered here — see
// BUILD-LOG. Coordinates are pixels, matching Width/Height.
public class PictureBoxTests : BaseVBTestFixture
{
    private readonly List<string> tempFiles = new();

    [TearDown]
    public void CleanupTempFiles()
    {
        foreach (var file in tempFiles)
        {
            try { File.Delete(file); } catch (IOException) { }
        }
        tempFiles.Clear();
    }

    // Writes a valid PNG of the given size (solid red pixels) to a temp
    // file and returns its path. Written by hand (IHDR + zlib IDAT +
    // IEND with correct CRCs) because headless tests cannot use
    // Avalonia's bitmap APIs — decoding needs the platform render
    // interface, which does not exist without an Application.
    private string CreateTestPng(int width, int height)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png");
        using var stream = File.Create(path);
        stream.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var ihdr = new byte[13];
        WriteBigEndian(ihdr, 0, width);
        WriteBigEndian(ihdr, 4, height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // colour type 6 = RGBA
        WriteChunk(stream, "IHDR", ihdr);
        using var raw = new MemoryStream();
        for (var y = 0; y < height; y++)
        {
            raw.WriteByte(0); // filter: none
            for (var x = 0; x < width; x++)
                raw.Write(new byte[] { 255, 0, 0, 255 });
        }
        raw.Position = 0;
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            raw.CopyTo(zlib);
        WriteChunk(stream, "IDAT", compressed.ToArray());
        WriteChunk(stream, "IEND", Array.Empty<byte>());
        tempFiles.Add(path);
        return path;
    }

    private static void WriteBigEndian(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        var length = new byte[4];
        WriteBigEndian(length, 0, data.Length);
        stream.Write(length);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);
        var crc = new byte[4];
        WriteBigEndian(crc, 0, (int)Crc32(typeBytes, data));
        stream.Write(crc);
    }

    // Standard CRC-32 (IEEE 802.3) over the chunk type + data.
    private static uint Crc32(byte[] type, byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (var b in type.Concat(data))
        {
            crc ^= b;
            for (var i = 0; i < 8; i++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        return crc ^ 0xFFFFFFFF;
    }

    private VBPictureBox AllocPicture(string name = "Picture1", bool autoSize = false)
    {
        var pictureBox = new VBPictureBox { AutoSize = autoSize };
        context.AllocVariable(rootEnv, name, new Vb6Value(pictureBox));
        return pictureBox;
    }

    private sealed class TestErrorSink : IDeserializeErrorSink
    {
        public List<string> Errors { get; } = new();
        public void LogError(string error) => Errors.Add(error);
    }

    [Test]
    public async Task LoadPicture_SetsPicture_And_AutoSize_Resizes()
    {
        var path = CreateTestPng(10, 20);
        var pictureBox = AllocPicture(autoSize: true);
        pictureBox.Width = 200;
        pictureBox.Height = 100;
        await Run($@"
            Picture1.Picture = LoadPicture(""{path}"")
            Debug.Print Picture1.Picture
        ");

        Assert.That(pictureBox.PicturePath, Is.EqualTo(path));
        // Headless there is no decoded bitmap (no platform render
        // interface); the size comes from the PNG header instead.
        Assert.That(pictureBox.PictureSize, Is.EqualTo(new PixelSize(10, 20)));
        Assert.That(pictureBox.Width, Is.EqualTo(10));
        Assert.That(pictureBox.Height, Is.EqualTo(20));
        AssertDebugLog(new List<Vb6Value> { new(path) });
    }

    [Test]
    public async Task LoadPicture_WithoutAutoSize_KeepsSize()
    {
        var path = CreateTestPng(10, 20);
        var pictureBox = AllocPicture(autoSize: false);
        pictureBox.Width = 200;
        pictureBox.Height = 100;
        await Run($@"
            Picture1.Picture = LoadPicture(""{path}"")
        ");

        Assert.That(pictureBox.Width, Is.EqualTo(200));
        Assert.That(pictureBox.Height, Is.EqualTo(100));
    }

    [Test]
    public async Task LoadPicture_Empty_ClearsPicture()
    {
        var path = CreateTestPng(10, 20);
        var pictureBox = AllocPicture();
        await Run($@"
            Picture1.Picture = LoadPicture(""{path}"")
            Picture1.Picture = LoadPicture()
            Debug.Print Picture1.Picture
        ");

        Assert.That(pictureBox.PicturePath, Is.Null);
        Assert.That(pictureBox.PictureBitmap, Is.Null);
        Assert.That(pictureBox.PictureSize, Is.Null);
        AssertDebugLog(new List<Vb6Value> { new("") });
    }

    [Test]
    public async Task LoadPicture_MissingFile_IsError53()
    {
        AllocPicture();
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png");
        await Run($@"
            On Error Resume Next
            Picture1.Picture = LoadPicture(""{missing}"")
            Debug.Print Err.Number
        ");

        AssertDebugLog(new List<Vb6Value> { new(53) });
    }

    [Test]
    public async Task Rgb_Returns_VB6_Color_Long()
    {
        await Run(@"
            Debug.Print RGB(255, 0, 0)
            Debug.Print RGB(0, 0, 255)
            Debug.Print RGB(255, 255, 255)
        ");

        AssertDebugLog(new List<Vb6Value> { new(255), new(16711680), new(16777215) });
    }

    [Test]
    public async Task BackColor_Accepts_VbColorConstant()
    {
        // Regression test (M3 phase 2): colour properties are VBColor
        // typed, but VB6 writes colours as Long values (`vbRed`).
        var label = new VBLabel();
        context.AllocVariable(rootEnv, "Label1", new Vb6Value(label));
        await Run(@"
            Label1.BackColor = vbRed
        ");

        Assert.That(AttachedProperties.GetBackColor(label), Is.EqualTo(VBColor.FromColor(255, 0, 0)));
    }

    [Test]
    public async Task Line_DrawsSegment_And_UpdatesCurrentXY()
    {
        var pictureBox = AllocPicture();
        await Run(@"
            Picture1.Line (10, 20)-(100, 200), vbRed
            Debug.Print Picture1.CurrentX
            Debug.Print Picture1.CurrentY
        ");

        Assert.That(pictureBox.Shapes.Count, Is.EqualTo(1));
        var shape = pictureBox.Shapes[0];
        Assert.That(shape.Kind, Is.EqualTo(VBPictureBox.ShapeKind.Line));
        Assert.That((shape.X1, shape.Y1, shape.X2, shape.Y2), Is.EqualTo((10.0, 20.0, 100.0, 200.0)));
        Assert.That(shape.Color, Is.EqualTo(Colors.Red));
        AssertDebugLog(new List<Vb6Value> { new(100.0), new(200.0) });
    }

    [Test]
    public async Task Line_FromCurrentPosition_WithSinglePoint()
    {
        var pictureBox = AllocPicture();
        await Run(@"
            Picture1.PSet (5, 5)
            Picture1.Line (50, 60)
        ");

        Assert.That(pictureBox.Shapes.Count, Is.EqualTo(2));
        var line = pictureBox.Shapes[1];
        Assert.That(line.Kind, Is.EqualTo(VBPictureBox.ShapeKind.Line));
        Assert.That((line.X1, line.Y1), Is.EqualTo((5.0, 5.0)));
        Assert.That((line.X2, line.Y2), Is.EqualTo((50.0, 60.0)));
    }

    [Test]
    public async Task Line_Step_IsRelativeToCurrentXY()
    {
        var pictureBox = AllocPicture();
        await Run(@"
            Picture1.PSet (100, 100)
            Picture1.Line Step (10, 20)-Step (30, 40)
        ");

        Assert.That(pictureBox.Shapes.Count, Is.EqualTo(2));
        var line = pictureBox.Shapes[1];
        Assert.That((line.X1, line.Y1, line.X2, line.Y2), Is.EqualTo((110.0, 120.0, 130.0, 140.0)));
    }

    [Test]
    public async Task Line_Box_And_FilledBox()
    {
        var pictureBox = AllocPicture();
        await Run(@"
            Picture1.Line (0, 0)-(50, 50), vbBlue, B
            Picture1.Line (60, 60)-(90, 90), vbGreen, BF
            Debug.Print Picture1.CurrentX
        ");

        Assert.That(pictureBox.Shapes.Count, Is.EqualTo(2));
        var outline = pictureBox.Shapes[0];
        Assert.That(outline.Kind, Is.EqualTo(VBPictureBox.ShapeKind.Box));
        Assert.That(outline.Fill, Is.Null);
        Assert.That(outline.Color, Is.EqualTo(Colors.Blue));
        var filled = pictureBox.Shapes[1];
        Assert.That(filled.Kind, Is.EqualTo(VBPictureBox.ShapeKind.Box));
        // BF fills with the current FillColor (Black by default).
        Assert.That(filled.Fill, Is.EqualTo(Colors.Black));
        // VB6 vbGreen is pure green (#00FF00), i.e. CSS Lime — not
        // Avalonia's Colors.Green (#008000).
        Assert.That(filled.Color, Is.EqualTo(Colors.Lime));
    }

    [Test]
    public async Task Circle_Draws_And_Point_ReturnsColor()
    {
        var pictureBox = AllocPicture();
        pictureBox.Width = 200;
        pictureBox.Height = 200;
        await Run(@"
            Picture1.BackColor = vbWhite
            Picture1.Circle (50, 50), 20, vbRed
            Debug.Print Picture1.Point(50, 50)
            Debug.Print Picture1.Point(50, 69)
            Debug.Print Picture1.Point(0, 0)
            Debug.Print Picture1.CurrentX
            Debug.Print Picture1.CurrentY
        ");

        Assert.That(pictureBox.Shapes.Count, Is.EqualTo(1));
        var circle = pictureBox.Shapes[0];
        Assert.That(circle.Kind, Is.EqualTo(VBPictureBox.ShapeKind.Circle));
        Assert.That((circle.X1, circle.Y1), Is.EqualTo((50.0, 50.0)));
        Assert.That((circle.X2, circle.Y2), Is.EqualTo((20.0, 20.0)));
        // Inside the circle: the outline colour (fill is transparent);
        // on the rim: red; outside: the white background.
        AssertDebugLog(new List<Vb6Value> { new(16777215), new(255), new(16777215), new(50.0), new(50.0) });
    }

    [Test]
    public async Task Circle_Filled_When_FillStyleSolid()
    {
        var pictureBox = AllocPicture();
        await Run(@"
            Picture1.FillColor = vbBlue
            Picture1.FillStyle = 1
            Picture1.Circle (50, 50), 20
            Debug.Print Picture1.Point(50, 50)
        ");

        var circle = pictureBox.Shapes[0];
        Assert.That(circle.Fill, Is.EqualTo(Colors.Blue));
        AssertDebugLog(new List<Vb6Value> { new(16711680) });
    }

    [Test]
    public async Task PSet_And_Cls()
    {
        var pictureBox = AllocPicture();
        await Run(@"
            Picture1.BackColor = vbWhite
            Picture1.PSet (10, 20), vbRed
            Debug.Print Picture1.Point(10, 20)
            Picture1.Cls
            Debug.Print Picture1.Point(10, 20)
        ");

        Assert.That(pictureBox.Shapes.Count, Is.EqualTo(0));
        Assert.That(pictureBox.CurrentX, Is.EqualTo(0));
        Assert.That(pictureBox.CurrentY, Is.EqualTo(0));
        AssertDebugLog(new List<Vb6Value> { new(255), new(16777215) });
    }

    [Test]
    public async Task ScaleWidth_Height_Reflect_ControlSize()
    {
        var pictureBox = AllocPicture();
        pictureBox.Width = 200;
        pictureBox.Height = 100;
        await Run(@"
            Debug.Print Picture1.ScaleWidth
            Debug.Print Picture1.ScaleHeight
        ");

        AssertDebugLog(new List<Vb6Value> { new(200.0), new(100.0) });
    }

    [Test]
    public async Task CurrentXY_Are_ReadWrite()
    {
        AllocPicture();
        await Run(@"
            Picture1.CurrentX = 42
            Picture1.CurrentY = 24
            Debug.Print Picture1.CurrentX
            Debug.Print Picture1.CurrentY
        ");

        AssertDebugLog(new List<Vb6Value> { new(42.0), new(24.0) });
    }

    [Test]
    public void Deserialize_FrxPicture_DoesNotBreakFormLoad()
    {
        var project = new ProjectDefinition(VBProjectType.EXE, "Test");
        var sink = new TestErrorSink();
        var form = new FormDeserializer().Deserialize(project, @"
VERSION 5.00
Begin VB.Form Form1
   Caption         =   ""Form1""
   ClientHeight    =   3000
   ClientWidth     =   4000
   Begin VB.PictureBox Picture1
      Height          =   1000
      Left            =   0
      Top             =   0
      Width           =   1000
      Picture         =   ""Form1.frx"":0000
   End
End
", sink);

        Assert.That(form, Is.Not.Null);
        var picture = form!.Components.Single(c => c.BaseClass == PictureBoxComponentClass.Instance);
        // The .frx picture is skipped (logged), never stored as a path.
        Assert.That(picture.GetPropertyOrDefault(VBProperties.PictureProperty), Is.Null.Or.Empty);
        Assert.That(sink.Errors.Count, Is.EqualTo(1));
    }

    [Test]
    public void Instantiate_Applies_AutoSize_And_FillColor()
    {
        var instance = new ComponentInstance(PictureBoxComponentClass.Instance, "Picture1")
            .SetProperty(VBProperties.AutoSizeProperty, true)
            .SetProperty(VBProperties.FillColorProperty, VBColor.FromColor(255, 0, 0))
            .SetProperty(VBProperties.FillStyleProperty, FillStyles.Solid);
        var pictureBox = (VBPictureBox)PictureBoxComponentClass.Instance.Instantiate(instance);

        Assert.That(pictureBox.AutoSize, Is.True);
        Assert.That(pictureBox.FillColor, Is.EqualTo(VBColor.FromColor(255, 0, 0)));
        Assert.That(pictureBox.FillStyle, Is.EqualTo(FillStyles.Solid));
    }
}
