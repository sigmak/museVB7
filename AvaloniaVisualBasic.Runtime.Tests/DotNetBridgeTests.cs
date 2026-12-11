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
}
