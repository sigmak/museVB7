using System;
using System.Collections.Generic;

namespace AvaloniaVisualBasic.Runtime.Interpreter;

// VB7 M2: the VB6 Err object and the runtime-error state.
// Err state is shared by the whole interpreter run (like VB6, where Err is
// global), while the On Error handler itself is per-procedure and lives in
// StatementExecutor. Limitations, stated explicitly:
//  - Err.Source is set only by Err.Raise / Error with a source argument;
//    errors raised by the interpreter itself leave Source empty.
//  - Err.LastDllError is always 0 (no Win32 API calls in the interpreter).
public class VBErrorState
{
    public int Number { get; private set; }
    public string Description { get; private set; } = "";
    public string Source { get; private set; } = "";

    public void Set(int number, string description, string source = "")
    {
        Number = number;
        Description = description;
        Source = source;
    }

    public void Clear()
    {
        Number = 0;
        Description = "";
        Source = "";
    }
}

// The object behind the `Err` identifier in VB6 code. It is exposed to the
// interpreter as a CSharpProxyObject value, so `Err.Clear` / `Err.Raise`
// work through the existing member-procedure-call path, and `Err.Number` /
// `Err.Description` / `Err.Source` are answered in ExpressionExecutor.
public class VBErrObject : ICSharpProxy
{
    private readonly VBErrorState state;

    public VBErrObject(VBErrorState state)
    {
        this.state = state;
    }

    public VBErrorState State => state;

    public void Call(string method, List<Vb6Value> args)
    {
        switch (method.ToLowerInvariant())
        {
            case "clear":
                state.Clear();
                return;
            case "raise":
            {
                // Err.Raise number[, source[, description]]
                if (args.Count == 0)
                    throw new VBErrorRaisedException(5, "Invalid procedure call or argument", "");
                var number = ToInt(args[0]);
                var source = args.Count >= 2 ? ToString(args[1]) : "";
                var description = args.Count >= 3 ? ToString(args[2]) : VBErrorDescriptions.Lookup(number);
                throw new VBErrorRaisedException(number, description, source);
            }
            default:
                throw new VBErrorRaisedException(461, $"Method or data member not found (Err.{method})", "");
        }
    }

    private static int ToInt(Vb6Value v)
    {
        if (v.Value is int i) return i;
        if (v.Value is double d) return (int)d;
        if (v.Value is float f) return (int)f;
        if (v.Value is string s && int.TryParse(s, out var parsed)) return parsed;
        throw new VBErrorRaisedException(13, "Type mismatch", "");
    }

    private static string ToString(Vb6Value v) => v.Value?.ToString() ?? "";
}

// Human-readable descriptions for the error numbers VB6 code can raise
// with `Error n` / `Err.Raise n`. Only the common ones are listed; anything
// else falls back to a generic message (VB6 itself reports "Application-defined
// or object-defined error" for user-defined numbers).
public static class VBErrorDescriptions
{
    public static string Lookup(int number) => number switch
    {
        3 => "Return without GoSub",
        5 => "Invalid procedure call or argument",
        6 => "Overflow",
        7 => "Out of memory",
        9 => "Subscript out of range",
        10 => "This array is fixed or temporarily locked",
        11 => "Division by zero",
        13 => "Type mismatch",
        14 => "Out of string space",
        16 => "Expression too complex",
        17 => "Can't perform requested operation",
        18 => "User interrupt occurred",
        20 => "Resume without error",
        28 => "Out of stack space",
        35 => "Sub, Function, or Property not defined",
        47 => "Too many DLL application clients",
        48 => "Error in loading DLL",
        49 => "Bad DLL calling convention",
        51 => "Internal error",
        52 => "Bad file name or number",
        53 => "File not found",
        54 => "Bad file mode",
        55 => "File already open",
        57 => "Device I/O error",
        58 => "File already exists",
        59 => "Bad record length",
        61 => "Disk full",
        62 => "Input past end of file",
        63 => "Bad record number",
        67 => "Too many files",
        68 => "Device unavailable",
        70 => "Permission denied",
        71 => "Disk not ready",
        74 => "Can't rename with different drive",
        75 => "Path/File access error",
        76 => "Path not found",
        91 => "Object variable or With block variable not set",
        92 => "For loop not initialized",
        93 => "Invalid pattern string",
        94 => "Invalid use of Null",
        424 => "Object required",
        429 => "Object can't be created",
        438 => "Object doesn't support this property or method",
        440 => "Automation error",
        450 => "Wrong number of arguments or invalid property assignment",
        461 => "Method or data member not found",
        _ => number >= 513 ? "Application-defined or object-defined error" : $"Run-time error '{number}'",
    };
}
