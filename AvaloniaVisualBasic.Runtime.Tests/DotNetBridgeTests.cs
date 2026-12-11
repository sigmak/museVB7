using System.Net;
using System.Net.Sockets;
using System.Text;
using AvaloniaVisualBasic.Runtime.Interpreter;

namespace AvaloniaVisualBasic.Runtime.Tests;

// VB7 M4 phase 1: the DotNet bridge (Call / New / Invoke / JsonSerialize /
// JsonDeserialize / HttpGet). One test per bridge call; the HttpGet live
// call runs against a localhost TcpListener server (no external network),
// and the wrapper's error path is covered separately by
// HttpGet_ConnectionRefused_MapsToErr440.
public class DotNetBridgeTests : BaseVBTestFixture
{
    private readonly List<string> tempFiles = new();

    private string NewTempPath()
    {
        var path = Path.Combine(Path.GetTempPath(), "vb7test_" + Guid.NewGuid().ToString("N") + ".txt");
        tempFiles.Add(path);
        return path;
    }

    [TearDown]
    public void CleanupTempFiles()
    {
        foreach (var path in tempFiles)
        {
            try { File.Delete(path); } catch { /* already gone */ }
        }
        tempFiles.Clear();
    }

    private static string VbPath(string path) => "\"" + path.Replace("\\", "\\\\") + "\"";

    [Test]
    public async Task Call_FileWriteAndReadAllText_RoundTrips()
    {
        var path = NewTempPath();
        var code = $@"
            Call DotNet.Call(""System.IO.File"", ""WriteAllText"", {VbPath(path)}, ""hello bridge"")
            Dim text As String
            text = DotNet.Call(""System.IO.File"", ""ReadAllText"", {VbPath(path)})
            Debug.Print text
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("hello bridge") });
    }

    [Test]
    public async Task Call_StaticProperty_TickCount_DeclareReplacement()
    {
        // The plan §5.3 Declare replacement: GetTickCount maps to
        // DotNet.Call("System.Environment", "TickCount").
        var code = @"
            Dim ticks As Long
            ticks = DotNet.Call(""System.Environment"", ""TickCount"")
            Debug.Print ticks > 0
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(true) });
    }

    [Test]
    public async Task Call_MathAbs_OverloadSelection()
    {
        var code = @"
            Debug.Print DotNet.Call(""System.Math"", ""Abs"", -5)
            Debug.Print DotNet.Call(""System.Math"", ""Max"", 3.5#, 7.2#)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(5), new(7.2) });
    }

    [Test]
    public async Task Call_StringConcat_TwoArguments()
    {
        var code = @"
            Debug.Print DotNet.Call(""System.String"", ""Concat"", ""foo"", ""bar"")
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("foobar") });
    }

    [Test]
    public async Task Call_StringJoin_VbArrayAsParamsArray()
    {
        var code = @"
            Dim parts
            parts = Split(""a,b,c"", "","")
            Debug.Print DotNet.Call(""System.String"", ""Join"", ""-"", parts)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("a-b-c") });
    }

    [Test]
    public async Task NewAndInvoke_ListAddAndCount()
    {
        var code = @"
            Dim list As Object
            Set list = DotNet.New(""System.Collections.Generic.List`1[System.String]"")
            Call DotNet.Invoke(list, ""Add"", ""hello"")
            Call DotNet.Invoke(list, ""Add"", ""world"")
            Debug.Print DotNet.Invoke(list, ""Count"")
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(2) });
    }

    [Test]
    public async Task DirectMember_ListAddStatementAndCountProperty()
    {
        // The .NET object in a variable also answers direct member calls:
        // `list.Add "x"` as a statement and `list.Count` as a property get.
        var code = @"
            Dim list As Object
            Set list = DotNet.New(""System.Collections.Generic.List`1[System.String]"")
            list.Add ""hello""
            Debug.Print list.Count
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(1) });
    }

    [Test]
    public async Task DirectMember_PropertySet_Capacity()
    {
        var code = @"
            Dim list As Object
            Set list = DotNet.New(""System.Collections.Generic.List`1[System.String]"")
            list.Capacity = 10
            Debug.Print list.Capacity
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(10) });
    }

    [Test]
    public async Task New_StringBuilder_AppendAndToString()
    {
        var code = @"
            Dim sb As Object
            Set sb = DotNet.New(""System.Text.StringBuilder"")
            Call DotNet.Invoke(sb, ""Append"", ""hello"")
            Debug.Print DotNet.Invoke(sb, ""ToString"")
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("hello") });
    }

    [Test]
    public async Task JsonSerialize_List_ReturnsJsonArray()
    {
        var code = @"
            Dim list As Object
            Set list = DotNet.New(""System.Collections.Generic.List`1[System.String]"")
            Call DotNet.Invoke(list, ""Add"", ""hello"")
            Call DotNet.Invoke(list, ""Add"", ""world"")
            Dim json As String
            json = DotNet.JsonSerialize(list)
            Debug.Print json
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("[\"hello\",\"world\"]") });
    }

    [Test]
    public async Task JsonDeserialize_List_ReturnsVbArray()
    {
        var code = @"
            Dim arr
            arr = DotNet.JsonDeserialize(""[""""a"""",""""b""""]"", ""System.Collections.Generic.List`1[System.String]"")
            Debug.Print UBound(arr)
            Debug.Print arr(0)
            Debug.Print arr(1)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(1), new("a"), new("b") });
    }

    [Test]
    public async Task JsonDeserialize_String_ReturnsString()
    {
        var code = @"
            Dim s As String
            s = DotNet.JsonDeserialize(""""""hello"""""", ""System.String"")
            Debug.Print s
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("hello") });
    }

    [Test]
    public async Task HttpGet_LocalhostServer_ReturnsBody()
    {
        var (port, served) = StartLocalHttpServer("hello from vb7");
        var code = $@"
            Dim body As String
            body = DotNet.HttpGet(""http://127.0.0.1:{port}/hello"")
            Debug.Print body
        ";

        await Run(code);
        await served.WaitAsync(TimeSpan.FromSeconds(10));

        AssertDebugLog(new List<Vb6Value> { new("hello from vb7") });
    }

    [Test]
    public async Task HttpGet_ConnectionRefused_MapsToErr440()
    {
        // The wrapper's error path, with no network involved: nothing
        // listens on port 1, so the request fails inside the bridge and
        // surfaces as VB6 Err 440 (Automation error).
        var code = @"
            On Error Resume Next
            Dim body As String
            body = DotNet.HttpGet(""http://127.0.0.1:1/x"")
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(440) });
    }

    [Test]
    public async Task Call_MissingFile_MapsToErr53()
    {
        // A .NET exception thrown inside the invoked method (wrapped in
        // TargetInvocationException by reflection) is unwrapped and mapped
        // to the VB6 error number — FileNotFoundException becomes 53.
        var path = NewTempPath();
        var code = $@"
            On Error Resume Next
            Dim text As String
            text = DotNet.Call(""System.IO.File"", ""ReadAllText"", {VbPath(path)})
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(53) });
    }

    [Test]
    public async Task Call_DisallowedType_MapsToErr429()
    {
        // v0.1 allow-list: only System.* types. A type from another
        // namespace is rejected with error 429.
        var code = @"
            On Error Resume Next
            Dim x
            x = DotNet.Call(""AvaloniaVisualBasic.Runtime.Interpreter.VBError"", ""ToString"")
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(429) });
    }

    [Test]
    public async Task Call_UnknownMember_MapsToErr438()
    {
        var code = @"
            On Error Resume Next
            Dim x
            x = DotNet.Call(""System.Math"", ""NoSuchMember"")
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(438) });
    }

    // VB7 M6 phase 3: ref/out parameters. VB6 passes ByRef by default,
    // so a plain variable (or array element) in a ref/out slot is written
    // back after the call; an expression in that slot is discarded.
    [Test]
    public async Task Call_Int32TryParse_OutParam_WritesBack()
    {
        var code = @"
            Dim x As Integer
            Dim ok As Boolean
            ok = DotNet.Call(""System.Int32"", ""TryParse"", ""42"", x)
            Debug.Print ok
            Debug.Print x
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(true), new(42) });
    }

    [Test]
    public async Task Call_Int32TryParse_False_SetsOutParamToZero()
    {
        var code = @"
            Dim x As Integer
            x = 7
            Dim ok As Boolean
            ok = DotNet.Call(""System.Int32"", ""TryParse"", ""abc"", x)
            Debug.Print ok
            Debug.Print x
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(false), new(0) });
    }

    [Test]
    public async Task Call_InterlockedExchange_RefParam_PassesAndWritesBack()
    {
        // `ref` (unlike `out`): the incoming value is passed in — Exchange
        // returns the old value and stores the new one in x.
        var code = @"
            Dim x As Integer
            x = 5
            Dim old As Integer
            old = DotNet.Call(""System.Threading.Interlocked"", ""Exchange"", x, 99)
            Debug.Print old
            Debug.Print x
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(5), new(99) });
    }

    [Test]
    public async Task Call_TryParse_ArrayElement_WritesBack()
    {
        var code = @"
            Dim arr(0 To 1) As Integer
            Dim ok As Boolean
            ok = DotNet.Call(""System.Int32"", ""TryParse"", ""11"", arr(1))
            Debug.Print ok
            Debug.Print arr(1)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(true), new(11) });
    }

    [Test]
    public async Task Call_TryParse_LiteralOutArg_DiscardsUpdatedValue()
    {
        // No variable to write back to: the call still succeeds.
        var code = @"
            Dim ok As Boolean
            ok = DotNet.Call(""System.Int32"", ""TryParse"", ""33"", 0)
            Debug.Print ok
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(true) });
    }

    [Test]
    public async Task CallStatement_TryParse_WritesBack()
    {
        // The `Call DotNet.Call(...)` statement form also writes back.
        var code = @"
            Dim x As Integer
            Call DotNet.Call(""System.Int32"", ""TryParse"", ""7"", x)
            Debug.Print x
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(7) });
    }

    [Test]
    public async Task Invoke_DictionaryTryGetValue_OutParam_DirectMember()
    {
        // `dict.TryGetValue("k", v)` as an expression on the .NET object.
        var code = @"
            Dim dict As Object
            Set dict = DotNet.New(""System.Collections.Generic.Dictionary`2[System.String,System.Int32]"")
            dict.Add ""answer"", 42
            Dim v As Integer
            Dim found As Boolean
            found = dict.TryGetValue(""answer"", v)
            Debug.Print found
            Debug.Print v
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(true), new(42) });
    }

    [Test]
    public async Task Invoke_DictionaryTryGetValue_MissingKey_SetsOutParamToZero()
    {
        var code = @"
            Dim dict As Object
            Set dict = DotNet.New(""System.Collections.Generic.Dictionary`2[System.String,System.Int32]"")
            Dim v As Integer
            v = 9
            Dim found As Boolean
            found = DotNet.Invoke(dict, ""TryGetValue"", ""nope"", v)
            Debug.Print found
            Debug.Print v
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(false), new(0) });
    }

    // VB7 M6 phase 3: generic methods via DotNet.CallGeneric(type, member,
    // typeArgs, args...) — typeArgs is a comma-separated list of .NET
    // type names.
    [Test]
    public async Task CallGeneric_EnumerableToArray_ReturnsVbArray()
    {
        var code = @"
            Dim list As Object
            Set list = DotNet.New(""System.Collections.Generic.List`1[System.String]"")
            Call DotNet.Invoke(list, ""Add"", ""a"")
            Call DotNet.Invoke(list, ""Add"", ""b"")
            Dim arr
            arr = DotNet.CallGeneric(""System.Linq.Enumerable"", ""ToArray"", ""System.String"", list)
            Debug.Print UBound(arr)
            Debug.Print arr(0)
            Debug.Print arr(1)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(1), new("a"), new("b") });
    }

    [Test]
    public async Task CallGeneric_ArrayEmpty_ReturnsEmptyArray()
    {
        var code = @"
            Dim arr
            arr = DotNet.CallGeneric(""System.Array"", ""Empty"", ""System.String"")
            Debug.Print UBound(arr)
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(-1) });
    }

    [Test]
    public async Task CallGeneric_JsonDeserialize_ReturnsString()
    {
        var code = @"
            Dim s As String
            s = DotNet.CallGeneric(""System.Text.Json.JsonSerializer"", ""Deserialize"", ""System.String"", """"""hello"""""")
            Debug.Print s
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("hello") });
    }

    [Test]
    public async Task CallGeneric_WrongTypeArgCount_MapsToErr438()
    {
        // Enumerable.ToArray takes one type argument, not two.
        var code = @"
            On Error Resume Next
            Dim arr
            arr = DotNet.CallGeneric(""System.Linq.Enumerable"", ""ToArray"", ""System.String,System.Int32"", """")
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(438) });
    }

    [Test]
    public async Task CallGeneric_DisallowedTypeArg_MapsToErr429()
    {
        // The allow-list (System.* only) applies to type arguments too.
        var code = @"
            On Error Resume Next
            Dim arr
            arr = DotNet.CallGeneric(""System.Linq.Enumerable"", ""ToArray"", ""Avalonia.Controls.Button"", """")
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(429) });
    }

    // VB7 M6 phase 3: DotNet.HttpPost(url, body[, contentType[,
    // timeoutSeconds]]). The echo server below answers with "echo:" +
    // the request body, so no external network is involved.
    [Test]
    public async Task HttpPost_LocalhostEchoServer_ReturnsEcho()
    {
        var (port, served) = StartLocalHttpHandlerServer((body, contentType) => "echo:" + body);
        var code = $@"
            Dim reply As String
            reply = DotNet.HttpPost(""http://127.0.0.1:{port}/echo"", ""hello post"")
            Debug.Print reply
        ";

        await Run(code);
        await served.WaitAsync(TimeSpan.FromSeconds(10));

        AssertDebugLog(new List<Vb6Value> { new("echo:hello post") });
    }

    [Test]
    public async Task HttpPost_ContentType_IsSent()
    {
        var (port, served) = StartLocalHttpHandlerServer((body, contentType) => contentType);
        var code = $@"
            Dim reply As String
            reply = DotNet.HttpPost(""http://127.0.0.1:{port}/echo"", ""data"", ""application/json"")
            Debug.Print InStr(reply, ""application/json"") > 0
        ";

        await Run(code);
        await served.WaitAsync(TimeSpan.FromSeconds(10));

        AssertDebugLog(new List<Vb6Value> { new(true) });
    }

    [Test]
    public async Task HttpPost_ConnectionRefused_MapsToErr440()
    {
        var code = @"
            On Error Resume Next
            Dim reply As String
            reply = DotNet.HttpPost(""http://127.0.0.1:1/x"", ""body"")
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(440) });
    }

    // A minimal HTTP/1.1 server on a loopback port: accepts one request and
    // answers it with `body`. No external network is involved.
    private static (int Port, Task Served) StartLocalHttpServer(string body)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var served = Task.Run(async () =>
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                var requestBuffer = new byte[4096];
                await stream.ReadAsync(requestBuffer, 0, requestBuffer.Length);
                var responseBody = Encoding.UTF8.GetBytes(body);
                var header = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\n" +
                    $"Content-Length: {responseBody.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(header, 0, header.Length);
                await stream.WriteAsync(responseBody, 0, responseBody.Length);
                await stream.FlushAsync();
            }
            finally
            {
                listener.Stop();
            }
        });
        return (port, served);
    }

    // VB7 M6 phase 3: a loopback HTTP server that answers one request with
    // `respond(requestBody, contentType)`. Reads the full request first
    // (headers, then Content-Length bytes of body). No external network.
    private static (int Port, Task Served) StartLocalHttpHandlerServer(
        Func<string, string, string> respond)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var served = Task.Run(async () =>
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                var requestBytes = new List<byte>();
                var buffer = new byte[4096];
                int read;
                while ((read = await stream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    requestBytes.AddRange(buffer.Take(read));
                    var text = Encoding.ASCII.GetString(requestBytes.ToArray());
                    var headerEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    if (headerEnd < 0)
                        continue;
                    var headers = text.Substring(0, headerEnd);
                    var contentLength = 0;
                    var contentType = "";
                    foreach (var line in headers.Split(new[] { "\r\n" }, StringSplitOptions.None))
                    {
                        if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)
                            && int.TryParse(line.Substring("Content-Length:".Length).Trim(), out var len))
                            contentLength = len;
                        if (line.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase))
                            contentType = line.Substring("Content-Type:".Length).Trim();
                    }
                    var bodyStart = headerEnd + 4;
                    while (requestBytes.Count - bodyStart < contentLength)
                    {
                        read = await stream.ReadAsync(buffer, 0, buffer.Length);
                        if (read <= 0)
                            break;
                        requestBytes.AddRange(buffer.Take(read));
                    }
                    var bodyLength = Math.Min(contentLength, requestBytes.Count - bodyStart);
                    var body = Encoding.UTF8.GetString(requestBytes.ToArray(), bodyStart, bodyLength);
                    var responseBody = Encoding.UTF8.GetBytes(respond(body, contentType));
                    var header = Encoding.ASCII.GetBytes(
                        "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\n" +
                        $"Content-Length: {responseBody.Length}\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(header, 0, header.Length);
                    await stream.WriteAsync(responseBody, 0, responseBody.Length);
                    await stream.FlushAsync();
                    break;
                }
            }
            finally
            {
                listener.Stop();
            }
        });
        return (port, served);
    }
}
