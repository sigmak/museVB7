using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AvaloniaVisualBasic.Runtime.BuiltinControls;

// VB7 M3 phase 2: the drawing layer inside a VBPictureBox template.
// It reads the shapes from its templated parent (the VBPictureBox) at
// render time, so no wiring is needed beyond the template.
public class VBDrawingSurface : Control
{
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (TemplatedParent is not VBPictureBox owner)
            return;
        foreach (var shape in owner.Shapes)
        {
            switch (shape.Kind)
            {
                case VBPictureBox.ShapeKind.Line:
                    context.DrawLine(new Pen(new SolidColorBrush(shape.Color), 1),
                        new Point(shape.X1, shape.Y1), new Point(shape.X2, shape.Y2));
                    break;
                case VBPictureBox.ShapeKind.Box:
                    var rect = new Rect(
                        new Point(Math.Min(shape.X1, shape.X2), Math.Min(shape.Y1, shape.Y2)),
                        new Point(Math.Max(shape.X1, shape.X2), Math.Max(shape.Y1, shape.Y2)));
                    if (shape.Fill.HasValue)
                        context.DrawRectangle(new SolidColorBrush(shape.Fill.Value), null, rect);
                    context.DrawRectangle(null, new Pen(new SolidColorBrush(shape.Color), 1), rect);
                    break;
                case VBPictureBox.ShapeKind.Circle:
                    DrawCircle(context, shape);
                    break;
                case VBPictureBox.ShapeKind.Point:
                    context.DrawRectangle(new SolidColorBrush(shape.Color), null,
                        new Rect(shape.X1, shape.Y1, 1, 1));
                    break;
            }
        }
    }

    private static void DrawCircle(DrawingContext context, VBPictureBox.PictureShape shape)
    {
        var center = new Point(shape.X1, shape.Y1);
        var pen = new Pen(new SolidColorBrush(shape.Color), 1);
        IBrush? fill = shape.Fill.HasValue ? new SolidColorBrush(shape.Fill.Value) : null;
        var fullCircle = shape.StartAngle <= 0 && shape.EndAngle >= Math.PI * 2 - 0.001;
        if (fullCircle)
        {
            context.DrawEllipse(fill, pen, center, shape.X2, shape.Y2);
            return;
        }
        // An arc: parametric start/end points (angles in radians, measured
        // with y pointing down, so increasing angles run clockwise on
        // screen — the same convention as the shape's stored angles).
        var start = new Point(center.X + shape.X2 * Math.Cos(shape.StartAngle),
            center.Y + shape.Y2 * Math.Sin(shape.StartAngle));
        var end = new Point(center.X + shape.X2 * Math.Cos(shape.EndAngle),
            center.Y + shape.Y2 * Math.Sin(shape.EndAngle));
        var sweep = shape.EndAngle - shape.StartAngle;
        var geometry = new StreamGeometry();
        using (var geometryContext = geometry.Open())
        {
            geometryContext.BeginFigure(start, false);
            geometryContext.ArcTo(end, new Size(shape.X2, shape.Y2), 0,
                Math.Abs(sweep) > Math.PI, SweepDirection.Clockwise);
            geometryContext.EndFigure(false);
        }
        context.DrawGeometry(null, pen, geometry);
    }
}
