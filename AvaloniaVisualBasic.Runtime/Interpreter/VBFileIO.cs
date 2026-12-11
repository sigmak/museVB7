using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Antlr4.Runtime;

namespace AvaloniaVisualBasic.Runtime.Interpreter;

// VB7 M2: VB6 sequential file I/O (Open / Print # / Write # / Input # /
// Line Input # / Close / EOF / FreeFile). One table of open files per
// interpreter run, like VB6's per-process file table.
//
// Deliberate limits, stated explicitly:
//  - Only For Input / Output / Append (text) are supported. Binary and
//    Random modes raise VB6 error 54 (Bad file mode). Put/Get/Seek/Lock
//    are not implemented.
//  - Print # zones are 14 columns wide, like VB6. Tab(n) positions are
//    1-based columns. Spc(n) writes n spaces.
//  - Input # parses VB6's comma-separated format: quoted strings may
//    contain commas; unquoted numbers/dates/booleans are parsed with the
//    invariant culture; a blank field reads as 0 / "" depending on the
//    target variable's type is NOT tracked here — Input returns strings
//    for quoted fields and numbers for unquoted numeric fields, and the
//    caller assigns them to variables (see Input handling in
//    StatementExecutor, which coerces by the target's declared type is
//    not available, so values keep the type read from the file).
//  - Files are text files (UTF-8). VB6's ANSI encoding is not reproduced.
public enum VBFileMode { Input, Output, Append }

public class VBFileIO
{
    public record OutputItem(Vb6Value Value, char SeparatorAfter, int? TabColumn);

    private class OpenFile
    {
        public required VBFileMode Mode { get; init; }
        public required StreamReader? Reader { get; init; }
        public required StreamWriter? Writer { get; init; }
        public int Column { get; set; }
        public bool AtEnd => Mode == VBFileMode.Input && Reader != null && Reader.EndOfStream;
    }

    private readonly Dictionary<int, OpenFile> openFiles = new();

    public bool IsOpen(int fileNumber) => openFiles.ContainsKey(fileNumber);

    public int FreeFile()
    {
        for (var i = 1; i <= 255; i++)
            if (!openFiles.ContainsKey(i))
                return i;
        throw new VBErrorRaisedException(67, "Too many files");
    }

    public void Open(int fileNumber, string path, VBFileMode mode, ParserRuleContext context)
    {
        if (fileNumber < 1 || fileNumber > 255)
            throw new VBRunTimeException(context, VBStandardError.BadFileNameOrNumber);
        if (openFiles.ContainsKey(fileNumber))
            throw new VBRunTimeException(context, VBStandardError.FileAlreadyOpen);
        try
        {
            switch (mode)
            {
                case VBFileMode.Input:
                {
                    var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    openFiles[fileNumber] = new OpenFile
                    {
                        Mode = mode,
                        Reader = new StreamReader(stream, Encoding.UTF8),
                        Writer = null
                    };
                    return;
                }
                case VBFileMode.Output:
                {
                    var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
                    openFiles[fileNumber] = new OpenFile
                    {
                        Mode = mode,
                        Reader = null,
                        Writer = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true }
                    };
                    return;
                }
                case VBFileMode.Append:
                {
                    var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.None);
                    openFiles[fileNumber] = new OpenFile
                    {
                        Mode = mode,
                        Reader = null,
                        Writer = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true }
                    };
                    return;
                }
                default:
                    throw new VBRunTimeException(context, VBStandardError.BadFileMode);
            }
        }
        catch (FileNotFoundException)
        {
            throw new VBRunTimeException(context, VBStandardError.FileNotFound);
        }
        catch (DirectoryNotFoundException)
        {
            throw new VBRunTimeException(context, VBStandardError.PathNotFound);
        }
        catch (UnauthorizedAccessException)
        {
            throw new VBRunTimeException(context, VBStandardError.PermissionDenied);
        }
        catch (IOException ex)
        {
            throw new VBRunTimeException(context, VBStandardError.DeviceIOError, ex.Message);
        }
    }

    public void Close(int fileNumber)
    {
        if (!openFiles.TryGetValue(fileNumber, out var file))
            throw new VBErrorRaisedException(52, "Bad file name or number");
        file.Reader?.Dispose();
        file.Writer?.Dispose();
        openFiles.Remove(fileNumber);
    }

    public void CloseAll()
    {
        foreach (var file in openFiles.Values)
        {
            file.Reader?.Dispose();
            file.Writer?.Dispose();
        }
        openFiles.Clear();
    }

    private OpenFile GetOpenFile(int fileNumber, ParserRuleContext context)
    {
        if (!openFiles.TryGetValue(fileNumber, out var file))
            throw new VBRunTimeException(context, VBStandardError.BadFileNameOrNumber);
        return file;
    }

    private static void RequireWriteMode(OpenFile file, ParserRuleContext context)
    {
        if (file.Mode is not (VBFileMode.Output or VBFileMode.Append))
            throw new VBRunTimeException(context, VBStandardError.BadFileMode);
    }

    private static void RequireReadMode(OpenFile file, ParserRuleContext context)
    {
        if (file.Mode != VBFileMode.Input)
            throw new VBRunTimeException(context, VBStandardError.BadFileMode);
    }

    public bool Eof(int fileNumber, ParserRuleContext context)
    {
        var file = GetOpenFile(fileNumber, context);
        RequireReadMode(file, context);
        return file.AtEnd;
    }

    // Context-free variant for the EOF() builtin (VB6BuiltIns has no parse
    // context to report); errors are raised as VBErrorRaisedException.
    public bool Eof(int fileNumber)
    {
        if (!openFiles.TryGetValue(fileNumber, out var file))
            throw new VBErrorRaisedException(52, "Bad file name or number");
        if (file.Mode != VBFileMode.Input)
            throw new VBErrorRaisedException(54, "Bad file mode");
        return file.AtEnd;
    }

    // Print #: values separated by ';' (no space) or ',' (next 14-column
    // zone); a trailing ';' or ',' suppresses the newline.
    public void Print(int fileNumber, List<OutputItem> items, ParserRuleContext context)
    {
        var file = GetOpenFile(fileNumber, context);
        RequireWriteMode(file, context);
        var writer = file.Writer ?? throw new VBRunTimeException(context, VBStandardError.BadFileMode);
        var line = new StringBuilder();
        var column = file.Column;
        foreach (var item in items)
        {
            if (item.TabColumn is { } tabColumn)
            {
                var spaces = Math.Max(0, tabColumn - 1 - column);
                line.Append(' ', spaces);
                column += spaces;
                continue;
            }
            var text = FormatForPrint(item.Value);
            line.Append(text);
            column += text.Length;
            if (item.SeparatorAfter == ',')
            {
                var nextZone = ((column + 13) / 14) * 14;
                var pad = nextZone - column;
                if (pad > 0)
                {
                    line.Append(' ', pad);
                    column += pad;
                }
            }
            // ';' adds nothing; end of list is handled below.
        }
        var lastSeparator = items.Count > 0 ? items[^1].SeparatorAfter : '\0';
        if (lastSeparator != ';' && lastSeparator != ',')
        {
            writer.WriteLine(line.ToString());
            file.Column = 0;
        }
        else
        {
            writer.Write(line.ToString());
            file.Column = column;
        }
    }

    // Write #: comma-separated values, strings double-quoted, dates
    // #...#, Booleans True/False, Null as #NULL#, always ends with newline.
    public void Write(int fileNumber, List<OutputItem> items, ParserRuleContext context)
    {
        var file = GetOpenFile(fileNumber, context);
        RequireWriteMode(file, context);
        var writer = file.Writer ?? throw new VBRunTimeException(context, VBStandardError.BadFileMode);
        var parts = new List<string>();
        foreach (var item in items)
        {
            if (item.TabColumn is { })
                continue; // Tab/Spc have no meaning in Write #
            parts.Add(FormatForWrite(item.Value));
        }
        writer.WriteLine(string.Join(",", parts));
        file.Column = 0;
    }

    public List<Vb6Value> Input(int fileNumber, int count, ParserRuleContext context)
    {
        var file = GetOpenFile(fileNumber, context);
        RequireReadMode(file, context);
        var reader = file.Reader ?? throw new VBRunTimeException(context, VBStandardError.BadFileMode);
        var values = new List<Vb6Value>();
        for (var i = 0; i < count; i++)
        {
            values.Add(ReadInputValue(reader, context));
        }
        return values;
    }

    public string LineInput(int fileNumber, ParserRuleContext context)
    {
        var file = GetOpenFile(fileNumber, context);
        RequireReadMode(file, context);
        var reader = file.Reader ?? throw new VBRunTimeException(context, VBStandardError.BadFileMode);
        var line = reader.ReadLine();
        if (line == null)
            throw new VBRunTimeException(context, VBStandardError.InputPastEndOfFile);
        return line;
    }

    private static Vb6Value ReadInputValue(StreamReader reader, ParserRuleContext context)
    {
        // Read one comma-separated field, honouring double quotes. Fields
        // may span lines only inside quotes (VB6 behaviour for Input #).
        var field = new StringBuilder();
        var quoted = false;
        var inQuotes = false;
        var started = false;
        while (true)
        {
            var ch = reader.Read();
            if (ch == -1)
            {
                if (!started && field.Length == 0)
                    throw new VBRunTimeException(context, VBStandardError.InputPastEndOfFile);
                break;
            }
            var c = (char)ch;
            if (!started)
            {
                started = true;
                if (c == '"')
                {
                    quoted = true;
                    inQuotes = true;
                    continue;
                }
                if (c == ',' || c == '\r' || c == '\n')
                {
                    // Empty field.
                    if (c == '\r' && reader.Peek() == '\n') reader.Read();
                    break;
                }
            }
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (reader.Peek() == '"')
                    {
                        reader.Read();
                        field.Append('"');
                    }
                    else
                    {
                        inQuotes = false;
                    }
                    continue;
                }
                field.Append(c);
                continue;
            }
            if (c == ',')
                break;
            if (c == '\r' || c == '\n')
            {
                if (c == '\r' && reader.Peek() == '\n') reader.Read();
                break;
            }
            field.Append(c);
        }

        var text = field.ToString();
        if (quoted)
            return new Vb6Value(text);
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
            return new Vb6Value("");
        if (string.Equals(trimmed, "#NULL#", StringComparison.OrdinalIgnoreCase))
            return Vb6Value.Null;
        if (string.Equals(trimmed, "True", StringComparison.OrdinalIgnoreCase))
            return new Vb6Value(true);
        if (string.Equals(trimmed, "False", StringComparison.OrdinalIgnoreCase))
            return new Vb6Value(false);
        if (trimmed.StartsWith('#') && trimmed.EndsWith('#') &&
            DateTime.TryParse(trimmed[1..^1], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return new Vb6Value(date);
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intValue))
            return new Vb6Value(intValue);
        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var doubleValue))
            return new Vb6Value(doubleValue);
        return new Vb6Value(trimmed);
    }

    private static string FormatForPrint(Vb6Value value)
    {
        if (value.IsNull)
            throw new Exception("Invalid use of Null");
        return value.Type switch
        {
            var t when t == Vb6Value.ValueType.String => (string)value.Value!,
            var t when t == Vb6Value.ValueType.Integer => ((int)value.Value!).ToString(CultureInfo.InvariantCulture),
            var t when t == Vb6Value.ValueType.Single => ((float)value.Value!).ToString(CultureInfo.InvariantCulture),
            var t when t == Vb6Value.ValueType.Double => ((double)value.Value!).ToString("G", CultureInfo.InvariantCulture),
            var t when t == Vb6Value.ValueType.Boolean => (bool)value.Value! ? "True" : "False",
            var t when t == Vb6Value.ValueType.Date => ((DateTime)value.Value!).ToString(CultureInfo.InvariantCulture),
            var t when t == Vb6Value.ValueType.EmptyVariant => "",
            _ => value.Value?.ToString() ?? ""
        };
    }

    private static string FormatForWrite(Vb6Value value)
    {
        if (value.IsNull) return "#NULL#";
        return value.Type switch
        {
            var t when t == Vb6Value.ValueType.String => "\"" + ((string)value.Value!).Replace("\"", "\"\"") + "\"",
            var t when t == Vb6Value.ValueType.Date => "#" + ((DateTime)value.Value!).ToString(CultureInfo.InvariantCulture) + "#",
            var t when t == Vb6Value.ValueType.Boolean => (bool)value.Value! ? "True" : "False",
            _ => FormatForPrint(value)
        };
    }
}
