using AvaloniaVisualBasic.Runtime.Interpreter;

namespace AvaloniaVisualBasic.Runtime.Tests;

public class BuiltInFunctionsTests : BaseVBTestFixture
{
    [TestCase(false, "Hello, World!", 1, null, "Hello, World!")]        // Full string from start
    [TestCase(false, "Hello, World!", 1, 5, "Hello")]                   // First 5 characters
    [TestCase(false, "Hello, World!", 8, 5, "World")]                   // Middle of the string
    [TestCase(false, "Hello, World!", 14, null, "")]                   // Start greater than string length
    [TestCase(false, "Hello, World!", 8, 20, "World!")]                  // Start within string, length exceeds
    [TestCase(false, "Hello, World!", 1, 0, "")]                        // Length is 0
    [TestCase(true, "Hello, World!", 0, 5, "")]                        // Start is 0 (invalid)
    [TestCase(false, "Hello, World!", 15, 5, "")]                       // Start exceeds length, returns ""
    [TestCase(false, null, 1, null, null)]                               // Null string input
    [TestCase(false, "", 1, null, "")]                                   // Empty string
    [TestCase(false, "Test", 2, 2, "es")]                                // Start within bounds, length within bounds
    public async Task MidFunction_ShouldReturnExpectedResult(bool assertThrows, string? inputString, int start, int? length, string? expectedResult)
    {
        var vbString = inputString == null ? "Null" : $@"""{inputString}""";
        string code = $@"
            Dim result
            result = Mid({vbString}, {start}{(length.HasValue ? $", {length.Value}" : "")})
            Debug.Print result
        ";

        if (assertThrows)
        {
            try
            {
                await Run(code);
                Assert.Fail("Exception expected, but nothing thrown");
            }
            catch (Exception e)
            {
                Assert.Pass();
            }
        }
        else
        {
            await Run(code);

            Vb6Value expectedValue = expectedResult is string str ? new Vb6Value(str) : expectedResult is null ? Vb6Value.Null : throw new Exception();

            AssertDebugLog([expectedValue]);
        }
    }

    [TestCase("hello", "HELLO")]                // Lowercase string
    [TestCase("HELLO", "HELLO")]                // Uppercase string
    [TestCase("Hello World!", "HELLO WORLD!")]  // Mixed case
    [TestCase("1234!@#$", "1234!@#$")]          // Non-letter characters
    [TestCase("", "")]                          // Empty string
    [TestCase(null, null)]                      // Null string
    public async Task UCaseFunction_ShouldReturnExpectedResult(string? inputString, string? expectedResult)
    {
        string vbString = ConvertToVb6Value(inputString);
        string code = $@"
            Dim result
            result = UCase({vbString})
            Debug.Print result
        ";

        await Run(code);

        Vb6Value expectedValue = expectedResult is { } str ? new Vb6Value(str) : expectedResult is null ? Vb6Value.Null : throw new Exception();

        AssertDebugLog([expectedValue]);
    }

    [Test]
    public async Task BuiltinConstants_HaveOriginalValue()
    {
        string code = $@"
            Debug.Print vbMsgBoxRtlReading
        ";

        await Run(code);

        AssertDebugLog([1048576]);
    }

    // ---- VB7 M2 P0: string functions ----

    [TestCase("Hello", 5)]
    [TestCase("", 0)]
    [TestCase(null, null)]
    public async Task LenFunction_ShouldReturnExpectedResult(string? inputString, int? expectedLength)
    {
        string vbString = ConvertToVb6Value(inputString);
        await Run($@"
            Dim result
            result = Len({vbString})
            Debug.Print result
        ");

        Vb6Value expectedValue = expectedLength is { } n ? new Vb6Value(n) : Vb6Value.Null;
        AssertDebugLog([expectedValue]);
    }

    [Test]
    public async Task LenFunction_NumericArgReturnsStorageSize()
    {
        // VB6 Len returns the storage size of a scalar: Integer = 2 bytes.
        await Run(@"
            Debug.Print Len(123)
        ");
        AssertDebugLog([2]);
    }

    [TestCase("Hello", 2, "He")]
    [TestCase("Hello", 0, "")]
    [TestCase("Hello", 99, "Hello")]
    [TestCase(null, 2, null)]
    public async Task LeftFunction_ShouldReturnExpectedResult(string? inputString, int length, string? expectedResult)
    {
        string vbString = ConvertToVb6Value(inputString);
        await Run($@"
            Dim result
            result = Left({vbString}, {length})
            Debug.Print result
        ");

        Vb6Value expectedValue = expectedResult is { } str ? new Vb6Value(str) : Vb6Value.Null;
        AssertDebugLog([expectedValue]);
    }

    [TestCase("Hello", 2, "lo")]
    [TestCase("Hello", 0, "")]
    [TestCase("Hello", 99, "Hello")]
    [TestCase(null, 2, null)]
    public async Task RightFunction_ShouldReturnExpectedResult(string? inputString, int length, string? expectedResult)
    {
        string vbString = ConvertToVb6Value(inputString);
        await Run($@"
            Dim result
            result = Right({vbString}, {length})
            Debug.Print result
        ");

        Vb6Value expectedValue = expectedResult is { } str ? new Vb6Value(str) : Vb6Value.Null;
        AssertDebugLog([expectedValue]);
    }

    [TestCase("  hi  ", "hi")]
    [TestCase("hi", "hi")]
    [TestCase(null, null)]
    public async Task TrimFunction_ShouldReturnExpectedResult(string? inputString, string? expectedResult)
    {
        string vbString = ConvertToVb6Value(inputString);
        await Run($@"
            Dim result
            result = Trim({vbString})
            Debug.Print result
        ");

        Vb6Value expectedValue = expectedResult is { } str ? new Vb6Value(str) : Vb6Value.Null;
        AssertDebugLog([expectedValue]);
    }

    [Test]
    public async Task LTrimAndRTrimFunction_ShouldReturnExpectedResult()
    {
        await Run(@"
            Debug.Print LTrim(""  hi  "")
            Debug.Print RTrim(""  hi  "")
        ");
        AssertDebugLog(["hi  ", "  hi"]);
    }

    [TestCase("Hello World", "World", 7)]
    [TestCase("Hello", "x", 0)]
    [TestCase(null, "x", null)]
    public async Task InStrFunction_ShouldReturnExpectedResult(string? string1, string? string2, int? expectedResult)
    {
        string vbString1 = ConvertToVb6Value(string1);
        string vbString2 = ConvertToVb6Value(string2);
        await Run($@"
            Dim result
            result = InStr({vbString1}, {vbString2})
            Debug.Print result
        ");

        Vb6Value expectedValue = expectedResult is { } n ? new Vb6Value(n) : Vb6Value.Null;
        AssertDebugLog([expectedValue]);
    }

    [Test]
    public async Task InStrFunction_StartAndCompareForms()
    {
        await Run(@"
            Debug.Print InStr(3, ""Hello"", ""l"")
            Debug.Print InStr(""HELLO"", ""ell"", 1)
            Debug.Print InStr(1, ""HELLO"", ""ell"", 1)
        ");
        // InStr(3, "Hello", "l") starts searching at position 3, where the
        // first "l" is, so the result is 3 (not 4). InStr("HELLO", "ell", 1)
        // is the compare form (compare = vbTextCompare), so "ell" is found
        // at position 2.
        AssertDebugLog([3, 2, 2]);
    }

    [TestCase("aaa", "a", "b", "bbb")]
    [TestCase("hello world", "o", "0", "hell0 w0rld")]
    public async Task ReplaceFunction_ShouldReturnExpectedResult(string expression, string find, string replacement, string expectedResult)
    {
        await Run($@"
            Dim result
            result = Replace(""{expression}"", ""{find}"", ""{replacement}"")
            Debug.Print result
        ");
        AssertDebugLog([expectedResult]);
    }

    [Test]
    public async Task ReplaceFunction_CountLimitsReplacements()
    {
        await Run(@"
            Debug.Print Replace(""aaa"", ""a"", ""b"", 1, 2)
        ");
        AssertDebugLog(["bba"]);
    }

    [Test]
    public async Task SplitFunction_ShouldSplitIntoArray()
    {
        await Run(@"
            Debug.Print UBound(Split(""a,b,c"", "",""))
            Debug.Print LBound(Split(""a,b,c"", "",""))
            Debug.Print Join(Split(""a,b,c"", "",""), ""-"")
        ");
        AssertDebugLog([2, 0, "a-b-c"]);
    }

    [Test]
    public async Task JoinFunction_ShouldJoinArray()
    {
        await Run(@"
            Dim a(2) As String
            a(0) = ""x""
            a(1) = ""y""
            a(2) = ""z""
            Debug.Print Join(a, ""-"")
            Debug.Print Join(a)
        ");
        AssertDebugLog(["x-y-z", "x y z"]);
    }

    // ---- VB7 M2 P0: conversion functions ----

    [TestCase("  -12.5abc", -12.5)]
    [TestCase("abc", 0.0)]
    [TestCase("&H10", 16.0)]
    [TestCase("", 0.0)]
    [TestCase(null, null)]
    public async Task ValFunction_ShouldReturnExpectedResult(string? inputString, double? expectedResult)
    {
        string vbString = ConvertToVb6Value(inputString);
        await Run($@"
            Dim result
            result = Val({vbString})
            Debug.Print result
        ");

        Vb6Value expectedValue = expectedResult is { } d ? new Vb6Value(d) : Vb6Value.Null;
        AssertDebugLog([expectedValue]);
    }

    [TestCase(123, " 123")]
    [TestCase(-5, "-5")]
    [TestCase(3.5, " 3.5")]
    public async Task StrFunction_ShouldReturnExpectedResult(double input, string expectedResult)
    {
        await Run($@"
            Dim result
            result = Str({input.ToString(System.Globalization.CultureInfo.InvariantCulture)})
            Debug.Print result
        ");
        AssertDebugLog([expectedResult]);
    }

    [TestCase(123, "123")]
    [TestCase(3.5, "3.5")]
    [TestCase(true, "True")]
    public async Task CStrFunction_ShouldReturnExpectedResult(object input, string expectedResult)
    {
        string vbInput = ConvertToVb6Value(input);
        await Run($@"
            Dim result
            result = CStr({vbInput})
            Debug.Print result
        ");
        AssertDebugLog([expectedResult]);
    }

    [TestCase(2.5, 2)]
    [TestCase(3.5, 4)]
    [TestCase(-2.5, -2)]
    public async Task CIntFunction_ShouldUseBankersRounding(double input, int expectedResult)
    {
        await Run($@"
            Dim result
            result = CInt({input.ToString(System.Globalization.CultureInfo.InvariantCulture)})
            Debug.Print result
        ");
        AssertDebugLog([expectedResult]);
    }

    [TestCase(123.6, 124)]
    [TestCase(100, 100)]
    public async Task CLngFunction_ShouldReturnExpectedResult(double input, int expectedResult)
    {
        await Run($@"
            Dim result
            result = CLng({input.ToString(System.Globalization.CultureInfo.InvariantCulture)})
            Debug.Print result
        ");
        AssertDebugLog([expectedResult]);
    }

    [TestCase("3.5", 3.5)]
    [TestCase(2, 2.0)]
    public async Task CDblFunction_ShouldReturnExpectedResult(object input, double expectedResult)
    {
        string vbInput = ConvertToVb6Value(input);
        await Run($@"
            Dim result
            result = CDbl({vbInput})
            Debug.Print result
        ");
        AssertDebugLog([new Vb6Value(expectedResult)]);
    }

    [TestCase(1, true)]
    [TestCase(0, false)]
    public async Task CBoolFunction_ShouldReturnExpectedResult(int input, bool expectedResult)
    {
        await Run($@"
            Dim result
            result = CBool({input})
            Debug.Print result
        ");
        AssertDebugLog([expectedResult]);
    }

    [Test]
    public async Task CDateFunction_ShouldReturnExpectedResult()
    {
        await Run(@"
            Debug.Print CDate(""2024-01-15"")
        ");
        AssertDebugLog([new Vb6Value(new DateTime(2024, 1, 15))]);
    }

    // ---- VB7 M2 P0: type checks ----

    [TestCase("123", true)]
    [TestCase("12.5", true)]
    [TestCase("abc", false)]
    [TestCase(null, false)]
    public async Task IsNumericFunction_ShouldReturnExpectedResult(string? inputString, bool expectedResult)
    {
        string vbString = ConvertToVb6Value(inputString);
        await Run($@"
            Dim result
            result = IsNumeric({vbString})
            Debug.Print result
        ");
        AssertDebugLog([expectedResult]);
    }

    [TestCase("2024-01-15", true)]
    [TestCase("abc", false)]
    [TestCase(null, false)]
    public async Task IsDateFunction_ShouldReturnExpectedResult(string? inputString, bool expectedResult)
    {
        string vbString = ConvertToVb6Value(inputString);
        await Run($@"
            Dim result
            result = IsDate({vbString})
            Debug.Print result
        ");
        AssertDebugLog([expectedResult]);
    }

    [Test]
    public async Task IsNullFunction_ShouldReturnExpectedResult()
    {
        await Run(@"
            Debug.Print IsNull(Null)
            Debug.Print IsNull("""")
        ");
        AssertDebugLog([true, false]);
    }

    [Test]
    public async Task IsEmptyFunction_ShouldReturnExpectedResult()
    {
        await Run(@"
            Dim x
            Debug.Print IsEmpty(x)
            Debug.Print IsEmpty(0)
        ");
        AssertDebugLog([true, false]);
    }

    // ---- VB7 M2 P0: math functions ----

    [TestCase(-3, 3)]
    [TestCase(0, 0)]
    public async Task AbsFunction_IntegerArg_ShouldReturnExpectedResult(int input, int expectedResult)
    {
        await Run($@"
            Dim result
            result = Abs({input})
            Debug.Print result
        ");
        AssertDebugLog([expectedResult]);
    }

    [TestCase(-3.5, 3.5)]
    public async Task AbsFunction_DoubleArg_ShouldReturnExpectedResult(double input, double expectedResult)
    {
        // "#" suffix forces a Double literal; a bare 3.5 literal parses as Single.
        await Run($@"
            Dim result
            result = Abs({input.ToString(System.Globalization.CultureInfo.InvariantCulture)}#)
            Debug.Print result
        ");
        AssertDebugLog([new Vb6Value(expectedResult)]);
    }

    [TestCase(-8.4, -9.0)]
    [TestCase(8.4, 8.0)]
    public async Task IntFunction_ShouldReturnExpectedResult(double input, double expectedResult)
    {
        await Run($@"
            Dim result
            result = Int({input.ToString(System.Globalization.CultureInfo.InvariantCulture)})
            Debug.Print result
        ");
        AssertDebugLog([new Vb6Value(expectedResult)]);
    }

    [TestCase(-8.4, -8.0)]
    [TestCase(8.4, 8.0)]
    public async Task FixFunction_ShouldReturnExpectedResult(double input, double expectedResult)
    {
        await Run($@"
            Dim result
            result = Fix({input.ToString(System.Globalization.CultureInfo.InvariantCulture)})
            Debug.Print result
        ");
        AssertDebugLog([new Vb6Value(expectedResult)]);
    }

    [TestCase(2.5, 0, 2.0)]
    [TestCase(3.5, 0, 4.0)]
    [TestCase(123.456, 2, 123.46)]
    public async Task RoundFunction_ShouldUseBankersRounding(double input, int digits, double expectedResult)
    {
        await Run($@"
            Dim result
            result = Round({input.ToString(System.Globalization.CultureInfo.InvariantCulture)}, {digits})
            Debug.Print result
        ");
        AssertDebugLog([new Vb6Value(expectedResult)]);
    }

    [TestCase(16, 4.0)]
    [TestCase(2, 1.4142135623730951)]
    public async Task SqrFunction_ShouldReturnExpectedResult(double input, double expectedResult)
    {
        await Run($@"
            Dim result
            result = Sqr({input.ToString(System.Globalization.CultureInfo.InvariantCulture)})
            Debug.Print result
        ");
        AssertDebugLog([new Vb6Value(expectedResult)]);
    }

    [Test]
    public async Task RndFunction_ShouldReturnValueBetweenZeroAndOne()
    {
        await Run(@"
            Debug.Print Rnd() >= 0
            Debug.Print Rnd() < 1
        ");
        AssertDebugLog([true, true]);
    }

    [Test]
    public async Task RndFunction_NegativeSeedIsDeterministic()
    {
        await Run(@"
            Debug.Print Rnd(-1)
        ");
        await Run(@"
            Debug.Print Rnd(-1)
        ");
        Assert.AreEqual(debug[0], debug[1]);
    }

    // ---- VB7 M2 P0: date/time functions ----

    [Test]
    public async Task DateLiteral_ShouldParse()
    {
        await Run(@"
            Debug.Print #1/15/2024#
        ");
        AssertDebugLog([new Vb6Value(new DateTime(2024, 1, 15))]);
    }

    [TestCase(1234.567, "0.00", "1234.57")]
    [TestCase(0.5, "Percent", "50.00 %")]
    public async Task FormatFunction_ShouldReturnExpectedResult(double input, string format, string expectedResult)
    {
        await Run($@"
            Dim result
            result = Format({input.ToString(System.Globalization.CultureInfo.InvariantCulture)}, ""{format}"")
            Debug.Print result
        ");
        AssertDebugLog([expectedResult]);
    }

    [Test]
    public async Task FormatFunction_DateFormat()
    {
        await Run(@"
            Debug.Print Format(#1/15/2024#, ""yyyy-MM-dd"")
        ");
        AssertDebugLog(["2024-01-15"]);
    }

    [Test]
    public async Task NowFunction_ShouldReturnCurrentDateTime()
    {
        await Run(@"
            Debug.Print Year(Now())
        ");
        AssertDebugLog([DateTime.Now.Year]);
    }

    [Test]
    public async Task DateFunction_ShouldReturnToday()
    {
        await Run(@"
            Debug.Print Date()
        ");
        AssertDebugLog([new Vb6Value(DateTime.Today)]);
    }

    [Test]
    public async Task TimeFunction_ShouldReturnCurrentHour()
    {
        await Run(@"
            Debug.Print Hour(Time())
        ");
        AssertDebugLog([DateTime.Now.Hour]);
    }

    [TestCase("Year", 2024)]
    [TestCase("Month", 1)]
    [TestCase("Day", 15)]
    [TestCase("Hour", 13)]
    [TestCase("Minute", 45)]
    [TestCase("Second", 30)]
    public async Task DatePartFunctions_ShouldReturnExpectedResult(string functionName, int expectedResult)
    {
        await Run($@"
            Dim result
            result = {functionName}(#1/15/2024 1:45:30 PM#)
            Debug.Print result
        ");
        AssertDebugLog([expectedResult]);
    }

    [TestCase("d", 5, "2024-01-20")]
    [TestCase("m", 1, "2024-02-15")]
    [TestCase("yyyy", 1, "2025-01-15")]
    public async Task DateAddFunction_ShouldReturnExpectedResult(string interval, int number, string expectedDate)
    {
        await Run($@"
            Debug.Print DateAdd(""{interval}"", {number}, #1/15/2024#)
        ");
        AssertDebugLog([new Vb6Value(DateTime.Parse(expectedDate, System.Globalization.CultureInfo.InvariantCulture))]);
    }

    [TestCase("d", 36)]
    [TestCase("m", 1)]
    [TestCase("yyyy", 0)]
    public async Task DateDiffFunction_ShouldReturnExpectedResult(string interval, int expectedResult)
    {
        await Run($@"
            Debug.Print DateDiff(""{interval}"", #1/15/2024#, #2/20/2024#)
        ");
        AssertDebugLog([expectedResult]);
    }

    // ---- VB7 M2 P0: conditional functions ----

    [Test]
    public async Task IIfFunction_ShouldReturnExpectedResult()
    {
        await Run(@"
            Debug.Print IIf(1 < 2, ""yes"", ""no"")
            Debug.Print IIf(1 > 2, ""yes"", ""no"")
        ");
        AssertDebugLog(["yes", "no"]);
    }

    [TestCase(2, "b")]
    [TestCase(5, null)]
    public async Task ChooseFunction_ShouldReturnExpectedResult(int index, string? expectedResult)
    {
        await Run($@"
            Dim result
            result = Choose({index}, ""a"", ""b"", ""c"")
            Debug.Print result
        ");

        Vb6Value expectedValue = expectedResult is { } str ? new Vb6Value(str) : Vb6Value.Null;
        AssertDebugLog([expectedValue]);
    }

    [Test]
    public async Task SwitchFunction_ShouldReturnExpectedResult()
    {
        await Run(@"
            Debug.Print Switch(1 = 2, ""a"", 1 = 1, ""b"")
            Debug.Print Switch(1 = 2, ""a"")
        ");
        AssertDebugLog(["b", Vb6Value.Null]);
    }
}