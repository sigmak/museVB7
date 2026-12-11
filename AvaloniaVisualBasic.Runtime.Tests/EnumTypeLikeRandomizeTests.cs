using AvaloniaVisualBasic.Runtime.Interpreter;

namespace AvaloniaVisualBasic.Runtime.Tests;

// VB7 M2 phase 3a: Enum, user-defined Type, Like, Randomize.
// Limit: Enum member values must be integer literal expressions (see
// PrePass); Type fields are scalar only; the grammar needs NEWLINE
// separators, so the one-line `Enum Color : Red = 1 : ...` form is not
// used here (colon is not a statement separator in this grammar).
public class EnumTypeLikeRandomizeTests : BaseVBTestFixture
{
    // ---- Enum ----

    [Test]
    public async Task Enum_AutoIncrementFromZeroAndExplicitValues()
    {
        var code = @"
            Enum Color
                Red = 1
                Green
                Blue = 5
                Yellow
            End Enum
            Debug.Print Red
            Debug.Print Green
            Debug.Print Blue
            Debug.Print Yellow
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(1), new(2), new(5), new(6) });
    }

    [Test]
    public async Task Enum_DefaultStartsAtZero()
    {
        var code = @"
            Enum Size
                Small
                Medium
                Large
            End Enum
            Debug.Print Small
            Debug.Print Medium
            Debug.Print Large
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(0), new(1), new(2) });
    }

    [Test]
    public async Task Enum_UsedInExpression()
    {
        var code = @"
            Enum Color
                Red = 1
                Green
            End Enum
            Debug.Print Green + 10
            Debug.Print Green = 2
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(12), new(true) });
    }

    [Test]
    public async Task Enum_NegativeHexAndMemberReferenceValues()
    {
        var code = @"
            Enum Flags
                None = 0
                One = &H10
                Two = One + 1
                Neg = -1
            End Enum
            Debug.Print One
            Debug.Print Two
            Debug.Print Neg
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(16), new(17), new(-1) });
    }

    [Test]
    public async Task Enum_CanBeUsedAsDimType()
    {
        var code = @"
            Enum Color
                Red = 1
                Green
            End Enum
            Dim c As Color
            c = Green
            Debug.Print c
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(2) });
    }

    // ---- Type (user-defined type) ----

    [Test]
    public async Task Type_BasicFieldsAndDefaults()
    {
        var code = @"
            Type Point
                X As Integer
                Y As Integer
            End Type
            Dim p As Point
            Debug.Print p.X
            Debug.Print p.Y
            p.X = 3
            p.Y = 4
            Debug.Print p.X
            Debug.Print p.Y
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(0), new(0), new(3), new(4) });
    }

    [Test]
    public async Task Type_StringAndBooleanFields()
    {
        var code = @"
            Type Person
                Name As String
                Age As Integer
                Active As Boolean
            End Type
            Dim person As Person
            Debug.Print person.Name
            Debug.Print person.Age
            Debug.Print person.Active
            person.Name = ""Ada""
            person.Age = 36
            person.Active = True
            Debug.Print person.Name
            Debug.Print person.Age
            Debug.Print person.Active
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value>
        {
            new(""), new(0), new(false), new("Ada"), new(36), new(true)
        });
    }

    [Test]
    public async Task Type_TwoInstancesAreIndependent()
    {
        var code = @"
            Type Point
                X As Integer
            End Type
            Dim a As Point
            Dim b As Point
            a.X = 1
            b.X = 2
            Debug.Print a.X
            Debug.Print b.X
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(1), new(2) });
    }

    [Test]
    public async Task Type_AssignmentCopiesFields()
    {
        var code = @"
            Type Point
                X As Integer
                Y As Integer
            End Type
            Dim a As Point
            Dim b As Point
            a.X = 5
            a.Y = 6
            b = a
            a.X = 9
            Debug.Print b.X
            Debug.Print b.Y
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(5), new(6) });
    }

    [Test]
    public async Task Type_DeclaredAfterDim_ForwardReference()
    {
        var code = @"
            Dim p As Point
            Type Point
                X As Integer
            End Type
            p.X = 7
            Debug.Print p.X
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(7) });
    }

    [Test]
    public async Task Type_WithBlockFieldAccess()
    {
        var code = @"
            Type Point
                X As Integer
                Y As Integer
            End Type
            Dim p As Point
            With p
                .X = 8
                .Y = 9
            End With
            Debug.Print p.X
            Debug.Print p.Y
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(8), new(9) });
    }

    [Test]
    public async Task Type_UnknownField_Throws()
    {
        var code = @"
            Type Point
                X As Integer
            End Type
            Dim p As Point
            Debug.Print p.Z
        ";

        Assert.ThrowsAsync<VBMethodOrDataMemberNotFoundException>(async () => await Run(code));
    }

    // ---- Like ----

    [Test]
    public async Task Like_StarMatchesAnyRun()
    {
        var code = @"
            Debug.Print ""hello"" Like ""h*""
            Debug.Print ""hello"" Like ""*ell*""
            Debug.Print ""hello"" Like ""*""
            Debug.Print ""hello"" Like ""h*z""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(true), new(true), new(true), new(false) });
    }

    [Test]
    public async Task Like_QuestionMatchesSingleChar()
    {
        var code = @"
            Debug.Print ""hello"" Like ""h?llo""
            Debug.Print ""hello"" Like ""h?lo""
            Debug.Print ""hello"" Like ""?????""
            Debug.Print ""hello"" Like ""????""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(true), new(false), new(true), new(false) });
    }

    [Test]
    public async Task Like_HashMatchesSingleDigit()
    {
        var code = @"
            Debug.Print ""a1b"" Like ""a#b""
            Debug.Print ""aab"" Like ""a#b""
            Debug.Print ""a12b"" Like ""a##b""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(true), new(false), new(true) });
    }

    [Test]
    public async Task Like_CharListAndRange()
    {
        var code = @"
            Debug.Print ""abc"" Like ""[a-c]bc""
            Debug.Print ""xbc"" Like ""[a-c]bc""
            Debug.Print ""abc"" Like ""[abc]bc""
            Debug.Print ""abc"" Like ""[xyz]bc""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(true), new(false), new(true), new(false) });
    }

    [Test]
    public async Task Like_NegatedCharList()
    {
        var code = @"
            Debug.Print ""abc"" Like ""[!a]bc""
            Debug.Print ""xbc"" Like ""[!a]bc""
            Debug.Print ""abc"" Like ""[!a-c]bc""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(false), new(true), new(false) });
    }

    [Test]
    public async Task Like_NoMatch()
    {
        var code = @"
            Debug.Print ""hello"" Like ""world""
            Debug.Print ""hello"" Like ""h?llo?""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(false), new(false) });
    }

    [Test]
    public async Task Like_CaseSensitiveByDefault()
    {
        var code = @"
            Debug.Print ""abc"" Like ""A*""
            Debug.Print ""abc"" Like ""a*""
            Debug.Print ""ABC"" Like ""[a-z]*""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(false), new(true), new(false) });
    }

    [Test]
    public async Task Like_CaseInsensitiveUnderOptionCompareText()
    {
        var code = @"
            Option Compare Text
            Debug.Print ""abc"" Like ""A*""
            Debug.Print ""ABC"" Like ""[a-z]*""
            Debug.Print ""abc"" Like ""[A-Z]bc""
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(true), new(true), new(true) });
    }

    [Test]
    public async Task Like_NullPropagates()
    {
        var code = @"
            Debug.Print Null Like ""a*""
            Debug.Print ""abc"" Like Null
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { Vb6Value.Null, Vb6Value.Null });
    }

    // ---- Randomize ----

    [Test]
    public async Task Randomize_SeedReproducesSequence()
    {
        var expected = new Random(42);
        var first = expected.NextDouble();
        var second = expected.NextDouble();
        var code = @"
            Randomize 42
            Debug.Print Rnd()
            Debug.Print Rnd()
        ";

        await Run(code);

        AssertDebugLog(new List<Vb6Value> { new(first), new(second) });
    }

    [Test]
    public async Task Randomize_SameSeedGivesSameFirstValue()
    {
        var code = @"
            Randomize 42
            Debug.Print Rnd()
            Randomize 42
            Debug.Print Rnd()
        ";

        await Run(code);

        Assert.That(debug.Count, Is.EqualTo(2));
        Assert.That(debug[0], Is.EqualTo(debug[1]));
    }

    [Test]
    public async Task Randomize_NoArgument_ReturnsValueInRange()
    {
        var code = @"
            Randomize
            Debug.Print Rnd()
        ";

        await Run(code);

        Assert.That(debug.Count, Is.EqualTo(1));
        var value = (double)debug[0].Value!;
        Assert.That(value, Is.GreaterThanOrEqualTo(0.0).And.LessThan(1.0));
    }
}
