// VB7 M4 phase 1: the .NET bridge — VB6 code uses .NET through the
// `DotNet` builtin object (plan §5). No new VB6 keywords; the bridge is
// exposed exactly like the `Err` object: the identifier `DotNet` resolves
// to a DotNetBridgeProxy, and its members are Call / New / Invoke /
// JsonSerialize / JsonDeserialize / HttpGet / HttpPost / CallGeneric.
//
//   text = DotNet.Call("System.IO.File", "ReadAllText", "C:\temp\hello.txt")
//   Set list = DotNet.New("System.Collections.Generic.List`1[System.String]")
//   Call DotNet.Invoke(list, "Add", "hello")
//   json = DotNet.JsonSerialize(list)
//   body = DotNet.HttpGet("https://example.com/api/hello")
//
// VB7 M6 phase 3: `ref`/`out` parameters and generic methods.
//  - ref/out: no new syntax. VB6 passes ByRef by default, so a plain
//    variable (or array element) passed to a `ref`/`out` parameter is
//    written back after the call, exactly like a VB6 ByRef argument:
//      ok = DotNet.Call("System.Int32", "TryParse", "42", x)  ' ok=True, x=42
//    The interpreter evaluates bridge arguments with
//    EvaluateCallArgsDetailed (which records the variable location), the
//    bridge returns the updated values, and the executor writes them back.
//    An expression in a ref/out slot (no variable to update) is discarded
//    after the call, as in VB6. `out` parameters ignore the incoming value.
//  - generic methods: DotNet.CallGeneric(type, member, typeArgs, args...),
//    where typeArgs is a comma-separated list of .NET type names, e.g.
//      arr = DotNet.CallGeneric("System.Linq.Enumerable", "ToArray", "System.String", list)
//      s = DotNet.CallGeneric("System.Text.Json.JsonSerializer", "Deserialize", "System.String", json)
//    Type arguments use .NET syntax, like DotNet.New already does.
//  - HttpPost(url, body[, contentType[, timeoutSeconds]]): POST with a
//    string body, returns the response body; default content type is
//    "text/plain", default timeout 30s; errors map to Err 440 like HttpGet.
//
// Rules (plan §5.1/§5.3):
//  - Value conversion lives only here (Vb6Value <-> .NET): String<->string,
//    Long(Integer)<->long/int, Double<->double, array<->Array, Nothing<->null.
//  - Every .NET exception is converted here to a VBErrorRaisedException
//    (VB6 Err.Number / Err.Description); no raw .NET exception reaches VB
//    code. The On Error machinery (M2 phase 2) then handles it like any
//    other runtime error.
//  - Allow-list v0.1: only types under `System.*` (which covers the plan's
//    System.*, System.IO.*, System.Text.Json.* and System.Net.Http.*).
//    No arbitrary assembly loading; that is v0.2 (vb7.json References).
//  - Reflection lookups are cached in dictionaries (type cache, per-type
//    member cache).
//
// Deliberate v0.1 limits (see also BUILD-LOG.md):
//  - Overload selection scores by argument count and conversion cost; it
//    does not resolve ambiguous overloads (those raise error 450).
//  - Generic types must be named in .NET syntax, e.g.
//    "System.Collections.Generic.List`1[System.String]".
//  - `DotNet.Call` also answers a static *property* get with no arguments
//    (so `DotNet.Call("System.Environment", "TickCount")` — the Declare
//    replacement for GetTickCount — works); there is no static property
//    setter in v0.1.
//  - HttpGet/HttpPost are synchronous (blocking wrappers around HttpClient).
//  - A .NET `long` return value becomes a VB6 Integer when it fits in
//    Int32, otherwise a Double (this interpreter stores VB6 Long as
//    32-bit, as in M2).
//  - AOT/trimming (M7 phase 1): the bridge is reflection-by-name, so it
//    cannot be fully trim-safe. The lookup paths carry
//    [DynamicallyAccessedMembers] annotations where the type flow allows
//    it, and narrowly-scoped [UnconditionalSuppressMessage] where it
//    does not (each with its justification). Standalone ships an
//    ILLink.Descriptors.xml rooting the curated System.* types the
//    samples/tests use, so those survive trimming with all members.
//    A System.* type that is neither referenced by the app nor rooted
//    may be trimmed away under AOT; resolving it then raises the usual
//    VB6 Err 429 instead of crashing. JSON uses Utf8JsonWriter /
//    JsonDocument (no reflection) so it works under AOT.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace AvaloniaVisualBasic.Runtime.Interpreter;

// The object behind the `DotNet` identifier in VB6 code. It is exposed to
// the interpreter as a CSharpProxyObject value, like `Err` (VBErrObject),
// so `DotNet.Call(...)` works through the existing member-call paths in
// ExpressionExecutor (value) and StatementExecutor (`Call` statement).
// ICSharpProxy.Call is void, so statement-form calls discard the result;
// expression-form calls go through CallWithResult instead.
public class DotNetBridgeProxy : ICSharpProxy
{
    public static readonly DotNetBridgeProxy Instance = new();

    private DotNetBridgeProxy() { }

    public void Call(string method, List<Vb6Value> args)
    {
        // Discard the result: this is the `Call DotNet.X(...)` statement form.
        CallWithResult(method, args);
    }

    public Vb6Value CallWithResult(string method, List<Vb6Value> args) =>
        DotNetBridge.Dispatch(method, args);

    // VB7 M6 phase 3: the ref/out-capable form. The interpreter evaluates
    // bridge arguments with EvaluateCallArgsDetailed (recording the
    // variable location for plain variables / array elements) and applies
    // the returned write-backs to the caller's variables. WriteBacks are
    // indexed into the `args` list passed here.
    public (Vb6Value Result, List<(int Index, Vb6Value Value)> WriteBacks) CallWithDetailedArgs(
        string method, List<CallArg> args) =>
        DotNetBridge.DispatchDetailed(method, args);
}

// A .NET object created by `DotNet.New` (or returned by a bridge call),
// held in a VB6 variable (`Dim list As Object` / `Set list = ...`).
// Member calls on the variable go through the existing CSharpProxyObject
// paths: `list.Add "x"` as a statement (ICSharpProxy.Call), `list.Count`
// as an expression (property get), `list.Add("x")` as an expression
// (method call returning a value).
public class DotNetObjectProxy : ICSharpProxy
{
    public object Target { get; }

    public DotNetObjectProxy(object target)
    {
        Target = target;
    }

    public void Call(string method, List<Vb6Value> args)
    {
        // Discard the result: statement form.
        DotNetBridge.InvokeOn(Target, method, args);
    }

    public Vb6Value InvokeWithResult(string method, List<Vb6Value> args) =>
        DotNetBridge.InvokeOn(Target, method, args);

    // VB7 M6 phase 3: the ref/out-capable form (see DotNetBridgeProxy).
    public (Vb6Value Result, List<(int Index, Vb6Value Value)> WriteBacks) InvokeWithDetailedArgs(
        string method, List<CallArg> args) =>
        DotNetBridge.InvokeOnDetailed(Target, method, args);

    public Vb6Value GetProperty(string name) => DotNetBridge.GetPropertyOn(Target, name);

    public void SetProperty(string name, Vb6Value value) =>
        DotNetBridge.SetPropertyOn(Target, name, value);
}

public static class DotNetBridge
{
    // ---- Reflection caches ----

    private static readonly Dictionary<string, Type?> TypeCache = new(StringComparer.Ordinal);
    private static readonly Dictionary<(Type, string), MethodInfo[]> StaticMethodCache = new();
    private static readonly Dictionary<(Type, string), MethodInfo[]> InstanceMethodCache = new();
    // VB7 M6 phase 3: generic method definitions (IsGenericMethodDefinition),
    // kept apart from the non-generic caches above.
    private static readonly Dictionary<(Type, string), MethodInfo[]> GenericStaticMethodCache = new();
    private static readonly Dictionary<(Type, string), ConstructorInfo[]> ConstructorCache = new();

    // One bridge call whose ref/out write-backs the interpreter must apply
    // to the caller's variables. WriteBacks are indexed into the CallArg
    // list the call was made with.
    internal static void ApplyWriteBacks(ModuleExecutionContext context,
        List<CallArg> args, List<(int Index, Vb6Value Value)> writeBacks)
    {
        foreach (var (index, value) in writeBacks)
        {
            if (index < 0 || index >= args.Count)
                continue;
            var arg = args[index];
            if (arg.VariableLocation is { } location)
                context.State[location] = value;
            else if (arg.ArrayElement is { } element)
                element.Array.SetValue(element.Indices, value);
            // No target (a literal or any other expression): the updated
            // value is discarded, as in VB6 for a ByRef expression.
        }
    }

    // ---- Entry points (called from the proxies) ----

    internal static Vb6Value Dispatch(string method, List<Vb6Value> args)
    {
        try
        {
            return method.ToLowerInvariant() switch
            {
                "call" => Call(args),
                "new" => New(args),
                "invoke" => Invoke(args),
                "jsonserialize" => JsonSerialize(args),
                "jsondeserialize" => JsonDeserialize(args),
                "httpget" => HttpGet(args),
                "httppost" => HttpPost(args),
                "callgeneric" => CallGeneric(args),
                _ => throw new VBErrorRaisedException(461,
                    $"Method or data member not found (DotNet.{method})", "DotNet"),
            };
        }
        catch (VBErrorRaisedException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw MapError(ex);
        }
    }

    // VB7 M6 phase 3: the ref/out-capable dispatch. Only the method-call
    // members produce write-backs (Call / Invoke / CallGeneric); the rest
    // delegate to the value-based Dispatch with no write-backs.
    internal static (Vb6Value Result, List<(int Index, Vb6Value Value)> WriteBacks) DispatchDetailed(
        string method, List<CallArg> args)
    {
        try
        {
            return method.ToLowerInvariant() switch
            {
                "call" => CallDetailed(args),
                "invoke" => InvokeDetailed(args),
                "callgeneric" => CallGenericDetailed(args),
                _ => (Dispatch(method, args.Select(a => a.Value).ToList()),
                    new List<(int, Vb6Value)>()),
            };
        }
        catch (VBErrorRaisedException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw MapError(ex);
        }
    }

    // DotNet.Call("System.IO.File", "ReadAllText", path)
    // args: type name, member name, method arguments...
    private static Vb6Value Call(List<Vb6Value> args) =>
        CallDetailed(args.Select(CallArg.FromValue).ToList()).Result;

    // VB7 M6 phase 3: ref/out-capable static call. Write-back indices are
    // into the full `args` list (method arguments start at index 2).
    private static (Vb6Value Result, List<(int Index, Vb6Value Value)> WriteBacks) CallDetailed(
        List<CallArg> args)
    {
        if (args.Count < 2)
            throw new VBErrorRaisedException(450,
                "Wrong number of arguments (DotNet.Call needs a type name and a member name)", "DotNet");
        var type = ResolveType(RequireString(args[0].Value, "DotNet.Call type name"));
        var memberName = RequireString(args[1].Value, "DotNet.Call member name");
        var callArgs = args.Skip(2).ToList();

        var method = SelectMethod(StaticMethods(type, memberName), callArgs);
        if (method != null)
        {
            var (result, converted) = InvokeMethod(method, null, callArgs);
            return (FromDotNet(result), WriteBacksFor(method.GetParameters(), converted, offset: 2));
        }

        // No static method matched: a static property get with no arguments
        // (e.g. System.Environment.TickCount — the Declare replacement).
        if (callArgs.Count == 0)
        {
            var property = type.GetProperty(memberName,
                BindingFlags.Public | BindingFlags.Static | BindingFlags.IgnoreCase);
            if (property?.GetMethod != null)
                return (FromDotNet(property.GetValue(null)), new List<(int, Vb6Value)>());
        }
        throw new VBErrorRaisedException(438,
            $"Object doesn't support this property or method ({type.FullName}.{memberName})", "DotNet");
    }

    // VB7 M6 phase 3: DotNet.CallGeneric(type, member, typeArgs, args...)
    // calls a generic method. typeArgs is a comma-separated list of .NET
    // type names, e.g. "System.String" or
    // "System.String,System.Collections.Generic.List`1[System.Int32]".
    // The value-based entry (used by the proxies' value paths) discards
    // ref/out write-backs; the detailed entry returns them (offset 3).
    private static Vb6Value CallGeneric(List<Vb6Value> args) =>
        CallGenericDetailed(args.Select(CallArg.FromValue).ToList()).Result;

    private static (Vb6Value Result, List<(int Index, Vb6Value Value)> WriteBacks) CallGenericDetailed(
        List<CallArg> args)
    {
        if (args.Count < 3)
            throw new VBErrorRaisedException(450,
                "Wrong number of arguments (DotNet.CallGeneric needs a type name, a member name and type arguments)", "DotNet");
        var type = ResolveType(RequireString(args[0].Value, "DotNet.CallGeneric type name"));
        var memberName = RequireString(args[1].Value, "DotNet.CallGeneric member name");
        var typeArgs = ParseTypeArgs(RequireString(args[2].Value, "DotNet.CallGeneric type arguments"))
            .Select(ResolveType).ToArray();
        var callArgs = args.Skip(3).ToList();

        var method = SelectGenericMethod(GenericStaticMethods(type, memberName), typeArgs, callArgs);
        if (method == null)
            throw new VBErrorRaisedException(438,
                $"Object doesn't support this property or method ({type.FullName}.{memberName} with {typeArgs.Length} type argument(s))", "DotNet");
        var (result, converted) = InvokeMethod(method, null, callArgs);
        return (FromDotNet(result), WriteBacksFor(method.GetParameters(), converted, offset: 3));
    }

    // Splits a comma-separated type-argument list, ignoring commas inside
    // `[...]` (nested generic arguments, e.g. Dictionary`2[String,Int32]).
    internal static List<string> ParseTypeArgs(string typeArgs)
    {
        var result = new List<string>();
        var depth = 0;
        var current = new StringBuilder();
        foreach (var ch in typeArgs)
        {
            if (ch == '[')
                depth++;
            else if (ch == ']')
                depth--;
            if (ch == ',' && depth == 0)
            {
                result.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }
        var last = current.ToString().Trim();
        if (last.Length > 0)
            result.Add(last);
        return result;
    }

    // DotNet.New("System.Collections.Generic.List`1[System.String]", ctor args...)
    private static Vb6Value New(List<Vb6Value> args)
    {
        if (args.Count < 1)
            throw new VBErrorRaisedException(450,
                "Wrong number of arguments (DotNet.New needs a type name)", "DotNet");
        var type = ResolveType(RequireString(args[0], "DotNet.New type name"));
        if (type.IsAbstract || type.IsInterface)
            throw new VBErrorRaisedException(429,
                $"Object can't be created ({type.FullName} is abstract or an interface)", "DotNet");
        var ctorArgs = args.Skip(1).Select(CallArg.FromValue).ToList();
        var ctor = SelectConstructor(type, ctorArgs)
            ?? throw new VBErrorRaisedException(450,
                $"Wrong number of arguments or invalid property assignment (no constructor of {type.FullName} takes {ctorArgs.Count} argument(s))", "DotNet");
        var converted = ConvertArgs(ctorArgs, ctor.GetParameters());
        try
        {
            return FromDotNet(ctor.Invoke(converted));
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            throw MapError(ex.InnerException);
        }
    }

    // DotNet.Invoke(obj, "Add", "hello") — args: object, member name, args...
    private static Vb6Value Invoke(List<Vb6Value> args) =>
        InvokeDetailed(args.Select(CallArg.FromValue).ToList()).Result;

    // VB7 M6 phase 3: ref/out-capable instance call (write-back indices
    // into the full `args` list; method arguments start at index 2).
    private static (Vb6Value Result, List<(int Index, Vb6Value Value)> WriteBacks) InvokeDetailed(
        List<CallArg> args)
    {
        if (args.Count < 2)
            throw new VBErrorRaisedException(450,
                "Wrong number of arguments (DotNet.Invoke needs an object and a member name)", "DotNet");
        var target = RequireObject(args[0].Value, "DotNet.Invoke object");
        var memberName = RequireString(args[1].Value, "DotNet.Invoke member name");
        return InvokeOnDetailed(target, memberName, args.Skip(2).ToList(), offset: 2);
    }

    internal static Vb6Value InvokeOn(object target, string memberName, List<Vb6Value> args) =>
        InvokeOnDetailed(target, memberName, args.Select(CallArg.FromValue).ToList(), offset: 0).Result;

    [UnconditionalSuppressMessage("Trimming", "IL2072",
        Justification = "Target objects come from DotNet.New / bridge returns. Types rooted in Standalone's ILLink.Descriptors.xml keep all members; for a trimmed type the lookup simply finds no method and raises VB6 Err 438.")]
    internal static (Vb6Value Result, List<(int Index, Vb6Value Value)> WriteBacks) InvokeOnDetailed(
        object target, string memberName, List<CallArg> args, int offset = 0)
    {
        try
        {
            var type = target.GetType();
            var method = SelectMethod(InstanceMethods(type, memberName), args);
            if (method != null)
            {
                var (result, converted) = InvokeMethod(method, target, args);
                return (FromDotNet(result), WriteBacksFor(method.GetParameters(), converted, offset));
            }

            // No method matched: a property get with no arguments.
            if (args.Count == 0)
                return (GetPropertyOn(target, memberName), new List<(int, Vb6Value)>());

            throw new VBErrorRaisedException(438,
                $"Object doesn't support this property or method ({type.FullName}.{memberName})", "DotNet");
        }
        catch (VBErrorRaisedException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw MapError(ex);
        }
    }

    // Member read with no parentheses (`list.Count`): a property get,
    // falling back to a parameterless method call (`list.ToString`).
    internal static Vb6Value GetMember(object target, string name)
    {
        try
        {
            return GetPropertyOn(target, name);
        }
        catch (VBErrorRaisedException ex) when (ex.Number == 438)
        {
            return InvokeOn(target, name, new List<Vb6Value>());
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075",
        Justification = "Target objects come from DotNet.New / bridge returns. Types rooted in Standalone's ILLink.Descriptors.xml keep all members; for a trimmed type the lookup finds no property and raises VB6 Err 438.")]
    internal static Vb6Value GetPropertyOn(object target, string name)
    {
        try
        {
            var property = target.GetType().GetProperty(name,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)
                ?? throw new VBErrorRaisedException(438,
                    $"Object doesn't support this property or method ({target.GetType().FullName}.{name})", "DotNet");
            if (property.GetMethod == null)
                throw new VBErrorRaisedException(438,
                    $"Object doesn't support this property or method ({target.GetType().FullName}.{name} is write-only)", "DotNet");
            return FromDotNet(property.GetValue(target));
        }
        catch (VBErrorRaisedException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw MapError(ex);
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075",
        Justification = "Target objects come from DotNet.New / bridge returns. Types rooted in Standalone's ILLink.Descriptors.xml keep all members; for a trimmed type the lookup finds no property and raises VB6 Err 438.")]
    internal static void SetPropertyOn(object target, string name, Vb6Value value)
    {
        try
        {
            var property = target.GetType().GetProperty(name,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)
                ?? throw new VBErrorRaisedException(438,
                    $"Object doesn't support this property or method ({target.GetType().FullName}.{name})", "DotNet");
            if (property.SetMethod == null)
                throw new VBErrorRaisedException(438,
                    $"Object doesn't support this property or method ({target.GetType().FullName}.{name} is read-only)", "DotNet");
            property.SetValue(target, ConvertArg(value, property.PropertyType));
        }
        catch (VBErrorRaisedException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw MapError(ex);
        }
    }

    // DotNet.JsonSerialize(value)
    // VB7 M7 phase 1: written with Utf8JsonWriter instead of the
    // reflection-based JsonSerializer.Serialize, so it works under
    // NativeAOT trimming. Supported values: primitives, strings,
    // DateTime, arrays/collections and string-keyed dictionaries,
    // nested. An arbitrary .NET object's properties are no longer
    // serialized by reflection; that raises VB6 Err 440.
    private static Vb6Value JsonSerialize(List<Vb6Value> args)
    {
        if (args.Count != 1)
            throw new VBErrorRaisedException(450,
                "Wrong number of arguments (DotNet.JsonSerialize needs one value)", "DotNet");
        var obj = ToDotNet(args[0]);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            WriteJsonValue(writer, obj);
        return new Vb6Value(Encoding.UTF8.GetString(stream.ToArray()));
    }

    private static void WriteJsonValue(Utf8JsonWriter writer, object? obj)
    {
        switch (obj)
        {
            case null:
                writer.WriteNullValue();
                break;
            case string s:
                writer.WriteStringValue(s);
                break;
            case bool b:
                writer.WriteBooleanValue(b);
                break;
            case int i:
                writer.WriteNumberValue(i);
                break;
            case long l:
                writer.WriteNumberValue(l);
                break;
            case short s:
                writer.WriteNumberValue(s);
                break;
            case byte b:
                writer.WriteNumberValue(b);
                break;
            case float f:
                writer.WriteNumberValue(f);
                break;
            case double d:
                writer.WriteNumberValue(d);
                break;
            case decimal m:
                writer.WriteNumberValue(m);
                break;
            case DateTime dt:
                writer.WriteStringValue(dt);
                break;
            case char c:
                writer.WriteStringValue(c.ToString());
                break;
            case Enum e:
                writer.WriteNumberValue(Convert.ToInt32(e));
                break;
            case IDictionary dictionary:
                writer.WriteStartObject();
                foreach (DictionaryEntry entry in dictionary)
                {
                    writer.WritePropertyName(Convert.ToString(entry.Key,
                        System.Globalization.CultureInfo.InvariantCulture) ?? "");
                    WriteJsonValue(writer, entry.Value);
                }
                writer.WriteEndObject();
                break;
            case IEnumerable enumerable:
                writer.WriteStartArray();
                foreach (var item in enumerable)
                    WriteJsonValue(writer, item);
                writer.WriteEndArray();
                break;
            default:
                throw new VBErrorRaisedException(440,
                    $"Automation error (DotNet.JsonSerialize does not support {obj.GetType().FullName}; primitives, collections and dictionaries only)", "DotNet");
        }
    }

    // DotNet.JsonDeserialize(json, "System.Collections.Generic.List`1[System.String]")
    // VB7 M7 phase 1: parsed with JsonDocument (no reflection) so it
    // works under NativeAOT trimming. Supported target types: String,
    // Boolean, numeric types, DateTime, arrays and List<T>-style
    // collections of those (returned as a VB6 array, as before), and
    // Dictionary<string, T>. Other target types raise VB6 Err 429.
    private static Vb6Value JsonDeserialize(List<Vb6Value> args)
    {
        if (args.Count != 2)
            throw new VBErrorRaisedException(450,
                "Wrong number of arguments (DotNet.JsonDeserialize needs JSON text and a type name)", "DotNet");
        var json = RequireString(args[0], "DotNet.JsonDeserialize JSON text");
        var type = ResolveType(RequireString(args[1], "DotNet.JsonDeserialize type name"));
        using var document = JsonDocument.Parse(json);
        var obj = ReadJsonValue(document.RootElement, type);
        // A JSON array deserializes to a .NET collection (e.g.
        // List<string>); VB6 code expects a VB6 array for it, so convert
        // enumerables here. (FromDotNet keeps collections as objects.)
        if (obj is IEnumerable enumerable and not string)
            return DotNetEnumerableToVb(enumerable);
        return FromDotNet(obj);
    }

    private static object? ReadJsonValue(JsonElement element, Type type)
    {
        if (element.ValueKind == JsonValueKind.Null)
            return null;
        var underlying = Nullable.GetUnderlyingType(type);
        if (underlying != null)
            return ReadJsonValue(element, underlying);
        if (type == typeof(object))
            return ReadJsonUntyped(element);
        if (type == typeof(string))
            return element.ValueKind == JsonValueKind.String
                ? element.GetString()
                : element.GetRawText();
        if (type == typeof(bool))
            return element.GetBoolean();
        if (type == typeof(int))
            return element.GetInt32();
        if (type == typeof(long))
            return element.GetInt64();
        if (type == typeof(short))
            return element.GetInt16();
        if (type == typeof(byte))
            return element.GetByte();
        if (type == typeof(double))
            return element.GetDouble();
        if (type == typeof(float))
            return element.GetSingle();
        if (type == typeof(decimal))
            return element.GetDecimal();
        if (type == typeof(DateTime))
            return element.GetDateTime();
        if (type.IsArray && element.ValueKind == JsonValueKind.Array)
        {
            var elementType = type.GetElementType()!;
            var array = Array.CreateInstance(elementType, element.GetArrayLength());
            var i = 0;
            foreach (var item in element.EnumerateArray())
                array.SetValue(ReadJsonValue(item, elementType), i++);
            return array;
        }
        if (type.IsGenericType && element.ValueKind == JsonValueKind.Array)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(List<>) || definition == typeof(IList<>)
                || definition == typeof(ICollection<>) || definition == typeof(IEnumerable<>)
                || definition == typeof(IReadOnlyList<>) || definition == typeof(IReadOnlyCollection<>))
            {
                // The collection is converted to a VB6 array by the
                // caller, so a List<object?> of typed items is enough
                // (and avoids MakeGenericType under AOT).
                var elementType = type.GetGenericArguments()[0];
                var list = new List<object?>();
                foreach (var item in element.EnumerateArray())
                    list.Add(ReadJsonValue(item, elementType));
                return list;
            }
        }
        if (type.IsGenericType && element.ValueKind == JsonValueKind.Object
            && type.GetGenericTypeDefinition() == typeof(Dictionary<,>)
            && type.GetGenericArguments()[0] == typeof(string))
        {
            var valueType = type.GetGenericArguments()[1];
            var dictionary = new Dictionary<string, object?>();
            foreach (var property in element.EnumerateObject())
                dictionary[property.Name] = ReadJsonValue(property.Value, valueType);
            return dictionary;
        }
        throw new VBErrorRaisedException(429,
            $"Object can't be created (DotNet.JsonDeserialize does not support target type {type.FullName}; primitives, collections and Dictionary<string, T> only)", "DotNet");
    }

    private static object? ReadJsonUntyped(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Array => element.EnumerateArray().Select(ReadJsonUntyped).ToList(),
        JsonValueKind.Object => element.EnumerateObject()
            .ToDictionary(p => p.Name, p => ReadJsonUntyped(p.Value)),
        _ => null,
    };

    // DotNet.HttpGet(url[, timeoutSeconds]) — synchronous wrapper.
    private static Vb6Value HttpGet(List<Vb6Value> args)
    {
        if (args.Count is < 1 or > 2)
            throw new VBErrorRaisedException(450,
                "Wrong number of arguments (DotNet.HttpGet needs a URL)", "DotNet");
        var url = RequireString(args[0], "DotNet.HttpGet URL");
        var timeoutSeconds = args.Count == 2 ? Convert.ToInt32(ToDouble(args[1])) : 30;
        return DoHttp(url, timeoutSeconds, "HttpGet",
            client => client.GetStringAsync(url));
    }

    // VB7 M6 phase 3: DotNet.HttpPost(url, body[, contentType[,
    // timeoutSeconds]]) — POST with a string body, returns the response
    // body as a String. Default content type "text/plain", default
    // timeout 30s. Errors map to Err 440, like HttpGet.
    private static Vb6Value HttpPost(List<Vb6Value> args)
    {
        if (args.Count is < 2 or > 4)
            throw new VBErrorRaisedException(450,
                "Wrong number of arguments (DotNet.HttpPost needs a URL and a body)", "DotNet");
        var url = RequireString(args[0], "DotNet.HttpPost URL");
        var body = RequireString(args[1], "DotNet.HttpPost body");
        var contentType = args.Count >= 3 ? RequireString(args[2], "DotNet.HttpPost content type") : "text/plain";
        var timeoutSeconds = args.Count == 4 ? Convert.ToInt32(ToDouble(args[3])) : 30;
        return DoHttp(url, timeoutSeconds, "HttpPost", async client =>
        {
            using var content = new StringContent(body, Encoding.UTF8, contentType);
            using var response = await client.PostAsync(url, content);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        });
    }

    // Shared synchronous HTTP wrapper for HttpGet / HttpPost: one
    // HttpClient per call, timeout and request failures as Err 440.
    private static Vb6Value DoHttp(string url, int timeoutSeconds, string methodName,
        Func<HttpClient, Task<string>> send)
    {
        if (timeoutSeconds <= 0)
            throw new VBErrorRaisedException(5,
                $"Invalid procedure call or argument (DotNet.{methodName} timeout must be positive)", "DotNet");
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(timeoutSeconds) };
        try
        {
            var body = send(client).GetAwaiter().GetResult();
            return new Vb6Value(body);
        }
        catch (TaskCanceledException)
        {
            // HttpClient surfaces a timeout as a (Task)CanceledException.
            throw new VBErrorRaisedException(440,
                $"Automation error (DotNet.{methodName} timed out after {timeoutSeconds}s: {url})", "DotNet");
        }
        catch (HttpRequestException ex)
        {
            throw new VBErrorRaisedException(440,
                $"Automation error (DotNet.{methodName} failed: {ex.Message})", "DotNet");
        }
    }

    // ---- Type resolution + allow-list ----

    // The return value is annotated DynamicallyAccessedMemberTypes.All so
    // callers may reflect over the type's members. That is a promise the
    // root descriptor keeps for the curated System.* types; a type that
    // was trimmed away simply is not found here and raises Err 429.
    [UnconditionalSuppressMessage("Trimming", "IL2057",
        Justification = "Type names come from VB6 code (allow-list System.*). Types rooted in Standalone's ILLink.Descriptors.xml survive trimming; an unrooted trimmed type is not found and raises VB6 Err 429.")]
    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "Same as IL2057: scanning loaded assemblies for a System.* type name; a trimmed type is not found and raises VB6 Err 429.")]
    [UnconditionalSuppressMessage("Trimming", "IL2068",
        Justification = "The cached Type came from this same method; see IL2057 justification.")]
    [UnconditionalSuppressMessage("Trimming", "IL2073",
        Justification = "The Type came from Assembly.GetType for a System.* name; see IL2057 justification.")]
    [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
    internal static Type ResolveType(string typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName))
            throw new VBErrorRaisedException(429, "Object can't be created (empty type name)", "DotNet");
        if (!TypeCache.TryGetValue(typeName, out var type))
        {
            type = Type.GetType(typeName);
            if (type == null)
            {
                // Type.GetType only probes mscorlib and the calling
                // assembly; BCL types such as System.IO.File live in other
                // System.* assemblies, so scan the loaded assemblies.
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    type = assembly.GetType(typeName);
                    if (type != null)
                        break;
                }
            }
            TypeCache[typeName] = type;
        }
        if (type == null)
            throw new VBErrorRaisedException(429,
                $"Object can't be created (type not found: {typeName})", "DotNet");
        CheckAllowed(type);
        return type;
    }

    // v0.1 allow-list: only `System.*` types (plan §5.2 covers System.*,
    // System.IO.*, System.Text.Json.* and System.Net.Http.*). The check
    // walks generic arguments too, so List`1[Some.Other.Type] is rejected.
    private static void CheckAllowed(Type type)
    {
        if (type.IsGenericType)
        {
            foreach (var arg in type.GetGenericArguments())
                CheckAllowed(arg);
        }
        if (type.IsArray)
        {
            CheckAllowed(type.GetElementType()!);
            return;
        }
        var ns = type.Namespace ?? "";
        if (!ns.StartsWith("System.", StringComparison.Ordinal) && ns != "System")
            throw new VBErrorRaisedException(429,
                $"Object can't be created (type {type.FullName} is outside the v0.1 allow-list: only System.* types)", "DotNet");
    }

    // ---- Overload selection ----

    private static MethodInfo[] StaticMethods(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)] Type type, string name)
    {
        var key = (type, name.ToLowerInvariant());
        if (!StaticMethodCache.TryGetValue(key, out var methods))
        {
            methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)
                    && !m.IsGenericMethodDefinition)
                .ToArray();
            StaticMethodCache[key] = methods;
        }
        return methods;
    }

    private static MethodInfo[] InstanceMethods(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)] Type type, string name)
    {
        var key = (type, name.ToLowerInvariant());
        if (!InstanceMethodCache.TryGetValue(key, out var methods))
        {
            methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)
                    && !m.IsGenericMethodDefinition)
                .ToArray();
            InstanceMethodCache[key] = methods;
        }
        return methods;
    }

    // VB7 M6 phase 3: generic method *definitions* for CallGeneric.
    private static MethodInfo[] GenericStaticMethods(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)] Type type, string name)
    {
        var key = (type, name.ToLowerInvariant());
        if (!GenericStaticMethodCache.TryGetValue(key, out var methods))
        {
            methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)
                    && m.IsGenericMethodDefinition)
                .ToArray();
            GenericStaticMethodCache[key] = methods;
        }
        return methods;
    }

    // VB7 M6 phase 3: picks a generic method by closing each definition
    // whose arity matches the type-argument count, then scoring the closed
    // methods like any other overload. A definition whose type arguments
    // violate its constraints simply does not match.
    [UnconditionalSuppressMessage("Trimming", "IL2060",
        Justification = "Generic definitions come from types resolved by name (allow-list System.*) and rooted in Standalone's ILLink.Descriptors.xml (e.g. System.Linq.Enumerable). If an instantiation was trimmed, MakeGenericMethod/invoke fails and is mapped to a VB6 Err.")]
    [UnconditionalSuppressMessage("AOT", "IL3050",
        Justification = "Same as IL2060: rooted generic definitions with reference-type arguments use shared generic code under NativeAOT; a missing instantiation surfaces as a mapped VB6 Err, not a crash.")]
    private static MethodInfo? SelectGenericMethod(MethodInfo[] definitions, Type[] typeArgs, List<CallArg> args)
    {
        var constructed = new List<MethodInfo>();
        foreach (var definition in definitions)
        {
            if (definition.GetGenericArguments().Length != typeArgs.Length)
                continue;
            try
            {
                constructed.Add(definition.MakeGenericMethod(typeArgs));
            }
            catch (ArgumentException)
            {
                // Type arguments violate the definition's constraints.
            }
        }
        return SelectMethod(constructed.ToArray(), args);
    }

    // VB7 M6 phase 3: after a reflective call, the converted argument
    // array holds the updated values of `ref`/`out` parameters (reflection
    // writes them back into the array). `offset` is the index of the first
    // method argument in the caller's CallArg list (2 for Call/Invoke,
    // 3 for CallGeneric, 0 for a direct member call).
    private static List<(int Index, Vb6Value Value)> WriteBacksFor(
        ParameterInfo[] parameters, object?[] converted, int offset)
    {
        var writeBacks = new List<(int, Vb6Value)>();
        for (var i = 0; i < parameters.Length && i < converted.Length; i++)
        {
            if (parameters[i].ParameterType.IsByRef)
                writeBacks.Add((offset + i, FromDotNet(converted[i])));
        }
        return writeBacks;
    }

    // Picks the best overload by argument count, then by conversion cost
    // (exact type match beats numeric widening beats object). Ties on
    // conversion cost are broken the way C# does: a normal-form overload
    // beats an expanded `params` form, and fewer parameters beat more.
    // A genuine tie (identical cost and shape) raises error 450.
    // VB7 M6 phase 3: arguments are CallArgs so ref/out write-backs can
    // be traced to the caller's variables; only the Value is scored.
    private static MethodInfo? SelectMethod(MethodInfo[] candidates, List<CallArg> args)
    {
        MethodInfo? best = null;
        var bestCost = int.MaxValue;
        var bestTiebreak = int.MaxValue;
        var tied = false;
        foreach (var method in candidates)
        {
            if (!TryScore(method.GetParameters(), args, out var cost, out var tiebreak))
                continue;
            if (cost < bestCost || (cost == bestCost && tiebreak < bestTiebreak))
            {
                best = method;
                bestCost = cost;
                bestTiebreak = tiebreak;
                tied = false;
            }
            else if (cost == bestCost && tiebreak == bestTiebreak)
            {
                tied = true;
            }
        }
        if (tied)
            throw new VBErrorRaisedException(450,
                "Wrong number of arguments or invalid property assignment (ambiguous method overload)", "DotNet");
        return best;
    }

    private static ConstructorInfo? SelectConstructor(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type, List<CallArg> args)
    {
        var key = (type, ".ctor");
        if (!ConstructorCache.TryGetValue(key, out var ctors))
        {
            ctors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
            ConstructorCache[key] = ctors;
        }
        ConstructorInfo? best = null;
        var bestCost = int.MaxValue;
        var bestTiebreak = int.MaxValue;
        var tied = false;
        foreach (var ctor in ctors)
        {
            if (!TryScore(ctor.GetParameters(), args, out var cost, out var tiebreak))
                continue;
            if (cost < bestCost || (cost == bestCost && tiebreak < bestTiebreak))
            {
                best = ctor;
                bestCost = cost;
                bestTiebreak = tiebreak;
                tied = false;
            }
            else if (cost == bestCost && tiebreak == bestTiebreak)
            {
                tied = true;
            }
        }
        if (tied)
            throw new VBErrorRaisedException(450,
                "Wrong number of arguments or invalid property assignment (ambiguous constructor overload)", "DotNet");
        return best;
    }

    // Scores a parameter list against the call arguments. Handles a
    // trailing `params T[]` (extra arguments score against T) and trailing
    // optional parameters (a short call fills them with defaults). Returns
    // false when the arguments cannot be converted at all.
    // VB7 M6 phase 3: `ref`/`out` parameters are scored against their
    // element type. An `out` parameter needs no input value (cost 0);
    // a `ref` parameter scores its incoming value like a normal argument.
    private static bool TryScore(ParameterInfo[] parameters, List<CallArg> args, out int cost, out int tiebreak)
    {
        cost = 0;
        // Tie-break: an expanded `params` form loses to a normal form,
        // and fewer parameters lose to more.
        tiebreak = 0;
        var hasParamsArray = parameters.Length > 0
            && parameters[^1].GetCustomAttribute<ParamArrayAttribute>() != null;
        // Passing one VB6 array as the whole `params T[]` argument (as C#
        // allows) scores against the array type itself, not element-wise.
        var arrayPassedAsParams = hasParamsArray
            && args.Count == parameters.Length
            && args[^1].Value.Value is VBArray;
        var fixedCount = hasParamsArray && !arrayPassedAsParams ? parameters.Length - 1 : parameters.Length;
        if (args.Count < fixedCount)
        {
            // A short call is allowed only when every missing parameter
            // has a default value.
            for (var i = args.Count; i < fixedCount; i++)
            {
                if (!parameters[i].HasDefaultValue)
                    return false;
            }
        }
        else if (!hasParamsArray && args.Count > parameters.Length)
        {
            return false;
        }
        for (var i = 0; i < args.Count; i++)
        {
            Type target;
            if (i < fixedCount)
                target = parameters[i].ParameterType;
            else if (hasParamsArray && !arrayPassedAsParams)
                target = parameters[^1].ParameterType.GetElementType()!;
            else
                target = parameters[i].ParameterType;
            // An `out` parameter takes no input: always convertible.
            if (i < parameters.Length && IsOutParameter(parameters[i]))
                continue;
            var argCost = ConversionCost(args[i].Value, target);
            if (argCost >= 100)
                return false;
            cost += argCost;
        }
        if (hasParamsArray && !arrayPassedAsParams)
            tiebreak += 100;
        tiebreak += parameters.Length;
        return true;
    }

    // True for an `out` parameter: by-ref with IsOut set and IsIn unset.
    // (`ref` parameters are by-ref with both IsIn and IsOut set.)
    internal static bool IsOutParameter(ParameterInfo parameter) =>
        parameter.IsOut && !parameter.IsIn;

    private static object?[] ConvertArgs(List<CallArg> args, ParameterInfo[] parameters)
    {
        var hasParamsArray = parameters.Length > 0
            && parameters[^1].GetCustomAttribute<ParamArrayAttribute>() != null;
        var arrayPassedAsParams = hasParamsArray
            && args.Count == parameters.Length
            && args[^1].Value.Value is VBArray;
        var fixedCount = hasParamsArray && !arrayPassedAsParams ? parameters.Length - 1 : parameters.Length;
        var converted = new object?[parameters.Length];
        for (var i = 0; i < fixedCount; i++)
        {
            // VB7 M6 phase 3: an `out` parameter carries no input value —
            // pass its default so reflection has a slot to write into.
            converted[i] = i < args.Count
                ? IsOutParameter(parameters[i])
                    ? DefaultValue(parameters[i].ParameterType)
                    : ConvertArg(args[i].Value, parameters[i].ParameterType)
                : parameters[i].DefaultValue;
        }
        if (hasParamsArray && !arrayPassedAsParams)
        {
            var elementType = parameters[^1].ParameterType.GetElementType()!;
            var extra = args.Count - fixedCount;
            var array = Array.CreateInstance(elementType, Math.Max(0, extra));
            for (var i = 0; i < extra; i++)
                array.SetValue(ConvertArg(args[fixedCount + i].Value, elementType), i);
            converted[^1] = array;
        }
        return converted;
    }

    // The default value for a by-ref parameter slot: the default of the
    // element type (0 / false / null), used for `out` parameters.
    [UnconditionalSuppressMessage("Trimming", "IL2067",
        Justification = "The parameter type comes from a preserved method signature (rooted System.* types keep all members), so its default value can be created.")]
    [UnconditionalSuppressMessage("Trimming", "IL2072",
        Justification = "Same as IL2067: element type of a preserved by-ref parameter.")]
    private static object? DefaultValue(Type parameterType)
    {
        var elementType = parameterType.IsByRef ? parameterType.GetElementType()! : parameterType;
        return elementType.IsValueType ? Activator.CreateInstance(elementType) : null;
    }

    // Invokes a method and returns both its return value and the converted
    // argument array, so the caller can read back `ref`/`out` values
    // (reflection writes them into the array in place).
    private static (object? Result, object?[] Converted) InvokeMethod(
        MethodInfo method, object? target, List<CallArg> args)
    {
        var converted = ConvertArgs(args, method.GetParameters());
        try
        {
            return (method.Invoke(target, converted), converted);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            throw MapError(ex.InnerException);
        }
    }

    // ---- Value conversion (the single conversion point, plan §5.1) ----

    // Cost of converting a VB6 value to a .NET parameter type; >= 100
    // means "cannot convert".
    private static int ConversionCost(Vb6Value v, Type target)
    {
        // VB7 M6 phase 3: a `ref`/`out` parameter type is `T&`; score
        // against the element type T.
        if (target.IsByRef)
            target = target.GetElementType()!;
        if (v.Value is DotNetObjectProxy proxy)
            return target.IsInstanceOfType(proxy.Target) ? 0
                : target == typeof(object) ? 1 : 100;
        if (v.Type == Vb6Value.ValueType.Nothing || v.Type == Vb6Value.ValueType.Null
            || v.Type == Vb6Value.ValueType.EmptyVariant)
            return !target.IsValueType || Nullable.GetUnderlyingType(target) != null ? 0 : 100;
        if (target == typeof(object))
            return 1;
        if (v.Type == Vb6Value.ValueType.String)
        {
            if (target == typeof(string)) return 0;
            if (target == typeof(char) && ((string)v.Value!).Length == 1) return 1;
            if (target.IsEnum) return 2;
            if (IsNumeric(target) || target == typeof(DateTime) || target == typeof(bool)) return 2;
            return 100;
        }
        if (v.Type == Vb6Value.ValueType.Integer)
        {
            if (target == typeof(int)) return 0;
            if (target == typeof(long) || target == typeof(short) || target == typeof(byte)
                || target == typeof(float) || target == typeof(double) || target == typeof(decimal)) return 1;
            if (target == typeof(bool)) return 2;
            if (target.IsEnum) return 1;
            return 100;
        }
        if (v.Type == Vb6Value.ValueType.Single)
        {
            if (target == typeof(float)) return 0;
            if (IsNumeric(target)) return 1;
            return 100;
        }
        if (v.Type == Vb6Value.ValueType.Double)
        {
            if (target == typeof(double)) return 0;
            if (IsNumeric(target)) return 1;
            return 100;
        }
        if (v.Type == Vb6Value.ValueType.Boolean)
        {
            if (target == typeof(bool)) return 0;
            if (IsNumeric(target)) return 2;
            return 100;
        }
        if (v.Type == Vb6Value.ValueType.Date)
        {
            if (target == typeof(DateTime)) return 0;
            if (target == typeof(string)) return 2;
            return 100;
        }
        if (v.Value is VBArray arrayValue)
        {
            if (target.IsArray)
            {
                // The cost follows the elements: a VB6 string array
                // converts to string[] for free but to object[] at a cost,
                // so String.Join(string, string[]) beats
                // String.Join(string, object[]).
                var elementType = target.GetElementType()!;
                if (!arrayValue.IsDefined)
                    return 1;
                var elementCost = 0;
                for (var i = arrayValue.LowerBound(); i <= arrayValue.UpperBound(); i++)
                    elementCost = Math.Max(elementCost,
                        ConversionCost(arrayValue.GetValue(new[] { i }), elementType));
                return elementCost >= 100 ? 100 : elementCost;
            }
            if (target.IsGenericType && typeof(IEnumerable).IsAssignableFrom(target)) return 2;
            return 100;
        }
        return 100;
    }

    private static bool IsNumeric(Type t) => t == typeof(int) || t == typeof(long)
        || t == typeof(short) || t == typeof(byte) || t == typeof(sbyte)
        || t == typeof(uint) || t == typeof(ulong) || t == typeof(ushort)
        || t == typeof(float) || t == typeof(double) || t == typeof(decimal);

    internal static object? ToDotNet(Vb6Value v) => ToDotNet(v, null);

    private static object? ToDotNet(Vb6Value v, Type? targetHint)
    {
        if (v.Value is DotNetObjectProxy proxy)
            return proxy.Target;
        if (v.Type == Vb6Value.ValueType.Nothing || v.Type == Vb6Value.ValueType.Null
            || v.Type == Vb6Value.ValueType.EmptyVariant)
            return null;
        if (v.Value is VBArray array)
            return VbArrayToDotNet(array, targetHint);
        return v.Value switch
        {
            string s => s,
            int i => targetHint == typeof(long) ? (object)(long)i : i,
            float f => f,
            double d => d,
            bool b => b,
            DateTime dt => dt,
            _ => v.Value?.ToString(),
        };
    }

    private static object? VbArrayToDotNet(VBArray array, Type? targetHint)
    {
        if (!array.IsDefined)
            return null;
        var length = array.Length();
        var lower = array.LowerBound();
        Type elementType = typeof(object);
        if (targetHint != null)
        {
            if (targetHint.IsArray)
                elementType = targetHint.GetElementType()!;
            else if (targetHint.IsGenericType
                && targetHint.GetGenericArguments().Length == 1
                && typeof(IEnumerable).IsAssignableFrom(targetHint))
                elementType = targetHint.GetGenericArguments()[0];
        }
        var result = Array.CreateInstance(elementType, length);
        for (var i = 0; i < length; i++)
            result.SetValue(ConvertArg(array.GetValue(new[] { lower + i }), elementType), i);
        return result;
    }

    // Converts one VB6 argument to a .NET parameter value, following the
    // cost table above (so a scored overload always converts).
    internal static object? ConvertArg(Vb6Value v, Type target)
    {
        if (target.IsByRef)
            target = target.GetElementType()!;
        var underlying = Nullable.GetUnderlyingType(target);
        if (underlying != null)
            target = underlying;
        if (v.Value is DotNetObjectProxy proxy)
            return proxy.Target;
        if (v.Type == Vb6Value.ValueType.Nothing || v.Type == Vb6Value.ValueType.Null
            || v.Type == Vb6Value.ValueType.EmptyVariant)
            return null;
        if (v.Value is VBArray array)
        {
            if (target.IsArray || (target.IsGenericType && typeof(IEnumerable).IsAssignableFrom(target)))
                return VbArrayToDotNet(array, target);
            throw new VBErrorRaisedException(13, "Type mismatch (array cannot be converted)", "DotNet");
        }
        if (target == typeof(object))
            return ToDotNet(v);
        if (target.IsInstanceOfType(v.Value))
            return v.Value;
        if (target.IsEnum)
        {
            if (v.Type == Vb6Value.ValueType.String)
                return Enum.Parse(target, (string)v.Value!);
            return Enum.ToObject(target, Convert.ToInt64(ToDouble(v)));
        }
        if (target == typeof(string))
            return v.Type == Vb6Value.ValueType.String ? (string)v.Value! : v.Value?.ToString() ?? "";
        if (target == typeof(char))
            return ((string)v.Value!)[0];
        if (IsNumeric(target) || target == typeof(bool))
            return Convert.ChangeType(ToDotNetNumber(v), target, System.Globalization.CultureInfo.InvariantCulture);
        if (target == typeof(DateTime))
        {
            if (v.Type == Vb6Value.ValueType.Date)
                return (DateTime)v.Value!;
            if (v.Type == Vb6Value.ValueType.String)
                return DateTime.Parse((string)v.Value!, System.Globalization.CultureInfo.InvariantCulture);
            return DateTime.FromOADate(ToDouble(v));
        }
        throw new VBErrorRaisedException(13,
            $"Type mismatch (cannot convert VB6 {v.Type} to {target.FullName})", "DotNet");
    }

    private static object ToDotNetNumber(Vb6Value v)
    {
        if (v.Type == Vb6Value.ValueType.Integer) return (int)v.Value!;
        if (v.Type == Vb6Value.ValueType.Single) return (float)v.Value!;
        if (v.Type == Vb6Value.ValueType.Double) return (double)v.Value!;
        if (v.Type == Vb6Value.ValueType.Boolean) return (bool)v.Value! ? -1 : 0;
        if (v.Type == Vb6Value.ValueType.String
            && double.TryParse((string)v.Value!,
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d))
            return d;
        if (v.Type == Vb6Value.ValueType.Date) return ((DateTime)v.Value!).ToOADate();
        throw new VBErrorRaisedException(13, "Type mismatch (number expected)", "DotNet");
    }

    internal static double ToDouble(Vb6Value v)
    {
        if (v.Type == Vb6Value.ValueType.Integer) return (int)v.Value!;
        if (v.Type == Vb6Value.ValueType.Single) return (float)v.Value!;
        if (v.Type == Vb6Value.ValueType.Double) return (double)v.Value!;
        if (v.Type == Vb6Value.ValueType.Boolean) return (bool)v.Value! ? -1 : 0;
        if (v.Type == Vb6Value.ValueType.String
            && double.TryParse((string)v.Value!, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var d))
            return d;
        throw new VBErrorRaisedException(13, "Type mismatch (number expected)", "DotNet");
    }

    // Converts a .NET return value back to a VB6 value. Primitives map to
    // their VB6 counterparts; arrays and enumerables become 0-based VB6
    // arrays; any other object is wrapped in a DotNetObjectProxy so VB6
    // code can call its members through DotNet.Invoke (or directly).
    internal static Vb6Value FromDotNet(object? obj)
    {
        switch (obj)
        {
            case null:
                return Vb6Value.Nothing;
            case string s:
                return new Vb6Value(s);
            case bool b:
                return new Vb6Value(b);
            case int i:
                return new Vb6Value(i);
            case long l:
                // VB6 Long is 32-bit in this interpreter (M2); a wider
                // .NET long becomes a Double rather than overflowing.
                return l >= int.MinValue && l <= int.MaxValue
                    ? new Vb6Value((int)l)
                    : new Vb6Value((double)l);
            case short s:
                return new Vb6Value((int)s);
            case byte b:
                return new Vb6Value((int)b);
            case float f:
                return new Vb6Value(f);
            case double d:
                return new Vb6Value(d);
            case decimal m:
                return new Vb6Value((double)m);
            case DateTime dt:
                return new Vb6Value(dt);
            case char c:
                return new Vb6Value(c.ToString());
            case Enum e:
                return new Vb6Value(Convert.ToInt32(e));
            case Array array:
                return DotNetArrayToVb(array);
            case IEnumerable:
                // A .NET collection object (List<T>, Dictionary<,>, ...)
                // stays an object: VB6 code keeps calling its members
                // through DotNet.Invoke or directly. Only real .NET arrays
                // become VB6 arrays (see the Array case above), and
                // JsonDeserialize converts collections to VB6 arrays
                // explicitly (it is the JSON-array case).
                return new Vb6Value(new DotNetObjectProxy(obj));
            default:
                return new Vb6Value(new DotNetObjectProxy(obj));
        }
    }

    private static Vb6Value DotNetArrayToVb(Array array)
    {
        var items = new List<Vb6Value>();
        foreach (var item in array)
            items.Add(FromDotNet(item));
        return ToVbArray(items);
    }

    private static Vb6Value DotNetEnumerableToVb(IEnumerable enumerable)
    {
        var items = new List<Vb6Value>();
        foreach (var item in enumerable)
            items.Add(FromDotNet(item));
        return ToVbArray(items);
    }

    private static Vb6Value ToVbArray(List<Vb6Value> items)
    {
        var arrayType = new Vb6Value.ValueType(Vb6Value.ValueType.EmptyVariant, true);
        var value = new Vb6Value(arrayType,
            new List<(int, int)> { (0, items.Count - 1) });
        var array = (VBArray)value.Value!;
        for (var i = 0; i < items.Count; i++)
            array.SetValue(new[] { i }, items[i]);
        return value;
    }

    // ---- Argument helpers ----

    private static string RequireString(Vb6Value v, string what)
    {
        if (v.Type == Vb6Value.ValueType.String)
            return (string)v.Value!;
        throw new VBErrorRaisedException(13, $"Type mismatch ({what} must be a String)", "DotNet");
    }

    private static object RequireObject(Vb6Value v, string what)
    {
        if (v.Value is DotNetObjectProxy proxy)
            return proxy.Target;
        throw new VBErrorRaisedException(424, $"Object required ({what} is not a .NET object)", "DotNet");
    }

    // ---- .NET exception -> VB6 Err mapping (plan §5.1) ----

    internal static VBErrorRaisedException MapError(Exception ex)
    {
        if (ex is VBErrorRaisedException raised)
            return raised;
        if (ex is TargetInvocationException invocation && invocation.InnerException != null)
            return MapError(invocation.InnerException);
        var description = ex.Message;
        var number = ex switch
        {
            FileNotFoundException => 53,
            DirectoryNotFoundException => 76,
            UnauthorizedAccessException => 70,
            IOException => 57,
            HttpRequestException => 440,
            TaskCanceledException => 440,
            ArgumentException => 5,
            TypeLoadException => 429,
            MissingMethodException => 438,
            MissingMemberException => 438,
            AmbiguousMatchException => 450,
            InvalidOperationException => 5,
            NotSupportedException => 5,
            JsonException => 5,
            _ => 440,
        };
        if (number == 440)
            description = $"Automation error ({ex.GetType().Name}: {ex.Message})";
        return new VBErrorRaisedException(number, description, "DotNet");
    }
}
