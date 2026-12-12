using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace AvaloniaVisualBasic.Runtime.Utils;

/// <summary>
/// VB7 M7 phase 2: pure logic that lets the IDE keep the Standalone
/// NativeAOT trimmer root descriptor (ILLink.Descriptors.xml) in sync
/// with the System.* types a VB6 project reaches through the DotNet
/// bridge, so the user never edits that XML by hand.
///
/// Three pieces:
///  1. <see cref="ScanTypeNames"/> — find bridge type names in VB6
///     source text.
///  2. <see cref="MergeDescriptor"/> — add missing types to the
///     descriptor XML (preserve="all"), grouped by assembly.
///  3. <see cref="ResolveAssemblyName"/> — map a type name to the
///     assembly that defines it, by probing the trusted platform
///     assemblies of the running (non-trimmed) IDE process, with a
///     namespace-prefix table as fallback.
///
/// Scanner approach: comments are stripped (string-aware), line
/// continuations are joined, then DotNet.Call / DotNet.New /
/// DotNet.Invoke / DotNet.CallGeneric / DotNet.JsonDeserialize call
/// sites are located and their argument lists split at top-level
/// commas. Only string-literal type arguments are seen — a type name
/// built at runtime (variable, concatenation) cannot be found this
/// way and still raises Err 429 in the made exe if unrooted.
/// </summary>
public static class BridgeTrimRoots
{
    private static readonly Regex CallSiteRegex = new(
        @"\bDotNet\s*\.\s*(CallGeneric|Call|New|Invoke|JsonDeserialize)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TypeNameRegex = new(
        @"^System(\.[A-Za-z_][A-Za-z0-9_]*)+(\+\w+)*(`\d+)?$",
        RegexOptions.Compiled);

    // ------------------------------------------------------------------
    // 1. Scanning VB6 source
    // ------------------------------------------------------------------

    /// <summary>
    /// Returns the sorted, de-duplicated System.* type names a project
    /// reaches through the bridge. Generic names are expanded: both the
    /// generic definition (List`1) and every type argument are returned.
    /// </summary>
    public static IReadOnlyList<string> ScanTypeNames(IEnumerable<string> vb6Sources)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var source in vb6Sources)
        {
            if (string.IsNullOrEmpty(source))
                continue;
            var code = JoinLineContinuations(StripComments(source));
            foreach (Match match in CallSiteRegex.Matches(code))
            {
                var args = ParseArguments(code, match.Index + match.Length);
                if (args == null)
                    continue;
                var member = match.Groups[1].Value;
                if (member.Equals("CallGeneric", StringComparison.OrdinalIgnoreCase))
                {
                    AddStringLiteralType(found, args.ElementAtOrDefault(0));
                    // 3rd argument: comma-separated type-argument list.
                    var listLiteral = StringLiteralValue(args.ElementAtOrDefault(2));
                    if (listLiteral != null)
                        foreach (var name in SplitBracketAware(listLiteral))
                            AddExpanded(found, name);
                }
                else if (member.Equals("JsonDeserialize", StringComparison.OrdinalIgnoreCase))
                {
                    // DotNet.JsonDeserialize(json, "System....")
                    AddStringLiteralType(found, args.ElementAtOrDefault(1));
                }
                else
                {
                    // Call / New: 1st argument is the type name.
                    // Invoke: 1st argument is normally an object; a
                    // System.* string literal there is rooted anyway —
                    // harmless if it was really a string value.
                    AddStringLiteralType(found, args.ElementAtOrDefault(0));
                }
            }
        }
        return found.ToList();
    }

    private static void AddStringLiteralType(SortedSet<string> found, string? arg)
    {
        var literal = StringLiteralValue(arg);
        if (literal != null)
            AddExpanded(found, literal);
    }

    private static void AddExpanded(SortedSet<string> found, string typeName)
    {
        foreach (var name in ExpandTypeName(typeName))
            if (TypeNameRegex.IsMatch(name))
                found.Add(name);
    }

    /// <summary>
    /// Expands one bridge type name into the definition names that must
    /// be rooted: "System.Collections.Generic.List`1[System.String]"
    /// yields List`1 and System.String. Arrays yield their element
    /// type; an assembly qualifier ("Type, Assembly") is dropped.
    /// </summary>
    public static IEnumerable<string> ExpandTypeName(string typeName)
    {
        var name = typeName.Trim();
        if (name.Length == 0)
            yield break;

        // Drop an assembly qualifier outside any brackets.
        var depth = 0;
        for (var i = 0; i < name.Length; i++)
        {
            if (name[i] == '[') depth++;
            else if (name[i] == ']') depth--;
            else if (name[i] == ',' && depth == 0)
            {
                name = name[..i].Trim();
                break;
            }
        }

        var bracket = name.IndexOf('[');
        if (bracket < 0)
        {
            yield return name;
            yield break;
        }

        var definition = name[..bracket].Trim();
        var inner = name[(bracket + 1)..];
        if (inner.EndsWith("]", StringComparison.Ordinal))
            inner = inner[..^1];

        if (definition.Length > 0)
            yield return definition;
        if (inner.Trim().Length == 0)
            yield break; // array of the definition type
        foreach (var arg in SplitBracketAware(inner))
            foreach (var expanded in ExpandTypeName(arg))
                yield return expanded;
    }

    /// <summary>Splits on commas that are not inside [...] brackets.</summary>
    public static IEnumerable<string> SplitBracketAware(string text)
    {
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '[') depth++;
            else if (text[i] == ']') depth--;
            else if (text[i] == ',' && depth == 0)
            {
                yield return text[start..i].Trim();
                start = i + 1;
            }
        }
        yield return text[start..].Trim();
    }

    /// <summary>Strips VB6 comments (' to end of line, Rem lines), string-aware.</summary>
    internal static string StripComments(string source)
    {
        var sb = new StringBuilder(source.Length);
        var i = 0;
        var lineStart = true;
        while (i < source.Length)
        {
            var c = source[i];
            if (c == '"')
            {
                // Copy the whole string literal, honouring "" escapes.
                sb.Append(c);
                i++;
                while (i < source.Length)
                {
                    sb.Append(source[i]);
                    if (source[i] == '"')
                    {
                        if (i + 1 < source.Length && source[i + 1] == '"')
                        {
                            sb.Append('"');
                            i += 2;
                            continue;
                        }
                        i++;
                        break;
                    }
                    i++;
                }
                lineStart = false;
                continue;
            }
            if (c == '\'')
            {
                while (i < source.Length && source[i] != '\n')
                    i++;
                continue;
            }
            if (lineStart && (c == 'R' || c == 'r')
                && i + 3 < source.Length
                && source.AsSpan(i, 3).Equals("Rem", StringComparison.OrdinalIgnoreCase)
                && char.IsWhiteSpace(source[i + 3]))
            {
                while (i < source.Length && source[i] != '\n')
                    i++;
                continue;
            }
            sb.Append(c);
            if (c == '\n')
                lineStart = true;
            else if (!char.IsWhiteSpace(c))
                lineStart = false;
            i++;
        }
        return sb.ToString();
    }

    private static string JoinLineContinuations(string code) =>
        Regex.Replace(code, @"[ \t]_\r?\n", " ");

    /// <summary>
    /// Parses the argument list starting just after a DotNet.Xxx call
    /// site: either parenthesised "(a, b)" or statement form " a, b"
    /// up to end of line. Returns null when there is no argument list.
    /// </summary>
    private static List<string>? ParseArguments(string code, int pos)
    {
        while (pos < code.Length && (code[pos] == ' ' || code[pos] == '\t'))
            pos++;
        if (pos >= code.Length)
            return null;

        string argText;
        if (code[pos] == '(')
        {
            var depth = 0;
            var start = pos + 1;
            var i = pos;
            var inString = false;
            for (; i < code.Length; i++)
            {
                var c = code[i];
                if (inString)
                {
                    if (c == '"')
                    {
                        if (i + 1 < code.Length && code[i + 1] == '"') i++;
                        else inString = false;
                    }
                    continue;
                }
                if (c == '"') inString = true;
                else if (c == '(') depth++;
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0)
                        break;
                }
            }
            if (i >= code.Length)
                return null;
            argText = code[start..i];
        }
        else
        {
            var end = code.IndexOf('\n', pos);
            if (end < 0) end = code.Length;
            argText = code[pos..end];
            // Statement form ends at a ':' statement separator too.
            argText = CutAtTopLevelColon(argText);
        }

        return SplitArguments(argText);
    }

    private static string CutAtTopLevelColon(string text)
    {
        var inString = false;
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inString)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') i++;
                    else inString = false;
                }
                continue;
            }
            if (c == '"') inString = true;
            else if (c == '(' || c == '[') depth++;
            else if (c == ')' || c == ']') depth--;
            else if (c == ':' && depth == 0)
                return text[..i];
        }
        return text;
    }

    private static List<string> SplitArguments(string argText)
    {
        var args = new List<string>();
        var depth = 0;
        var inString = false;
        var start = 0;
        for (var i = 0; i < argText.Length; i++)
        {
            var c = argText[i];
            if (inString)
            {
                if (c == '"')
                {
                    if (i + 1 < argText.Length && argText[i + 1] == '"') i++;
                    else inString = false;
                }
                continue;
            }
            if (c == '"') inString = true;
            else if (c == '(' || c == '[') depth++;
            else if (c == ')' || c == ']') depth--;
            else if (c == ',' && depth == 0)
            {
                args.Add(argText[start..i].Trim());
                start = i + 1;
            }
        }
        var last = argText[start..].Trim();
        if (last.Length > 0 || args.Count > 0)
            args.Add(last);
        return args;
    }

    /// <summary>Value of a VB6 string-literal argument, or null if not a literal.</summary>
    internal static string? StringLiteralValue(string? arg)
    {
        if (arg == null)
            return null;
        var text = arg.Trim();
        if (text.Length < 2 || text[0] != '"' || text[^1] != '"')
            return null;
        return text[1..^1].Replace("\"\"", "\"");
    }

    // ------------------------------------------------------------------
    // 2. Descriptor merge
    // ------------------------------------------------------------------

    /// <summary>Descriptor form of a type name (nested types use '/').</summary>
    public static string ToDescriptorName(string typeName) => typeName.Replace('+', '/');

    /// <summary>Type fullnames already rooted in a descriptor document.</summary>
    public static HashSet<string> ParseRootedTypes(string descriptorXml)
    {
        var doc = XDocument.Parse(descriptorXml);
        return doc.Descendants("type")
            .Select(t => (string?)t.Attribute("fullname"))
            .Where(n => !string.IsNullOrEmpty(n))
            .Select(n => n!)
            .ToHashSet(StringComparer.Ordinal);
    }

    public sealed record MergeResult(
        string Xml,
        IReadOnlyList<string> Added,
        IReadOnlyList<string> Unresolved);

    /// <summary>
    /// Adds every type in <paramref name="typeNames"/> that is not
    /// already rooted to the descriptor, preserve="all", under the
    /// assembly <paramref name="assemblyResolver"/> reports. Types the
    /// resolver cannot place are returned in Unresolved and not added.
    /// When nothing is added the original XML is returned unchanged.
    /// </summary>
    public static MergeResult MergeDescriptor(
        string descriptorXml,
        IEnumerable<string> typeNames,
        Func<string, string?> assemblyResolver)
    {
        var doc = XDocument.Parse(descriptorXml, LoadOptions.PreserveWhitespace);
        var linker = doc.Root ?? throw new InvalidDataException("Descriptor has no root element.");
        var rooted = ParseRootedTypes(descriptorXml);

        var added = new List<string>();
        var unresolved = new List<string>();
        foreach (var typeName in typeNames)
        {
            var descriptorName = ToDescriptorName(typeName);
            if (rooted.Contains(descriptorName))
                continue;
            var assemblyName = assemblyResolver(typeName);
            if (string.IsNullOrEmpty(assemblyName))
            {
                unresolved.Add(typeName);
                continue;
            }
            var assembly = linker.Elements("assembly")
                .FirstOrDefault(a => (string?)a.Attribute("fullname") == assemblyName);
            if (assembly == null)
            {
                assembly = new XElement("assembly",
                    new XAttribute("fullname", assemblyName));
                linker.Add(new XText("\n  "), assembly, new XText("\n"));
            }
            var typeElement = new XElement("type",
                new XAttribute("fullname", descriptorName),
                new XAttribute("preserve", "all"));
            if (assembly.LastNode is XText trailing
                && string.IsNullOrWhiteSpace(trailing.Value))
            {
                trailing.Value = "\n    ";
                trailing.AddAfterSelf(typeElement, new XText("\n  "));
            }
            else
            {
                assembly.Add(new XText("\n    "), typeElement, new XText("\n  "));
            }
            rooted.Add(descriptorName);
            added.Add(typeName);
        }

        if (added.Count == 0)
            return new MergeResult(descriptorXml, added, unresolved);

        var xml = doc.Declaration != null
            ? doc.Declaration + "\n" + doc.ToString(SaveOptions.DisableFormatting)
            : doc.ToString(SaveOptions.DisableFormatting);
        if (!xml.EndsWith("\n", StringComparison.Ordinal))
            xml += "\n";
        return new MergeResult(xml, added, unresolved);
    }

    // ------------------------------------------------------------------
    // 3. Type name -> assembly
    // ------------------------------------------------------------------

    private static readonly Dictionary<string, string?> AssemblyCache = new(StringComparer.Ordinal);
    private static List<Assembly>? platformAssemblies;

    /// <summary>
    /// Assembly that defines a System.* type, found by probing the
    /// trusted platform assemblies of this (non-trimmed) process.
    /// Falls back to a namespace-prefix table when probing is
    /// unavailable or finds nothing; null when even that fails.
    /// </summary>
    public static string? ResolveAssemblyName(string typeName)
    {
        lock (AssemblyCache)
        {
            if (AssemblyCache.TryGetValue(typeName, out var cached))
                return cached;
            var resolved = ProbePlatformAssemblies(typeName) ?? FallbackAssemblyName(typeName);
            AssemblyCache[typeName] = resolved;
            return resolved;
        }
    }

    private static string? ProbePlatformAssemblies(string typeName)
    {
        try
        {
            platformAssemblies ??= LoadPlatformAssemblies();
            foreach (var assembly in platformAssemblies)
            {
                try
                {
                    var type = assembly.GetType(typeName, throwOnError: false);
                    if (type != null)
                        // The defining assembly, not a facade such as
                        // netstandard that merely forwards the type.
                        return type.Assembly.GetName().Name;
                }
                catch
                {
                    // A platform assembly that cannot be inspected
                    // simply does not define the type for our purposes.
                }
            }
        }
        catch
        {
            // Probing is best-effort; the fallback table decides.
        }
        return null;
    }

    private static List<Assembly> LoadPlatformAssemblies()
    {
        var assemblies = new List<Assembly>();
        var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
        if (string.IsNullOrEmpty(tpa))
            return assemblies;
        foreach (var path in tpa.Split(Path.PathSeparator))
        {
            var fileName = Path.GetFileName(path);
            if (!fileName.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
                && !fileName.Equals("netstandard.dll", StringComparison.OrdinalIgnoreCase)
                && !fileName.Equals("mscorlib.dll", StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                assemblies.Add(Assembly.LoadFrom(path));
            }
            catch
            {
                // Skip assemblies that fail to load in this process.
            }
        }
        return assemblies;
    }

    // Best-effort namespace -> assembly table, used only when probing
    // the platform assemblies is unavailable or inconclusive. Order
    // matters: longest matching prefix wins by checking in sequence.
    private static readonly (string Prefix, string Assembly)[] FallbackMap =
    [
        ("System.Net.Mail.", "System.Net.Mail"),
        ("System.Net.Http.", "System.Net.Http"),
        ("System.Net.Sockets.", "System.Net.Sockets"),
        ("System.Net.Security.", "System.Net.Security"),
        ("System.Net.", "System.Net.Primitives"),
        ("System.Text.Json.", "System.Text.Json"),
        ("System.Text.RegularExpressions.", "System.Text.RegularExpressions"),
        ("System.IO.Compression.", "System.IO.Compression"),
        ("System.IO.Pipes.", "System.IO.Pipes"),
        ("System.IO.", "System.IO.FileSystem"),
        ("System.Data.", "System.Data.Common"),
        ("System.Xml.", "System.Private.Xml"),
        ("System.Drawing.", "System.Drawing.Primitives"),
        ("System.Diagnostics.Process", "System.Diagnostics.Process"),
        ("System.Linq.", "System.Linq"),
        ("System.Collections.", "System.Collections"),
        ("System.Threading.Tasks.", "System.Threading.Tasks"),
        ("System.Threading.", "System.Threading"),
        ("System.Security.Cryptography.", "System.Security.Cryptography"),
        ("System.Globalization.", "System.Globalization"),
        ("System.Text.", "System.Text.Encoding.Extensions"),
    ];

    internal static string? FallbackAssemblyName(string typeName)
    {
        // Generic collections split across CoreLib / System.Collections.
        if (typeName.StartsWith("System.Collections.Generic.List`", StringComparison.Ordinal)
            || typeName.StartsWith("System.Collections.Generic.Dictionary`", StringComparison.Ordinal)
            || typeName.StartsWith("System.Collections.Generic.HashSet`", StringComparison.Ordinal)
            || typeName.StartsWith("System.Collections.Generic.Queue`", StringComparison.Ordinal))
            return "System.Private.CoreLib";
        foreach (var (prefix, assembly) in FallbackMap)
            if (typeName.StartsWith(prefix, StringComparison.Ordinal))
                return assembly;
        // Plain System.* core types live in CoreLib.
        if (typeName.StartsWith("System.", StringComparison.Ordinal)
            && typeName.Count(c => c == '.') == 1)
            return "System.Private.CoreLib";
        return null;
    }
}
