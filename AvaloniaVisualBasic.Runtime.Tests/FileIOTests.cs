using AvaloniaVisualBasic.Runtime.Interpreter;

namespace AvaloniaVisualBasic.Runtime.Tests;

// VB7 M2 phase 2: sequential file I/O (Open / Print # / Write # /
// Input # / Line Input # / Close / EOF / FreeFile).
public class FileIOTests : BaseVBTestFixture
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
    public async Task PrintAndInput_RoundTrip()
    {
        var path = NewTempPath();
        var code = $@"
            Open {VbPath(path)} For Output As #1
            Print #1, ""hello""
            Print #1, 42
            Print #1, 3.5
            Close #1
            Open {VbPath(path)} For Input As #1
            Dim s
            Dim n
            Dim d
            Input #1, s, n, d
            Close #1
            Debug.Print s
            Debug.Print n
            Debug.Print d
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("hello"), new(42), new(3.5) });
    }

    [Test]
    public async Task WriteAndInput_QuotedStringWithComma_RoundTrips()
    {
        var path = NewTempPath();
        var code = $@"
            Open {VbPath(path)} For Output As #1
            Write #1, ""a,b"", 7
            Close #1
            Open {VbPath(path)} For Input As #1
            Dim s
            Dim n
            Input #1, s, n
            Close #1
            Debug.Print s
            Debug.Print n
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("a,b"), new(7) });
    }

    [Test]
    public async Task LineInput_ReadsWholeLineIncludingCommas()
    {
        var path = NewTempPath();
        var code = $@"
            Open {VbPath(path)} For Output As #1
            Print #1, ""one, two, three""
            Close #1
            Open {VbPath(path)} For Input As #1
            Dim line
            Line Input #1, line
            Close #1
            Debug.Print line
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("one, two, three") });
    }

    [Test]
    public async Task Eof_LoopReadsAllLines()
    {
        var path = NewTempPath();
        var code = $@"
            Open {VbPath(path)} For Output As #1
            Print #1, ""first""
            Print #1, ""second""
            Print #1, ""third""
            Close #1
            Open {VbPath(path)} For Input As #1
            Dim line
            Do While Not EOF(1)
                Line Input #1, line
                Debug.Print line
            Loop
            Close #1
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("first"), new("second"), new("third") });
    }

    [Test]
    public async Task FreeFile_ReturnsLowestUnusedNumber()
    {
        var path = NewTempPath();
        var code = $@"
            Debug.Print FreeFile
            Open {VbPath(path)} For Output As #1
            Debug.Print FreeFile
            Close #1
            Debug.Print FreeFile
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(1), new(2), new(1) });
    }

    [Test]
    public async Task Append_AddsToExistingFile()
    {
        var path = NewTempPath();
        var code = $@"
            Open {VbPath(path)} For Output As #1
            Print #1, ""one""
            Close #1
            Open {VbPath(path)} For Append As #1
            Print #1, ""two""
            Close #1
            Open {VbPath(path)} For Input As #1
            Dim a
            Dim b
            Input #1, a, b
            Close #1
            Debug.Print a
            Debug.Print b
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("one"), new("two") });
    }

    [Test]
    public async Task Print_CommaSeparator_MovesToNextPrintZone()
    {
        var path = NewTempPath();
        var code = $@"
            Open {VbPath(path)} For Output As #1
            Print #1, ""a"", ""b""
            Close #1
            Open {VbPath(path)} For Input As #1
            Dim line
            Line Input #1, line
            Close #1
            Debug.Print line
        ";

        await Run(code);

        // Print zones are 14 columns wide: "a" + 13 spaces, then "b".
        AssertDebugLog(new List<Vb6Value> { new("a" + new string(' ', 13) + "b") });
    }

    [Test]
    public async Task Print_SemicolonSuppressesNewline()
    {
        var path = NewTempPath();
        var code = $@"
            Open {VbPath(path)} For Output As #1
            Print #1, ""a"";
            Print #1, ""b""
            Close #1
            Open {VbPath(path)} For Input As #1
            Dim line
            Line Input #1, line
            Close #1
            Debug.Print line
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("ab") });
    }

    [Test]
    public async Task OpenMissingFile_RaisesError53()
    {
        var code = $@"
            On Error GoTo Handler
            Open {VbPath(Path.Combine(Path.GetTempPath(), "vb7_no_such_file_" + Guid.NewGuid().ToString("N") + ".txt"))} For Input As #1
            Debug.Print ""not reached""
            Exit Sub
        Handler:
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(53) });
    }

    [Test]
    public async Task InputPastEndOfFile_RaisesError62()
    {
        var path = NewTempPath();
        var code = $@"
            Open {VbPath(path)} For Output As #1
            Print #1, ""only""
            Close #1
            On Error GoTo Handler
            Open {VbPath(path)} For Input As #1
            Dim a
            Dim b
            Input #1, a, b
            Debug.Print ""not reached""
            Exit Sub
        Handler:
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(62) });
    }

    [Test]
    public async Task PrintToClosedFile_RaisesError52()
    {
        var path = NewTempPath();
        var code = $@"
            Open {VbPath(path)} For Output As #1
            Close #1
            On Error GoTo Handler
            Print #1, ""x""
            Debug.Print ""not reached""
            Exit Sub
        Handler:
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(52) });
    }

    [Test]
    public async Task CloseWithoutNumber_ClosesAllFiles()
    {
        var path = NewTempPath();
        var code = $@"
            Open {VbPath(path)} For Output As #1
            Print #1, ""x""
            Close
            On Error GoTo Handler
            Print #1, ""y""
            Debug.Print ""not reached""
            Exit Sub
        Handler:
            Debug.Print Err.Number
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(52) });
    }

    [Test]
    public async Task Write_BooleanAndDate_RoundTrip()
    {
        // Note: a #date# literal is not accepted inside a Print/Write
        // output list by the grammar, so the date goes through a variable.
        var path = NewTempPath();
        var code = $@"
            Dim d0
            d0 = #2026-01-15#
            Open {VbPath(path)} For Output As #1
            Write #1, True, d0
            Close #1
            Open {VbPath(path)} For Input As #1
            Dim b
            Dim d
            Input #1, b, d
            Close #1
            Debug.Print b
            Debug.Print d
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value>
        {
            new(true),
            new(new DateTime(2026, 1, 15))
        });
    }
}
