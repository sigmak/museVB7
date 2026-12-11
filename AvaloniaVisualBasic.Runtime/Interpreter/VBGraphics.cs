using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Antlr4.Runtime.Tree;
using Avalonia;
using Avalonia.Media;
using AvaloniaVisualBasic.Runtime.BuiltinControls;
using AvaloniaVisualBasic.Runtime.BuiltinTypes;

namespace AvaloniaVisualBasic.Runtime.Interpreter;

// VB7 M3 phase 2: VB6 graphics-method syntax on PictureBox (and, in
// principle, any control with graphics methods).
//
// `Line`, `Circle` and `PSet` take coordinate pairs — `(x, y)` — which
// the grammar parses as vsStruct, and `Line` takes a *pair* of them
// joined by `-`: `(x1, y1)-(x2, y2)`. Plain argument evaluation cannot
// express that (a struct has no value, and subtracting two structs is
// meaningless), so these methods are parsed from the call's syntax tree
// here, before normal argument evaluation runs. A `Step` prefix means
// "relative to CurrentX/CurrentY". Coordinates are pixels, matching the
// runtime's Width/Height — not VB6 twips.
//
// Two parse shapes exist for a pair: `(x, y)` after a space parses as
// one struct argument, while `Method(x, y)` with no space parses as
// two separate arguments (and `Step (x, y)` as a call with two args).
// Both shapes are handled.
public static class VBGraphics
{
    public static bool IsGraphicsMethod(string method) =>
        method.Equals("line", StringComparison.OrdinalIgnoreCase)
        || method.Equals("circle", StringComparison.OrdinalIgnoreCase)
        || method.Equals("pset", StringComparison.OrdinalIgnoreCase);

    // One parsed argument: a coordinate, a line segment, or a plain value.
    public abstract record GraphicsArg;
    public sealed record CoordArg(double X, double Y, bool Relative) : GraphicsArg;
    public sealed record SegmentArg(CoordArg From, CoordArg To) : GraphicsArg;
    public sealed record ValueArg(Vb6Value Value) : GraphicsArg;

    // Executes a graphics statement (`Line` / `Circle` / `PSet`) on a
    // PictureBox, parsing its arguments from the syntax tree. Returns
    // false when the call is not a graphics call after all, so the caller
    // can fall back to normal method handling. `statementContext` is the
    // call's statement context, used for run-time error reporting.
    public static async Task<bool> TryExecuteStatement(VBPictureBox pictureBox, string method,
        VB6Parser.ArgsCallContext? argsCall, ExpressionExecutor executor,
        Antlr4.Runtime.ParserRuleContext statementContext)
    {
        if (!IsGraphicsMethod(method))
            return false;
        var parsed = await TryParseArgs(argsCall, executor, statementContext);
        if (parsed == null)
            return false;
        switch (method.ToLowerInvariant())
        {
            case "line":
                ExecuteLine(pictureBox, parsed, statementContext);
                return true;
            case "circle":
                ExecuteCircle(pictureBox, parsed, statementContext);
                return true;
            case "pset":
                ExecutePSet(pictureBox, parsed, statementContext);
                return true;
            default:
                return false;
        }
    }

    // Parses `Point(x, y)` arguments from the syntax tree; returns the
    // coordinate, or null when the arguments are not a coordinate pair.
    public static async Task<CoordArg?> TryParsePointArgs(
        VB6Parser.ArgsCallContext? argsCall, ExpressionExecutor executor,
        Antlr4.Runtime.ParserRuleContext statementContext)
    {
        var parsed = await TryParseArgs(argsCall, executor, statementContext);
        if (parsed == null || parsed.Count == 0 || parsed[0] is not CoordArg coord)
            return null;
        return coord;
    }

    // Parses the arguments of a graphics call from its syntax tree.
    // Returns null when an argument is not graphics-shaped, so the caller
    // can fall back to normal evaluation (which reports the real error).
    public static async Task<List<GraphicsArg>?> TryParseArgs(
        VB6Parser.ArgsCallContext? argsCall, ExpressionExecutor executor,
        Antlr4.Runtime.ParserRuleContext statementContext)
    {
        var parsed = new List<GraphicsArg>();
        if (argsCall == null)
            return parsed;
        foreach (var arg in argsCall.argCall())
        {
            var valueStmt = arg.valueStmt();
            if (valueStmt == null)
            {
                // An omitted argument (`, ,`): VB6 Empty.
                parsed.Add(new ValueArg(Vb6Value.Variant));
                continue;
            }
            var parsedArg = await ParseArg(valueStmt, executor, statementContext);
            if (parsedArg == null)
                return null;
            parsed.Add(parsedArg);
        }
        // VB7 M3 phase 2: `PSet(10, 20)` / `Circle(50, 50), 20` (no
        // space before the paren) parse the pair as two separate
        // arguments, not a struct. Merge two leading numeric values
        // into the coordinate pair they are.
        if (parsed.Count >= 2
            && parsed[0] is ValueArg first && parsed[1] is ValueArg second
            && TryNumber(first.Value, out var x) && TryNumber(second.Value, out var y))
        {
            parsed.RemoveRange(0, 2);
            parsed.Insert(0, new CoordArg(x, y, Relative: false));
        }
        return parsed;
    }

    private static bool TryNumber(Vb6Value value, out double number)
    {
        number = value.Value switch
        {
            int i => i,
            long l => l,
            double d => d,
            float f => f,
            _ => double.NaN,
        };
        return !double.IsNaN(number);
    }

    private static async Task<GraphicsArg?> ParseArg(IParseTree valueStmt, ExpressionExecutor executor,
        Antlr4.Runtime.ParserRuleContext statementContext)
    {
        // A bare `B`, `F` or `BF` is the Line box flag, not a variable.
        // (Checked on the raw text: the flag position is positional, so
        // the parser cannot tell it apart from a variable reference.)
        var text = valueStmt.GetText();
        if (valueStmt is VB6Parser.VsICSContext
            && (text.Equals("B", StringComparison.OrdinalIgnoreCase)
                || text.Equals("F", StringComparison.OrdinalIgnoreCase)
                || text.Equals("BF", StringComparison.OrdinalIgnoreCase)))
            return new ValueArg(new Vb6Value(text.ToUpperInvariant()));
        if (await TryParseCoord(valueStmt, executor, statementContext) is { } coord)
            return coord;
        if (valueStmt is VB6Parser.VsMinusContext minus)
        {
            var left = await TryParseCoord(minus.valueStmt(0), executor, statementContext);
            var right = await TryParseCoord(minus.valueStmt(1), executor, statementContext);
            if (left != null && right != null)
                return new SegmentArg(left, right);
        }
        return new ValueArg(await executor.EvaluateValue(valueStmt));
    }

    // A coordinate: `(x, y)`, optionally `Step`-prefixed (relative to
    // CurrentX/CurrentY). Returns null when the tree is not a coordinate.
    private static async Task<CoordArg?> TryParseCoord(IParseTree valueStmt, ExpressionExecutor executor,
        Antlr4.Runtime.ParserRuleContext statementContext)
    {
        if (valueStmt is VB6Parser.VsStructContext structCtx)
        {
            var values = structCtx.valueStmt();
            if (values.Length != 2)
                return null;
            var x = await executor.EvaluateValue(values[0]);
            var y = await executor.EvaluateValue(values[1]);
            return new CoordArg(ToDouble(x, structCtx), ToDouble(y, structCtx), Relative: false);
        }
        if (await TryParseStepCall(valueStmt, executor, statementContext) is { } stepCoord)
            return stepCoord;
        return null;
    }

    // `Step (x, y)`: parsed as a call to a procedure named Step with the
    // coordinate pair as its arguments (the parens are the call's
    // argument list, not a struct), or — defensively — as a single
    // struct argument. Either way the pair is relative to CurrentX/Y.
    private static async Task<CoordArg?> TryParseStepCall(IParseTree valueStmt, ExpressionExecutor executor,
        Antlr4.Runtime.ParserRuleContext statementContext)
    {
        if (valueStmt is not VB6Parser.VsICSContext ics)
            return null;
        var procCall = ics.implicitCallStmt_InStmt().iCS_S_ProcedureOrArrayCall();
        if (procCall?.ambiguousIdentifier() == null
            || !procCall.ambiguousIdentifier().GetText().Equals("Step", StringComparison.OrdinalIgnoreCase))
            return null;
        if (procCall.argsCall().Length != 1)
            return null;
        var args = procCall.argsCall(0).argCall();
        if (args.Length == 2)
        {
            var x = await executor.EvaluateValue(args[0].valueStmt());
            var y = await executor.EvaluateValue(args[1].valueStmt());
            return new CoordArg(ToDouble(x, procCall), ToDouble(y, procCall), Relative: true);
        }
        if (args.Length == 1 && args[0].valueStmt() != null
            && await TryParseCoord(args[0].valueStmt(), executor, statementContext) is { } inner)
            return inner with { Relative = true };
        return null;
    }

    private static void ExecuteLine(VBPictureBox pictureBox, List<GraphicsArg> args,
        Antlr4.Runtime.ParserRuleContext context)
    {
        Point from;
        Point to;
        int nextArg;
        if (args.Count == 0)
            throw new VBRunTimeException(context, VBStandardError.InvalidProcedureCall, "Line requires coordinates");
        if (args[0] is SegmentArg segment)
        {
            from = Resolve(pictureBox, segment.From);
            to = Resolve(pictureBox, segment.To);
            nextArg = 1;
        }
        else if (args[0] is CoordArg coord)
        {
            // `Line (x, y)`: from the current position to the point.
            from = new Point(pictureBox.CurrentX, pictureBox.CurrentY);
            to = Resolve(pictureBox, coord);
            nextArg = 1;
        }
        else
        {
            throw new VBRunTimeException(context, VBStandardError.TypeMismatch,
                "Line requires a coordinate pair");
        }

        var color = ForeColor(pictureBox);
        string? flag = null;
        for (var i = nextArg; i < args.Count; i++)
        {
            if (args[i] is not ValueArg valueArg)
                continue;
            var value = valueArg.Value;
            if (value.Value is string flagText
                && (flagText.Equals("B", StringComparison.OrdinalIgnoreCase)
                    || flagText.Equals("F", StringComparison.OrdinalIgnoreCase)
                    || flagText.Equals("BF", StringComparison.OrdinalIgnoreCase)))
            {
                // Lenient: a flag in the colour position (`Line ..., B`)
                // is still treated as the box flag.
                flag = flagText.ToUpperInvariant();
            }
            else if (!IsOmitted(value))
            {
                color = ColorFromValue(value, pictureBox, context);
            }
        }

        // A lone `F` is a syntax error in VB6 (the flag is `B[F]`), but
        // treat it leniently as a filled box rather than failing.
        if (flag != null && (flag.Contains('B') || flag.Contains('F')))
        {
            Color? fill = null;
            if (flag.Contains('F'))
                fill = ToAvaloniaColor(FillColor(pictureBox));
            pictureBox.DrawBox(from, to, color, fill);
        }
        else
        {
            pictureBox.DrawLine(from, to, color);
        }
    }

    private static void ExecuteCircle(VBPictureBox pictureBox, List<GraphicsArg> args,
        Antlr4.Runtime.ParserRuleContext context)
    {
        if (args.Count < 2 || args[0] is not CoordArg centerArg)
            throw new VBRunTimeException(context, VBStandardError.TypeMismatch,
                "Circle requires a centre coordinate and a radius");
        var center = Resolve(pictureBox, centerArg);
        var radius = NumberArg(args, 1, context);
        var color = args.Count > 2 && args[2] is ValueArg colorArg && !IsOmitted(colorArg.Value)
            ? ColorFromValue(colorArg.Value, pictureBox, context)
            : ForeColor(pictureBox);
        var start = args.Count > 3 && args[3] is ValueArg startArg && !IsOmitted(startArg.Value)
            ? ToDouble(startArg.Value, context)
            : 0;
        var end = args.Count > 4 && args[4] is ValueArg endArg && !IsOmitted(endArg.Value)
            ? ToDouble(endArg.Value, context)
            : Math.PI * 2;
        var aspect = args.Count > 5 && args[5] is ValueArg aspectArg && !IsOmitted(aspectArg.Value)
            ? ToDouble(aspectArg.Value, context)
            : 1;
        if (start < 0)
            start += Math.PI * 2;
        if (end <= start)
            end += Math.PI * 2;
        // VB6 fills a circle with FillColor when FillStyle is Solid.
        Color? fill = pictureBox.FillStyle == FillStyles.Solid
            ? ToAvaloniaColor(pictureBox.FillColor)
            : null;
        pictureBox.DrawCircle(center, radius, aspect, color, fill, start, end);
    }

    private static void ExecutePSet(VBPictureBox pictureBox, List<GraphicsArg> args,
        Antlr4.Runtime.ParserRuleContext context)
    {
        if (args.Count == 0 || args[0] is not CoordArg coordArg)
            throw new VBRunTimeException(context, VBStandardError.TypeMismatch,
                "PSet requires a coordinate pair");
        var point = Resolve(pictureBox, coordArg);
        var color = args.Count > 1 && args[1] is ValueArg colorArg && !IsOmitted(colorArg.Value)
            ? ColorFromValue(colorArg.Value, pictureBox, context)
            : ForeColor(pictureBox);
        pictureBox.DrawPoint(point, color);
    }

    private static double NumberArg(List<GraphicsArg> args, int index, Antlr4.Runtime.ParserRuleContext context)
    {
        if (index >= args.Count || args[index] is not ValueArg valueArg || IsOmitted(valueArg.Value))
            throw new VBRunTimeException(context, VBStandardError.InvalidProcedureCall, "Missing argument");
        return ToDouble(valueArg.Value, context);
    }

    private static bool IsOmitted(Vb6Value value) =>
        value.Type == Vb6Value.ValueType.EmptyVariant || value.IsNull;

    private static Point Resolve(VBPictureBox pictureBox, CoordArg coord) =>
        coord.Relative
            ? new Point(pictureBox.CurrentX + coord.X, pictureBox.CurrentY + coord.Y)
            : new Point(coord.X, coord.Y);

    private static Color ForeColor(VBPictureBox pictureBox)
    {
        var foreColor = AttachedProperties.GetForeColor(pictureBox);
        return ToAvaloniaColor(foreColor ?? VBColor.Black);
    }

    private static VBColor FillColor(VBPictureBox pictureBox) => pictureBox.FillColor;

    private static Color ColorFromValue(Vb6Value value, VBPictureBox pictureBox,
        Antlr4.Runtime.ParserRuleContext context)
    {
        if (value.Value is VBColor vbColor)
            return ToAvaloniaColor(vbColor);
        if (value.Value is int intValue)
            return ToAvaloniaColor(VBColor.FromOle(intValue));
        if (value.Value is long longValue)
            return ToAvaloniaColor(VBColor.FromOle((int)longValue));
        if (value.Value is double doubleValue)
            return ToAvaloniaColor(VBColor.FromOle((int)doubleValue));
        if (value.Value is float floatValue)
            return ToAvaloniaColor(VBColor.FromOle((int)floatValue));
        throw new VBRunTimeException(context, VBStandardError.TypeMismatch, "Colour must be a number");
    }

    // A VBColor as an Avalonia colour. System colours resolve through the
    // theme when an Application exists; headless (no Application) they
    // fall back the same way VBColor.ToBrush does.
    private static Color ToAvaloniaColor(VBColor color)
    {
        if (color.Type == VBColor.ColorType.Raw)
            return new Color(0xFF, color.R, color.G, color.B);
        if (color.ToBrush() is SolidColorBrush brush)
            return brush.Color;
        return Colors.Black;
    }

    private static double ToDouble(Vb6Value value, Antlr4.Runtime.ParserRuleContext context)
    {
        return value.Value switch
        {
            int i => i,
            long l => l,
            double d => d,
            float f => f,
            string s when double.TryParse(s, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed) => parsed,
            bool b => b ? -1 : 0,
            _ => throw new VBRunTimeException(context, VBStandardError.TypeMismatch, "Number expected"),
        };
    }
}
