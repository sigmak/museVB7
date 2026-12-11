using System.Net;
using System.Net.Sockets;
using System.Text;
using Avalonia.Controls;
using AvaloniaVisualBasic.Runtime.BuiltinControls;
using AvaloniaVisualBasic.Runtime.Components;
using AvaloniaVisualBasic.Runtime.Interpreter;
using AvaloniaVisualBasic.Runtime.ProjectElements;
using AvaloniaVisualBasic.Runtime.Serialization;

namespace AvaloniaVisualBasic.Runtime.Tests;

// VB7 M5 v0.1: regression corpus (plan §8) — the 10 samples under
// examples/. Each sample is a real VB6 project (.vbp + .frm + .bas) that
// loads in the IDE; the tests below run the sample code itself (read from
// disk, not copied) through the interpreter harness.
//
// Headless coverage per sample:
//   1-9: the sample's .bas/.frm code runs here (form controls allocated
//   like VBLoader does; event Subs invoked with Call, as a user click
//   would). Only visual rendering and real user clicks are NOT covered.
//   7: HttpGet runs against a localhost TcpListener server, no internet.
//   10: Form.Show / Unload are not implemented in the interpreter yet
//   (Unload throws NotImplementedException), so only both forms'
//   deserialization and the Nav.bas state module are verified here;
//   the actual form switch needs a Windows run.
public class SampleCorpusTests : BaseVBTestFixture
{
    private readonly List<string> tempFiles = new();

    private string NewTempPath()
    {
        var path = Path.Combine(Path.GetTempPath(), "vb7sample_" + Guid.NewGuid().ToString("N") + ".txt");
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

    // The test assembly runs from bin/Release/net10.0; the repo root is a
    // few levels up. Walk up until the examples/ folder is found.
    private static string ExamplesDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "examples");
            if (Directory.Exists(Path.Combine(candidate, "01-Calculator")))
                return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("examples/ folder not found above " + AppContext.BaseDirectory);
    }

    private static string ReadSample(string relativePath) =>
        File.ReadAllText(Path.Combine(ExamplesDir(), relativePath));

    // The code section of a .frm file (everything after the design `End`).
    private static string FrmCode(string frmText) =>
        new VbFrmFormatDeserializer().Deserialize(frmText).Item2;

    private sealed class TestErrorSink : IDeserializeErrorSink
    {
        public List<string> Errors { get; } = new();
        public void LogError(string error) => Errors.Add(error);
    }

    private static FormDefinition DeserializeForm(string frmText, string[] expectedControls)
    {
        var project = new ProjectDefinition(VBProjectType.EXE, "Test");
        var sink = new TestErrorSink();
        var form = new FormDeserializer().Deserialize(project, frmText, sink);
        Assert.That(form, Is.Not.Null);
        Assert.That(sink.Errors, Is.Empty, string.Join("; ", sink.Errors));
        var names = form!.Components
            .Select(c => c.GetPropertyOrDefault(VBProperties.NameProperty))
            .ToList();
        foreach (var expected in expectedControls)
            Assert.That(names, Does.Contain(expected), $"missing control {expected} in {string.Join(", ", names)}");
        return form;
    }

    private static void DeserializeProject(string vbpText, string expectedName, int expectedFormCount)
    {
        var project = new ProjectDeserializer().Deserialize(vbpText, new TestErrorSink());
        Assert.That(project.Name, Is.EqualTo(expectedName));
        Assert.That(project.RelativeFormPaths, Has.Count.EqualTo(expectedFormCount));
    }

    private void Alloc(string name, Control control) =>
        context.AllocVariable(rootEnv, name, new Vb6Value(control));

    // ---- 1. Calculator ----

    [Test]
    public void Sample01_Calculator_Loads()
    {
        DeserializeProject(ReadSample("01-Calculator/Calculator.vbp"), "Calculator", 1);
        DeserializeForm(ReadSample("01-Calculator/Form1.frm"),
            new[] { "Form1", "txtDisplay", "cmdAdd", "cmdSub", "cmdMul", "cmdDiv", "cmdEquals", "cmdClear" });
    }

    [Test]
    public async Task Sample01_Calculator_AddAndDivideByZero()
    {
        var display = new VBTextBox();
        Alloc("txtDisplay", display);
        var code = FrmCode(ReadSample("01-Calculator/Form1.frm"))
            + ReadSample("01-Calculator/Calc.bas")
            + @"
            Debug.Print CStr(CalcAdd(2, 3))
            Debug.Print CStr(CalcDiv(7, 2))
            txtDisplay.Text = ""12""
            cmdAdd_Click
            txtDisplay.Text = ""3""
            cmdEquals_Click
            Debug.Print txtDisplay.Text
            txtDisplay.Text = ""10""
            cmdDiv_Click
            txtDisplay.Text = ""0""
            cmdEquals_Click
            Debug.Print txtDisplay.Text
            cmdClear_Click
            Debug.Print txtDisplay.Text
        ";
        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("5"), new("3.5"), new("15"), new("Error"), new("0") });
    }

    // ---- 2. Notepad ----

    [Test]
    public void Sample02_Notepad_Loads()
    {
        DeserializeProject(ReadSample("02-Notepad/Notepad.vbp"), "Notepad", 1);
        DeserializeForm(ReadSample("02-Notepad/Form1.frm"),
            new[] { "Form1", "txtMain", "cmdOpen", "cmdSave" });
    }

    [Test]
    public async Task Sample02_Notepad_SaveLoadRoundTrip()
    {
        var path = NewTempPath();
        var box = new VBTextBox();
        Alloc("txtMain", box);
        var code = ReadSample("02-Notepad/Notes.bas")
            + FrmCode(ReadSample("02-Notepad/Form1.frm"))
            + $@"
            CurrentFile = {VbPath(path)}
            txtMain.Text = ""line one"" & vbCrLf & ""line two""
            cmdSave_Click
            txtMain.Text = """"
            cmdOpen_Click
            Debug.Print txtMain.Text
        ";
        await Run(code);

        Assert.That(File.Exists(path), Is.True);
        Assert.That(File.ReadAllText(path).Replace("\r\n", "\n"), Is.EqualTo("line one\nline two\n"));
        AssertDebugLog(new List<Vb6Value> { new("line one\r\nline two") });
    }

    // ---- 3. To-do list ----

    [Test]
    public void Sample03_TodoList_Loads()
    {
        DeserializeProject(ReadSample("03-TodoList/TodoList.vbp"), "TodoList", 1);
        DeserializeForm(ReadSample("03-TodoList/Form1.frm"),
            new[] { "Form1", "txtNew", "lstTasks", "cmdAdd", "cmdRemove", "cmdClear" });
    }

    [Test]
    public async Task Sample03_TodoList_AddRemoveClear()
    {
        var box = new VBTextBox();
        var list = new VBListBox();
        Alloc("txtNew", box);
        Alloc("lstTasks", list);
        var code = FrmCode(ReadSample("03-TodoList/Form1.frm")) + @"
            txtNew.Text = ""buy milk""
            cmdAdd_Click
            txtNew.Text = ""walk dog""
            cmdAdd_Click
            txtNew.Text = """"
            cmdAdd_Click
            Debug.Print lstTasks.ListCount
            Debug.Print lstTasks.List(0)
            Debug.Print lstTasks.List(1)
            lstTasks.ListIndex = 0
            cmdRemove_Click
            Debug.Print lstTasks.ListCount
            Debug.Print lstTasks.List(0)
            cmdClear_Click
            Debug.Print lstTasks.ListCount
        ";
        await Run(code);

        AssertDebugLog(new List<Vb6Value>
            { new(2), new("buy milk"), new("walk dog"), new(1), new("walk dog"), new(0) });
    }

    // ---- 4. Clock ----

    [Test]
    public void Sample04_Clock_Loads()
    {
        DeserializeProject(ReadSample("04-Clock/Clock.vbp"), "Clock", 1);
        DeserializeForm(ReadSample("04-Clock/Form1.frm"),
            new[] { "Form1", "lblTime", "lblDate", "Timer1" });
    }

    [Test]
    public async Task Sample04_Clock_TimerTickUpdatesLabels()
    {
        var timeLabel = new VBLabel();
        var dateLabel = new VBLabel();
        var timer = new VBTimer();
        Alloc("lblTime", timeLabel);
        Alloc("lblDate", dateLabel);
        Alloc("Timer1", timer);
        var code = FrmCode(ReadSample("04-Clock/Form1.frm")) + @"
            Form_Load
            Debug.Print Timer1.Interval
            Debug.Print lblTime.Caption
            Debug.Print lblDate.Caption
            Timer1_Timer
            Debug.Print lblTime.Caption
        ";
        await Run(code);

        Assert.That(debug[0], Is.EqualTo(new Vb6Value(1000)));
        Assert.That(debug[1].Value as string, Does.Match(@"^\d{2}:\d{2}:\d{2}$"));
        Assert.That(debug[2].Value as string, Does.Match(@"^\d{4}-\d{2}-\d{2}$"));
        Assert.That(debug[3].Value as string, Does.Match(@"^\d{2}:\d{2}:\d{2}$"));
    }

    // ---- 5. File copy via DotNet bridge ----

    [Test]
    public void Sample05_FileCopy_Loads()
    {
        DeserializeProject(ReadSample("05-FileCopy/FileCopy.vbp"), "FileCopy", 1);
        DeserializeForm(ReadSample("05-FileCopy/Form1.frm"),
            new[] { "Form1", "txtSource", "txtDest", "cmdCopy", "lblStatus" });
    }

    [Test]
    public async Task Sample05_FileCopy_CopiesAndReportsMissingSource()
    {
        var src = NewTempPath();
        var dst = NewTempPath();
        File.Delete(dst);
        File.WriteAllText(src, "copy me");
        var missing = NewTempPath();
        File.Delete(missing);
        var srcBox = new VBTextBox();
        var dstBox = new VBTextBox();
        var status = new VBLabel();
        Alloc("txtSource", srcBox);
        Alloc("txtDest", dstBox);
        Alloc("lblStatus", status);
        var code = FrmCode(ReadSample("05-FileCopy/Form1.frm"))
            + ReadSample("05-FileCopy/FileTools.bas")
            + $@"
            Debug.Print FileExistsVB({VbPath(src)})
            txtSource.Text = {VbPath(src)}
            txtDest.Text = {VbPath(dst)}
            cmdCopy_Click
            Debug.Print lblStatus.Caption
            Debug.Print ReadFileVB({VbPath(dst)})
            txtSource.Text = {VbPath(missing)}
            txtDest.Text = {VbPath(dst)}
            cmdCopy_Click
            Debug.Print lblStatus.Caption
        ";
        await Run(code);

        Assert.That(File.ReadAllText(dst), Is.EqualTo("copy me"));
        Assert.That(debug[0], Is.EqualTo(new Vb6Value(true)));
        Assert.That(debug[1], Is.EqualTo(new Vb6Value("Copied.")));
        Assert.That(debug[2], Is.EqualTo(new Vb6Value("copy me")));
        Assert.That((debug[3].Value as string)!, Does.StartWith("Error 53"));
    }

    // ---- 6. JSON ----

    [Test]
    public void Sample06_JsonReader_Loads()
    {
        DeserializeProject(ReadSample("06-JsonReader/JsonReader.vbp"), "JsonReader", 1);
        DeserializeForm(ReadSample("06-JsonReader/Form1.frm"),
            new[] { "Form1", "txtJson", "cmdLoad", "lblFirst", "lblCount" });
    }

    [Test]
    public async Task Sample06_JsonReader_SerializeDeserializeAndFile()
    {
        var jsonPath = NewTempPath();
        File.WriteAllText(jsonPath, "[\"Dave\",\"Erin\"]");
        var jsonBox = new VBTextBox();
        var first = new VBLabel();
        var count = new VBLabel();
        Alloc("txtJson", jsonBox);
        Alloc("lblFirst", first);
        Alloc("lblCount", count);
        var code = FrmCode(ReadSample("06-JsonReader/Form1.frm"))
            + ReadSample("06-JsonReader/JsonTools.bas")
            + $@"
            cmdLoad_Click
            Debug.Print txtJson.Text
            Debug.Print lblFirst.Caption
            Debug.Print lblCount.Caption
            Dim fromFile As String
            fromFile = DotNet.Call(""System.IO.File"", ""ReadAllText"", {VbPath(jsonPath)})
            Debug.Print JsonFirstName(fromFile)
            Debug.Print JsonCount(fromFile)
        ";
        await Run(code);

        AssertDebugLog(new List<Vb6Value>
        {
            new("[\"Alice\",\"Bob\",\"Carol\"]"),
            new("First: Alice"),
            new("Count: 3"),
            new("Dave"),
            new(2),
        });
    }

    // ---- 7. HTTP GET (localhost only) ----

    [Test]
    public void Sample07_HttpGet_Loads()
    {
        DeserializeProject(ReadSample("07-HttpGet/HttpGet.vbp"), "HttpGet", 1);
        DeserializeForm(ReadSample("07-HttpGet/Form1.frm"),
            new[] { "Form1", "txtUrl", "cmdFetch", "txtResult" });
    }

    [Test]
    public async Task Sample07_HttpGet_LocalhostServerBodyShown()
    {
        var (port, served) = StartLocalHttpServer("{\"hello\": \"vb7\"}");
        var urlBox = new VBTextBox();
        var resultBox = new VBTextBox();
        Alloc("txtUrl", urlBox);
        Alloc("txtResult", resultBox);
        var code = FrmCode(ReadSample("07-HttpGet/Form1.frm"))
            + ReadSample("07-HttpGet/HttpTools.bas")
            + $@"
            txtUrl.Text = ""http://127.0.0.1:{port}/hello""
            cmdFetch_Click
            Debug.Print txtResult.Text
        ";
        await Run(code);
        await served.WaitAsync(TimeSpan.FromSeconds(10));

        AssertDebugLog(new List<Vb6Value> { new("{\"hello\": \"vb7\"}") });
    }

    // ---- 8. Array sort ----

    [Test]
    public void Sample08_ArraySort_Loads()
    {
        DeserializeProject(ReadSample("08-ArraySort/ArraySort.vbp"), "ArraySort", 1);
        DeserializeForm(ReadSample("08-ArraySort/Form1.frm"),
            new[] { "Form1", "txtNumbers", "cmdSort", "lblResult" });
    }

    [Test]
    public async Task Sample08_ArraySort_BubbleSortAndFormSort()
    {
        var numbers = new VBTextBox();
        var result = new VBLabel();
        Alloc("txtNumbers", numbers);
        Alloc("lblResult", result);
        var code = FrmCode(ReadSample("08-ArraySort/Form1.frm"))
            + ReadSample("08-ArraySort/Sort.bas")
            + @"
            Dim a(4)
            a(0) = 5
            a(1) = 2
            a(2) = 9
            a(3) = 1
            a(4) = 7
            BubbleSort a
            Debug.Print JoinNumbers(a)
            txtNumbers.Text = ""5,2,9,1,7""
            cmdSort_Click
            Debug.Print lblResult.Caption
            txtNumbers.Text = ""10,3,3,1""
            cmdSort_Click
            Debug.Print lblResult.Caption
        ";
        await Run(code);

        AssertDebugLog(new List<Vb6Value>
            { new("1,2,5,7,9"), new("1,2,5,7,9"), new("1,3,3,10") });
    }

    // ---- 9. Error handling ----

    [Test]
    public void Sample09_ErrorHandling_Loads()
    {
        DeserializeProject(ReadSample("09-ErrorHandling/ErrorHandling.vbp"), "ErrorHandling", 1);
        DeserializeForm(ReadSample("09-ErrorHandling/Form1.frm"),
            new[] { "Form1", "txtA", "txtB", "cmdDivide", "lblResult" });
    }

    [Test]
    public async Task Sample09_ErrorHandling_DivideByZeroAndMissingFile()
    {
        var missing = NewTempPath();
        File.Delete(missing);
        var aBox = new VBTextBox();
        var bBox = new VBTextBox();
        var result = new VBLabel();
        Alloc("txtA", aBox);
        Alloc("txtB", bBox);
        Alloc("lblResult", result);
        var code = FrmCode(ReadSample("09-ErrorHandling/Form1.frm"))
            + ReadSample("09-ErrorHandling/Errors.bas")
            + $@"
            Dim e As Long
            Dim r As Double
            r = DivideOrError(10, 2, e)
            Debug.Print CStr(r)
            Debug.Print e
            r = DivideOrError(10, 0, e)
            Debug.Print CStr(r)
            Debug.Print e
            Debug.Print OpenMissingErr({VbPath(missing)})
            txtA.Text = ""10""
            txtB.Text = ""0""
            cmdDivide_Click
            Debug.Print lblResult.Caption
            txtB.Text = ""2""
            cmdDivide_Click
            Debug.Print lblResult.Caption
        ";
        await Run(code);

        AssertDebugLog(new List<Vb6Value>
        {
            new("5"), new(0), new("0"), new(11), new(53),
            new("Error 11"), new("Result: 5"),
        });
    }

    // ---- 10. Form navigation ----

    [Test]
    public void Sample10_FormNavigation_Loads()
    {
        DeserializeProject(ReadSample("10-FormNavigation/FormNavigation.vbp"), "FormNavigation", 2);
        DeserializeForm(ReadSample("10-FormNavigation/Form1.frm"),
            new[] { "Form1", "lblTitle", "cmdOpenDetail" });
        DeserializeForm(ReadSample("10-FormNavigation/Form2.frm"),
            new[] { "Form2", "lblDetail", "cmdBack" });
    }

    [Test]
    public async Task Sample10_FormNavigation_StateModule()
    {
        // Only the Nav.bas state module runs headlessly: Form2.Show and
        // Unload Me in the form code are not implemented in the
        // interpreter yet, so the actual form switch needs a Windows run.
        var code = ReadSample("10-FormNavigation/Nav.bas") + @"
            GoToDetail
            Debug.Print CurrentForm
            GoBack
            Debug.Print CurrentForm
        ";
        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("Form2"), new("Form1") });
    }

    // Minimal HTTP/1.1 server on a loopback port (same approach as
    // DotNetBridgeTests): accepts one request and answers with `body`.
    // No external network is involved.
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
