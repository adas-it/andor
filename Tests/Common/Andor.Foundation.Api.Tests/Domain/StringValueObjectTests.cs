using ValueText = Andor.Foundation.Domain.ValuesObjects.Value;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Foundation.Api.Tests.Domain;

public class StringValueObjectTests
{
    [Fact]
    public void Name_TrimsTheValueAndConvertsToString()
    {
        Name name = "  Groceries  ";
        string? text = name;

        text.Should().Be("Groceries");
        name.ToString().Should().Be("Groceries");
        name.HasValue.Should().BeTrue();
        name.GetValueOrNull().Should().Be("Groceries");
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("  ab  ")]
    public void Name_ShorterThanTheMinimum_Throws(string value)
    {
        var act = () => new Name(value);

        act.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*Name must be between 3 and 70*");
    }

    [Fact]
    public void Name_LongerThanTheMaximum_Throws()
    {
        var act = () => new Name(new string('a', Name.MaxLength + 1));

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Name_AtTheMaximum_IsAccepted()
    {
        new Name(new string('a', Name.MaxLength)).Value.Should().HaveLength(Name.MaxLength);
    }

    private sealed record Probe(string? Raw) : StringValueObject(Raw, 1, 5, "Probe");

    [Fact]
    public void NullInput_LeavesTheValueUnset()
    {
        var probe = new Probe(null);

        probe.HasValue.Should().BeFalse();
        probe.GetValueOrNull().Should().BeNull();
        probe.ToString().Should().BeEmpty();
    }

    [Fact]
    public void BoundsAreCheckedAfterTrimming()
    {
        new Probe(" abcde ").Value.Should().Be("abcde");

        var act = () => new Probe("abcdef");

        act.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*Probe must be between 1 and 5*");
    }

    [Fact]
    public void Name_Empty_IsAnEmptyValue()
    {
        Name.Empty.Value.Should().BeEmpty();
        Name.Empty.HasValue.Should().BeTrue();
    }

    [Fact]
    public void Name_ComparesIgnoringCase()
    {
        var upper = new Name("RENT");
        var lower = new Name("rent");

        upper.Equals(lower).Should().BeTrue();
        upper.GetHashCode().Should().Be(lower.GetHashCode());
        upper.Equals(new Name("food")).Should().BeFalse();
        upper.Equals((Name?)null).Should().BeFalse();
    }

    [Fact]
    public void Name_ConvertingANullName_GivesNull()
    {
        Name? missing = null;
        string? text = missing;

        text.Should().BeNull();
    }

    [Fact]
    public void Value_AcceptsOneToTwoThousandFiveHundredCharacters()
    {
        new ValueText("x").Value.Should().Be("x");
        new ValueText(new string('x', ValueText.MaxLength)).Value.Should().HaveLength(ValueText.MaxLength);

        var empty = () => new ValueText("   ");
        var tooLong = () => new ValueText(new string('x', ValueText.MaxLength + 1));

        empty.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*Value must be between 1 and 2500*");
        tooLong.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Value_ComparesIgnoringCaseAndConverts()
    {
        ValueText first = "Alpha";
        string? text = first;

        first.Equals(new ValueText("ALPHA")).Should().BeTrue();
        first.GetHashCode().Should().Be(new ValueText("alpha").GetHashCode());
        first.Equals(new ValueText("beta")).Should().BeFalse();
        first.Equals((ValueText?)null).Should().BeFalse();
        text.Should().Be("Alpha");
        ValueText.Empty.Value.Should().BeEmpty();
        string? none = (ValueText?)null;
        none.Should().BeNull();
    }

    [Fact]
    public void Description_AcceptsEmptyUpToTwoHundredFiftyCharacters()
    {
        new Description("").Value.Should().BeEmpty();
        new Description(new string('d', Description.MaxLength)).Value.Should().HaveLength(Description.MaxLength);

        var tooLong = () => new Description(new string('d', Description.MaxLength + 1));

        tooLong.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*Description must be between 0 and 250*");
    }

    [Fact]
    public void Description_ConvertsAndComparesWithANameIgnoringCase()
    {
        Description description = "  Monthly rent ";
        string? text = description;

        text.Should().Be("Monthly rent");
        description.Equals(new Name("MONTHLY RENT")).Should().BeTrue();
        description.Equals((Name?)null).Should().BeFalse();
        description.Equals(new Name("Other")).Should().BeFalse();
        description.GetHashCode().Should().Be(new Description("monthly rent").GetHashCode());
        Description.Empty.Value.Should().BeEmpty();
        string? none = (Description?)null;
        none.Should().BeNull();
    }
}
