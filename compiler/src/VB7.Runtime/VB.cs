using System.Globalization;
using System.Text;

namespace VB7;

/// <summary>VB6 array with an arbitrary lower bound (Dim a(1 To 5)).</summary>
public sealed class VBArray<T>
{
    private T[] _items;
    public int Lower { get; private set; }
    public int Upper => Lower + _items.Length - 1;
    public int Length => _items.Length;

    public VBArray(int lower, int upper)
    {
        Lower = lower;
        _items = upper < lower ? Array.Empty<T>() : new T[upper - lower + 1];
        for (var i = 0; i < _items.Length; i++)
            _items[i] = DefaultOf();
    }

    private static T DefaultOf() =>
        typeof(T) == typeof(string) ? (T)(object)"" : default!;

    public T this[int index]
    {
        get => _items[index - Lower];
        set => _items[index - Lower] = value;
    }

    public void ReDim(int lower, int upper, bool preserve)
    {
        var old = _items;
        var oldLower = Lower;
        Lower = lower;
        _items = upper < lower ? Array.Empty<T>() : new T[upper - lower + 1];
        for (var i = 0; i < _items.Length; i++)
            _items[i] = DefaultOf();
        if (!preserve) return;
        for (var i = 0; i < old.Length; i++)
        {
            var idx = oldLower + i;
            if (idx >= lower && idx <= upper)
                _items[idx - lower] = old[i];
        }
    }

    public static VBArray<object> FromParams(object[] items)
    {
        var a = new VBArray<object>(0, items.Length - 1);
        for (var i = 0; i < items.Length; i++) a[i] = items[i];
        return a;
    }
}

/// <summary>
/// VB6 built-in functions and conversion semantics. Generated C# calls
/// these wherever C# has no 1:1 equivalent. Semantics follow the
/// interpreter fork (the behavior spec): banker's rounding for
/// CInt/CLng/Round, VB6 zero date 1899-12-30, invariant formatting.
/// </summary>
public static class VB
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static Random _rnd = new();
    public static readonly DateTime ZeroDate = new(1899, 12, 30);

    // ---- conversions -------------------------------------------------
    public static double ToDouble(object? v) => v switch
    {
        null => 0,
        double d => d,
        float f => f,
        int i => i,
        long l => l,
        short s => s,
        byte b => b,
        bool bo => bo ? -1 : 0,
        DateTime dt => (dt - ZeroDate).TotalDays,
        string str => ParseNumber(str),
        _ => Convert.ToDouble(v, Inv),
    };

    private static double ParseNumber(string str)
    {
        str = str.Trim();
        if (str.Length == 0) return 0;
        if (double.TryParse(str, NumberStyles.Any, Inv, out var d)) return d;
        throw new InvalidCastException($"Type mismatch: '{str}' is not a number (VB6 error 13)");
    }

    public static short CInt(object? v) => checked((short)Math.Round(ToDouble(v), MidpointRounding.ToEven));
    public static int CLng(object? v) => checked((int)Math.Round(ToDouble(v), MidpointRounding.ToEven));
    public static double CDbl(object? v) => ToDouble(v);
    public static float CSng(object? v) => (float)ToDouble(v);
    public static byte CByte(object? v) => checked((byte)Math.Round(ToDouble(v), MidpointRounding.ToEven));

    public static bool CBool(object? v) => v switch
    {
        null => false,
        bool b => b,
        string s => bool.TryParse(s.Trim(), out var b) ? b : ToDouble(s) != 0,
        _ => ToDouble(v) != 0,
    };

    public static string CStr(object? v) => v switch
    {
        null => "",
        string s => s,
        bool b => b ? "True" : "False",
        DateTime dt => dt.TimeOfDay == TimeSpan.Zero
            ? dt.ToString("yyyy-MM-dd", Inv)
            : dt.ToString("yyyy-MM-dd HH:mm:ss", Inv),
        double d => FormatNumber(d),
        float f => FormatNumber(f),
        _ => Convert.ToString(v, Inv) ?? "",
    };

    internal static string FormatNumber(double d)
    {
        if (d == Math.Truncate(d) && Math.Abs(d) < 1e15)
            return ((long)d).ToString(Inv);
        return d.ToString("G15", Inv);
    }

    public static DateTime CDate(object? v) => v switch
    {
        DateTime dt => dt,
        string s => DateTime.Parse(s, Inv),
        _ => ZeroDate.AddDays(ToDouble(v)),
    };

    public static object CVar(object? v) => v ?? "";

    // ---- checks ------------------------------------------------------
    public static bool IsNumeric(object? v) => v switch
    {
        null => false,
        string s => double.TryParse(s.Trim(), NumberStyles.Any, Inv, out _),
        bool or DateTime => false,
        _ => v is byte or short or int or long or float or double or decimal,
    };

    public static bool IsDate(object? v) =>
        v is DateTime || (v is string s && DateTime.TryParse(s, Inv, DateTimeStyles.None, out _));
    public static bool IsNull(object? v) => v is null;
    public static bool IsEmpty(object? v) => v is null || (v is string s && s.Length == 0);
    public static bool IsArray(object? v) =>
        v != null && v.GetType().IsGenericType && v.GetType().GetGenericTypeDefinition() == typeof(VBArray<>);

    // ---- strings -----------------------------------------------------
    public static int Len(object? v) => v switch
    {
        null => 0,
        string s => s.Length,
        short => 2,
        int => 4,
        double => 8,
        bool => 2,
        _ => CStr(v).Length,
    };

    public static string Left(object? s, object? n)
    {
        var str = CStr(s); var count = Math.Max(0, CLng(n));
        return count >= str.Length ? str : str[..count];
    }

    public static string Right(object? s, object? n)
    {
        var str = CStr(s); var count = Math.Max(0, CLng(n));
        return count >= str.Length ? str : str[^count..];
    }

    public static string Mid(object? s, object? start, object? length = null)
    {
        var str = CStr(s);
        var from = Math.Max(1, CLng(start)) - 1;
        if (from >= str.Length) return "";
        var count = length is null ? str.Length - from : Math.Max(0, CLng(length));
        return str.Substring(from, Math.Min(count, str.Length - from));
    }

    public static string Trim(object? s) => CStr(s).Trim();
    public static string LTrim(object? s) => CStr(s).TrimStart();
    public static string RTrim(object? s) => CStr(s).TrimEnd();
    public static string UCase(object? s) => CStr(s).ToUpperInvariant();
    public static string LCase(object? s) => CStr(s).ToLowerInvariant();

    public static int InStr(params object?[] args)
    {
        int start = 1; string hay, needle;
        if (args.Length == 2) { hay = CStr(args[0]); needle = CStr(args[1]); }
        else { start = Math.Max(1, CLng(args[0])); hay = CStr(args[1]); needle = CStr(args[2]); }
        if (needle.Length == 0) return start <= hay.Length ? start : 0;
        var idx = hay.IndexOf(needle, Math.Min(start - 1, hay.Length), StringComparison.Ordinal);
        return idx < 0 ? 0 : idx + 1;
    }

    public static int InStrRev(object? hay, object? needle, object? start = null)
    {
        var h = CStr(hay); var n = CStr(needle);
        var from = start is null ? h.Length - 1 : Math.Min(CLng(start) - 1, h.Length - 1);
        if (from < 0) return 0;
        var idx = h.LastIndexOf(n, from, StringComparison.Ordinal);
        return idx < 0 ? 0 : idx + 1;
    }

    public static string Replace(object? s, object? find, object? repl, object? start = null, object? count = null)
    {
        var str = CStr(s); var f = CStr(find); var r = CStr(repl);
        if (f.Length == 0) return str;
        var from = start is null ? 0 : Math.Max(0, CLng(start) - 1);
        var max = count is null ? -1 : CLng(count);
        var sb = new StringBuilder(str[..Math.Min(from, str.Length)]);
        var i = from; var done = 0;
        while (i < str.Length)
        {
            if ((max < 0 || done < max) && i + f.Length <= str.Length &&
                string.CompareOrdinal(str, i, f, 0, f.Length) == 0)
            { sb.Append(r); i += f.Length; done++; }
            else sb.Append(str[i++]);
        }
        return sb.ToString();
    }

    public static VBArray<string> Split(object? s, object? delim = null, object? limit = null)
    {
        var str = CStr(s);
        var d = delim is null ? " " : CStr(delim);
        string[] parts;
        if (d.Length == 0) parts = new[] { str };
        else
        {
            parts = str.Split(new[] { d }, StringSplitOptions.None);
            var lim = limit is null ? -1 : CLng(limit);
            if (lim > 0 && parts.Length > lim)
                parts = parts.Take(lim - 1).Append(string.Join(d, parts.Skip(lim - 1))).ToArray();
        }
        var a = new VBArray<string>(0, parts.Length - 1);
        for (var i = 0; i < parts.Length; i++) a[i] = parts[i];
        return a;
    }

    public static string Join(object? arr, object? delim = null)
    {
        var d = delim is null ? " " : CStr(delim);
        if (arr is VBArray<string> sa)
            return string.Join(d, Enumerable.Range(sa.Lower, sa.Length).Select(i => sa[i]));
        if (arr is VBArray<object> oa)
            return string.Join(d, Enumerable.Range(oa.Lower, oa.Length).Select(i => CStr(oa[i])));
        return CStr(arr);
    }

    public static string Space(object? n) => new(' ', Math.Max(0, CLng(n)));
    public static string String(object? n, object? ch)
    {
        var c = ch is string s && s.Length > 0 ? s[0] : (char)CLng(ch);
        return new string(c, Math.Max(0, CLng(n)));
    }
    public static string Chr(object? n) => ((char)CLng(n)).ToString();
    public static int Asc(object? s) { var str = CStr(s); return str.Length == 0 ? 0 : str[0]; }
    public static string StrReverse(object? s) => new(CStr(s).Reverse().ToArray());

    public static double Val(object? v)
    {
        var s = CStr(v).TrimStart();
        var i = 0;
        if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
        var seenDot = false; var seenDigit = false;
        while (i < s.Length && (char.IsDigit(s[i]) || (!seenDot && s[i] == '.')))
        {
            if (s[i] == '.') seenDot = true; else seenDigit = true;
            i++;
        }
        if (!seenDigit) return 0;
        return double.TryParse(s[..i], NumberStyles.Any, Inv, out var d) ? d : 0;
    }

    public static string Str(object? v)
    {
        var d = ToDouble(v);
        return (d >= 0 ? " " : "") + FormatNumber(d);
    }

    // ---- math --------------------------------------------------------
    public static double Abs(object? v) => Math.Abs(ToDouble(v));
    public static double Int(object? v) => Math.Floor(ToDouble(v));
    public static double Fix(object? v) => Math.Truncate(ToDouble(v));
    public static double Sqr(object? v) => Math.Sqrt(ToDouble(v));
    public static double Round(object? v, object? places = null) =>
        Math.Round(ToDouble(v), places is null ? 0 : CLng(places), MidpointRounding.ToEven);
    public static double Sgn(object? v) => Math.Sign(ToDouble(v));
    public static double Sin(object? v) => Math.Sin(ToDouble(v));
    public static double Cos(object? v) => Math.Cos(ToDouble(v));
    public static double Tan(object? v) => Math.Tan(ToDouble(v));
    public static double Atn(object? v) => Math.Atan(ToDouble(v));
    public static double Exp(object? v) => Math.Exp(ToDouble(v));
    public static double Log(object? v) => Math.Log(ToDouble(v));

    public static double Rnd(object? v = null)
    {
        if (v is not null && ToDouble(v) < 0)
            _rnd = new Random((int)ToDouble(v));
        return _rnd.NextDouble();
    }

    public static void Randomize(object? seed = null) =>
        _rnd = seed is null ? new Random() : new Random(CLng(seed));

    public static double IDiv(object? a, object? b)
    {
        var divisor = Math.Truncate(ToDouble(b));
        if (divisor == 0) throw new DivideByZeroException("Division by zero (VB6 error 11)");
        return Math.Truncate(Math.Truncate(ToDouble(a)) / divisor);
    }

    public static double Mod(object? a, object? b)
    {
        var divisor = Math.Round(ToDouble(b), MidpointRounding.ToEven);
        if (divisor == 0) throw new DivideByZeroException("Division by zero (VB6 error 11)");
        return Math.Round(ToDouble(a), MidpointRounding.ToEven) % divisor;
    }

    public static object Add(object? a, object? b)
    {
        if (a is string && b is string) return (string)a + (string)b;
        if (a is DateTime || b is DateTime) return CDate(a).AddDays(ToDouble(b));
        return ToDouble(a) + ToDouble(b);
    }

    public static int Compare(object? a, object? b)
    {
        if (a is string || b is string)
            return string.CompareOrdinal(CStr(a), CStr(b));
        if (a is DateTime || b is DateTime)
            return CDate(a).CompareTo(CDate(b));
        return ToDouble(a).CompareTo(ToDouble(b));
    }

    // ---- date/time ---------------------------------------------------
    public static DateTime Now() => DateTime.Now;
    public static DateTime Date() => DateTime.Today;
    public static DateTime Time() => ZeroDate.Add(DateTime.Now.TimeOfDay);
    public static int Year(object? v) => CDate(v).Year;
    public static int Month(object? v) => CDate(v).Month;
    public static int Day(object? v) => CDate(v).Day;
    public static int Hour(object? v) => CDate(v).Hour;
    public static int Minute(object? v) => CDate(v).Minute;
    public static int Second(object? v) => CDate(v).Second;
    public static int Weekday(object? v) => (int)CDate(v).DayOfWeek + 1;
    public static DateTime DateSerial(object? y, object? m, object? d) =>
        new DateTime(CLng(y), 1, 1).AddMonths(CLng(m) - 1).AddDays(CLng(d) - 1);
    public static DateTime TimeSerial(object? h, object? m, object? s) =>
        ZeroDate.AddHours(CLng(h)).AddMinutes(CLng(m)).AddSeconds(CLng(s));

    public static DateTime DateAdd(object? interval, object? n, object? v)
    {
        var dt = CDate(v); var num = ToDouble(n);
        return CStr(interval).ToLowerInvariant() switch
        {
            "yyyy" => dt.AddYears((int)num),
            "q" => dt.AddMonths((int)num * 3),
            "m" => dt.AddMonths((int)num),
            "y" or "d" or "w" => dt.AddDays(num),
            "ww" => dt.AddDays(num * 7),
            "h" => dt.AddHours(num),
            "n" => dt.AddMinutes(num),
            "s" => dt.AddSeconds(num),
            _ => throw new ArgumentException($"Unknown interval '{interval}'"),
        };
    }

    public static long DateDiff(object? interval, object? a, object? b)
    {
        var d1 = CDate(a); var d2 = CDate(b); var span = d2 - d1;
        return CStr(interval).ToLowerInvariant() switch
        {
            "yyyy" => d2.Year - d1.Year,
            "q" => ((d2.Year - d1.Year) * 12 + d2.Month - d1.Month) / 3,
            "m" => (d2.Year - d1.Year) * 12 + d2.Month - d1.Month,
            "y" or "d" => (long)(d2.Date - d1.Date).TotalDays,
            "w" or "ww" => (long)(d2.Date - d1.Date).TotalDays / 7,
            "h" => (long)span.TotalHours,
            "n" => (long)span.TotalMinutes,
            "s" => (long)span.TotalSeconds,
            _ => throw new ArgumentException($"Unknown interval '{interval}'"),
        };
    }

    // ---- format (subset, same spirit as the interpreter) -------------
    public static string Format(object? v, object? fmt = null)
    {
        if (fmt is null) return CStr(v);
        var f = CStr(fmt);
        if (v is DateTime || IsDate(v) && f.Any(c => "ymdhns".Contains(char.ToLowerInvariant(c))) && !IsNumeric(v))
        {
            var cs = f.Replace("yyyy", "yyyy").Replace("yy", "yy")
                      .Replace("mm", "MM").Replace("m", "M")
                      .Replace("dd", "dd").Replace("d", "d")
                      .Replace("hh", "HH").Replace("nn", "mm").Replace("ss", "ss");
            try { return CDate(v).ToString(cs, Inv); } catch { return CStr(v); }
        }
        var d = ToDouble(v);
        return f switch
        {
            "0" => d.ToString("0", Inv),
            "0.00" => d.ToString("0.00", Inv),
            "#,##0" => d.ToString("#,##0", Inv),
            "#,##0.00" => d.ToString("#,##0.00", Inv),
            "0%" => (d * 100).ToString("0", Inv) + "%",
            "0.0%" => (d * 100).ToString("0.0", Inv) + "%",
            _ => d.ToString(f, Inv),
        };
    }

    // ---- conditionals --------------------------------------------------
    public static object IIf(object? cond, object? a, object? b) => CBool(cond) ? a! : b!;

    public static object Choose(object? index, params object?[] choices)
    {
        var i = CLng(index);
        return i >= 1 && i <= choices.Length ? choices[i - 1]! : null!;
    }

    public static object Switch(params object?[] pairs)
    {
        for (var i = 0; i + 1 < pairs.Length; i += 2)
            if (CBool(pairs[i])) return pairs[i + 1]!;
        return null!;
    }

    // ---- arrays --------------------------------------------------------
    public static int UBound<T>(VBArray<T> a, object? dim = null) => a.Upper;
    public static int LBound<T>(VBArray<T> a, object? dim = null) => a.Lower;
    public static int UBound<T>(VBArray2<T> a, object? dim = null) => dim is not null && CLng(dim) == 2 ? a.Upper2 : a.Upper1;
    public static int LBound<T>(VBArray2<T> a, object? dim = null) => dim is not null && CLng(dim) == 2 ? a.Lower2 : a.Lower1;
    public static int UBound(object? a, object? dim = null) =>
        a is Array arr ? arr.GetUpperBound(0) : throw new InvalidCastException("Not an array");
    public static int LBound(object? a, object? dim = null) =>
        a is Array arr ? arr.GetLowerBound(0) : throw new InvalidCastException("Not an array");

    public static VBArray<object> ArrayOf(params object?[] items) =>
        VBArray<object>.FromParams(items.Select(i => i ?? "").ToArray());

    // ---- console UI stubs ----------------------------------------------
    // Phase 1 is console-first: MsgBox prints, InputBox reads a line.
    // The WinForms phase replaces these with real dialogs.
    public static int MsgBox(object? prompt, object? buttons = null, object? title = null)
    {
        Console.WriteLine(CStr(prompt));
        return 1; // vbOK
    }

    public static string InputBox(object? prompt, object? title = null, object? def = null)
    {
        if (prompt is not null) Console.Write(CStr(prompt));
        return Console.ReadLine() ?? CStr(def);
    }

    public static void DebugPrint(params object?[] args) =>
        Console.WriteLine(string.Join(" ", args.Select(CStr)));
}

/// <summary>VB6 two-dimensional array with arbitrary lower bounds.</summary>
public sealed class VBArray2<T>
{
    private T[,] _items;
    public int Lower1 { get; private set; }
    public int Lower2 { get; private set; }
    public int Upper1 => Lower1 + _items.GetLength(0) - 1;
    public int Upper2 => Lower2 + _items.GetLength(1) - 1;

    public VBArray2(int lower1, int upper1, int lower2, int upper2)
    {
        Lower1 = lower1; Lower2 = lower2;
        _items = new T[Math.Max(0, upper1 - lower1 + 1), Math.Max(0, upper2 - lower2 + 1)];
        for (var i = 0; i < _items.GetLength(0); i++)
            for (var j = 0; j < _items.GetLength(1); j++)
                _items[i, j] = typeof(T) == typeof(string) ? (T)(object)"" : default!;
    }

    public T this[int i, int j]
    {
        get => _items[i - Lower1, j - Lower2];
        set => _items[i - Lower1, j - Lower2] = value;
    }

    public void ReDim(int lower1, int upper1, int lower2, int upper2, bool preserve)
    {
        var old = _items; var ol1 = Lower1; var ol2 = Lower2;
        Lower1 = lower1; Lower2 = lower2;
        _items = new T[Math.Max(0, upper1 - lower1 + 1), Math.Max(0, upper2 - lower2 + 1)];
        for (var i = 0; i < _items.GetLength(0); i++)
            for (var j = 0; j < _items.GetLength(1); j++)
                _items[i, j] = typeof(T) == typeof(string) ? (T)(object)"" : default!;
        if (!preserve) return;
        for (var i = 0; i < old.GetLength(0); i++)
            for (var j = 0; j < old.GetLength(1); j++)
            {
                var a = ol1 + i; var b = ol2 + j;
                if (a >= lower1 && a <= upper1 && b >= lower2 && b <= upper2)
                    _items[a - lower1, b - lower2] = old[i, j];
            }
    }
}
