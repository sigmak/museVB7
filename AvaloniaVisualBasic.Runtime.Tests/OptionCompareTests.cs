using AvaloniaVisualBasic.Runtime.Interpreter;

namespace AvaloniaVisualBasic.Runtime.Tests;

// VB7 M2 phase 2: Option Compare Text / Binary.
// Limit: the Like operator is not implemented yet, so Option Compare
// does not affect Like (it has nothing to affect yet).
public class OptionCompareTests : BaseVBTestFixture
{
    [Test]
    public async Task DefaultCompare_IsBinary_CaseSensitive()
    {
        var code = @"
            Debug.Print ""abc"" = ""ABC""
            Debug.Print ""abc"" = ""abc""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(false), new(true) });
    }

    [Test]
    public async Task OptionCompareText_EqualsIsCaseInsensitive()
    {
        var code = @"
            Option Compare Text
            Debug.Print ""abc"" = ""ABC""
            Debug.Print ""abc"" <> ""ABC""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(true), new(false) });
    }

    [Test]
    public async Task OptionCompareText_LessThanIsCaseInsensitive()
    {
        // Case-insensitive: "a" < "B" because 'a' < 'b'; "B" < "a" is
        // false because 'b' > 'a'.
        var code = @"
            Option Compare Text
            Debug.Print ""a"" < ""B""
            Debug.Print ""B"" < ""a""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(true), new(false) });
    }

    [Test]
    public async Task OptionCompareBinary_LessThanIsOrdinal()
    {
        // No option (or explicit Binary): 'a' (97) > 'B' (66).
        var code = @"
            Option Compare Binary
            Debug.Print ""a"" < ""B""
            Debug.Print ""a"" > ""B""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(false), new(true) });
    }

    [Test]
    public async Task OptionCompareText_SelectCaseMatchesCaseInsensitively()
    {
        var code = @"
            Option Compare Text
            Dim s
            s = ""hello""
            Select Case s
                Case ""HELLO""
                    Debug.Print ""matched""
                Case Else
                    Debug.Print ""no match""
            End Select
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new("matched") });
    }

    [Test]
    public async Task OptionCompareText_InStrUsesTextCompareByDefault()
    {
        var code = @"
            Option Compare Text
            Debug.Print InStr(""ABC"", ""b"")
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(2) });
    }

    [Test]
    public async Task OptionCompareBinary_InStrUsesBinaryCompareByDefault()
    {
        var code = @"
            Debug.Print InStr(""ABC"", ""b"")
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(0) });
    }
}
