using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using AvaloniaVisualBasic.Runtime.BuiltinTypes;

namespace AvaloniaVisualBasic.Runtime.BuiltinControls;

// VB7 M3 phase 2: real image + graphics support for the PictureBox.
//
// State (picture, drawn shapes, current position) lives on the control
// itself, not in the template parts: headless unit tests instantiate the
// control without an Application/styles, so the template never applies
// there. OnApplyTemplate pushes the state into the template parts when
// they exist (the real IDE); the Image/surface parts are null headless.
//
// Coordinates are in the runtime's unit (pixels), matching Width/Height
// — not VB6 twips. Graphics are always persistent (as if AutoRedraw were
// True); AutoRedraw itself is accepted but has no separate effect.
public class VBPictureBox : TemplatedControl
{
    static VBPictureBox()
    {
        AttachedEvents.AttachClick<VBPictureBox>();
    }

    public enum ShapeKind
    {
        Line,
        Box,
        Circle,
        Point
    }

    // One drawn graphics object. X1/Y1 is the line start, box top-left,
    // circle centre, or point; X2/Y2 is the line end, box bottom-right,
    // or circle radii (rx, ry). Fill is the fill colour when the shape is
    // filled (Box with F, Circle with a solid FillStyle), else null.
    public sealed class PictureShape
    {
        public PictureShape(ShapeKind kind, double x1, double y1, double x2, double y2,
            Color color, Color? fill, double startAngle = 0, double endAngle = Math.PI * 2)
        {
            Kind = kind;
            X1 = x1;
            Y1 = y1;
            X2 = x2;
            Y2 = y2;
            Color = color;
            Fill = fill;
            StartAngle = startAngle;
            EndAngle = endAngle;
        }

        public ShapeKind Kind { get; }
        public double X1 { get; }
        public double Y1 { get; }
        public double X2 { get; }
        public double Y2 { get; }
        public Color Color { get; }
        public Color? Fill { get; }
        public double StartAngle { get; }
        public double EndAngle { get; }
    }

    private readonly List<PictureShape> shapes = new();
    private Image? imagePart;
    private VBDrawingSurface? surfacePart;

    // The file path of the current picture ("" when none). VB6's Picture
    // is a StdPicture object; this runtime represents pictures by path.
    public string? PicturePath { get; private set; }

    public Bitmap? PictureBitmap { get; private set; }

    // The pixel size of the current picture (from the decoded bitmap, or
    // from the PNG header when decoding is unavailable — see SetPicture).
    public PixelSize? PictureSize { get; private set; }

    public bool AutoSize { get; set; }

    public double CurrentX { get; set; }

    public double CurrentY { get; set; }

    public VBColor FillColor { get; set; } = VBColor.Black;

    public FillStyles FillStyle { get; set; } = FillStyles.Transparent;

    public IReadOnlyList<PictureShape> Shapes => shapes;

    // VB6 ScaleWidth/ScaleHeight in the runtime's unit (pixels).
    public double ScaleWidth => double.IsNaN(Width) ? Bounds.Width : Width;
    public double ScaleHeight => double.IsNaN(Height) ? Bounds.Height : Height;

    // Loads the picture from a file (BMP/PNG/JPEG/GIF via Avalonia).
    // A missing file throws FileNotFoundException, which the interpreter
    // maps to VB6 run-time error 53. Pass null/"" to clear the picture.
    //
    // Decoding needs the platform render interface, which does not exist
    // in headless runs (tests: no Application). There, the PNG
    // dimensions are read from the IHDR header instead, so AutoSize
    // still works; the bitmap itself stays null and nothing renders
    // headless.
    public void SetPicture(string? path)
    {
        PictureBitmap?.Dispose();
        PictureBitmap = null;
        PictureSize = null;
        if (string.IsNullOrEmpty(path))
        {
            PicturePath = null;
            ApplyPictureToTemplatePart();
            return;
        }
        if (!File.Exists(path))
            throw new FileNotFoundException("Picture file not found", path);
        PicturePath = path;
        if (Application.Current == null)
        {
            PictureSize = TryReadPngSize(path);
        }
        else
        {
            PictureBitmap = new Bitmap(path);
            PictureSize = PictureBitmap.PixelSize;
        }
        if (AutoSize && PictureSize is { } size)
        {
            Width = size.Width;
            Height = size.Height;
        }
        ApplyPictureToTemplatePart();
    }

    // Reads width/height from a PNG file's IHDR chunk (big-endian).
    // Returns null for non-PNG files or unreadable headers.
    private static PixelSize? TryReadPngSize(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> header = stackalloc byte[24];
            if (stream.Read(header) < 24)
                return null;
            if (header[0] != 0x89 || header[1] != (byte)'P' || header[2] != (byte)'N' || header[3] != (byte)'G'
                || header[12] != (byte)'I' || header[13] != (byte)'H' || header[14] != (byte)'D' || header[15] != (byte)'R')
                return null;
            var width = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
            var height = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
            return width > 0 && height > 0 ? new PixelSize(width, height) : null;
        }
        catch
        {
            return null;
        }
    }

    public void ClearGraphics()
    {
        shapes.Clear();
        CurrentX = 0;
        CurrentY = 0;
        InvalidateSurface();
    }

    public void DrawLine(Point from, Point to, Color color)
    {
        shapes.Add(new PictureShape(ShapeKind.Line, from.X, from.Y, to.X, to.Y, color, null));
        CurrentX = to.X;
        CurrentY = to.Y;
        InvalidateSurface();
    }

    public void DrawBox(Point from, Point to, Color color, Color? fill)
    {
        shapes.Add(new PictureShape(ShapeKind.Box, from.X, from.Y, to.X, to.Y, color, fill));
        CurrentX = to.X;
        CurrentY = to.Y;
        InvalidateSurface();
    }

    public void DrawCircle(Point center, double radius, double aspect, Color color, Color? fill,
        double startAngle = 0, double endAngle = Math.PI * 2)
    {
        shapes.Add(new PictureShape(ShapeKind.Circle, center.X, center.Y,
            radius, radius * aspect, color, fill, startAngle, endAngle));
        CurrentX = center.X;
        CurrentY = center.Y;
        InvalidateSurface();
    }

    public void DrawPoint(Point point, Color color)
    {
        shapes.Add(new PictureShape(ShapeKind.Point, point.X, point.Y, point.X, point.Y, color, null));
        CurrentX = point.X;
        CurrentY = point.Y;
        InvalidateSurface();
    }

    // VB6 `Point(x, y)`: the colour of the topmost drawn shape at the
    // point, else the background colour. The picture bitmap itself is
    // NOT sampled (its pixels are not readable through Avalonia's Bitmap).
    // Returns a VB6 colour Long (&HBBGGRR).
    public int PointColor(double x, double y)
    {
        for (var i = shapes.Count - 1; i >= 0; i--)
        {
            var shape = shapes[i];
            if (TryHitTest(shape, x, y, out var color))
                return ToOle(color!.Value);
        }
        var backColor = AttachedProperties.GetBackColor(this) ?? VBColor.FromSystemColor(VbSystemColor.Btnface);
        return ToOle(backColor);
    }

    // VB6 colour Long for an Avalonia colour.
    public static int ToOle(Color color) => color.R | (color.G << 8) | (color.B << 16);

    // VB6 colour Long for a VBColor (system colours stay system colours).
    public static int ToOle(VBColor color)
    {
        if (color.Type == VBColor.ColorType.SystemColor)
            return unchecked((int)0x80000000) | (int)color.SystemColor;
        return color.R | (color.G << 8) | (color.B << 16);
    }

    private static bool TryHitTest(PictureShape shape, double x, double y, out Color? color)
    {
        color = null;
        switch (shape.Kind)
        {
            case ShapeKind.Point:
                if (Math.Abs(x - shape.X1) <= 0.5 && Math.Abs(y - shape.Y1) <= 0.5)
                    color = shape.Color;
                break;
            case ShapeKind.Line:
                if (DistanceToSegment(x, y, shape.X1, shape.Y1, shape.X2, shape.Y2) <= 1.5)
                    color = shape.Color;
                break;
            case ShapeKind.Box:
                var left = Math.Min(shape.X1, shape.X2);
                var right = Math.Max(shape.X1, shape.X2);
                var top = Math.Min(shape.Y1, shape.Y2);
                var bottom = Math.Max(shape.Y1, shape.Y2);
                if (shape.Fill.HasValue && x >= left && x <= right && y >= top && y <= bottom)
                    color = shape.Fill.Value;
                else if (NearBorder(x, y, left, right, top, bottom))
                    color = shape.Color;
                break;
            case ShapeKind.Circle:
                var dx = (x - shape.X1) / shape.X2;
                var dy = (y - shape.Y1) / shape.Y2;
                var r = Math.Sqrt(dx * dx + dy * dy);
                if (shape.Fill.HasValue && r <= 1)
                    color = shape.Fill.Value;
                else if (r >= 0.95 && r <= 1.05)
                    color = shape.Color;
                break;
        }
        return color != null;
    }

    private static bool NearBorder(double x, double y, double left, double right, double top, double bottom)
    {
        const double tolerance = 1.5;
        if (x < left - tolerance || x > right + tolerance || y < top - tolerance || y > bottom + tolerance)
            return false;
        return Math.Abs(x - left) <= tolerance || Math.Abs(x - right) <= tolerance
            || Math.Abs(y - top) <= tolerance || Math.Abs(y - bottom) <= tolerance;
    }

    private static double DistanceToSegment(double px, double py, double x1, double y1, double x2, double y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var lengthSquared = dx * dx + dy * dy;
        double t = lengthSquared == 0 ? 0 : ((px - x1) * dx + (py - y1) * dy) / lengthSquared;
        t = Math.Clamp(t, 0, 1);
        var nearestX = x1 + t * dx;
        var nearestY = y1 + t * dy;
        return Math.Sqrt((px - nearestX) * (px - nearestX) + (py - nearestY) * (py - nearestY));
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        imagePart = e.NameScope.Find("PART_Image") as Image;
        surfacePart = e.NameScope.Find("PART_Surface") as VBDrawingSurface;
        ApplyPictureToTemplatePart();
        surfacePart?.InvalidateVisual();
    }

    private void ApplyPictureToTemplatePart()
    {
        if (imagePart != null)
            imagePart.Source = PictureBitmap;
    }

    private void InvalidateSurface()
    {
        surfacePart?.InvalidateVisual();
    }
}
