using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Foundation.Api.Tests.Domain;

public class YearTests
{
    [Theory]
    [InlineData(1950)]
    [InlineData(2024)]
    [InlineData(2100)]
    public void New_WithAYearInTheAllowedRange_KeepsIt(int value)
    {
        Year.New(value).Value.Should().Be(value);
    }

    [Theory]
    [InlineData(1949)]
    [InlineData(0)]
    [InlineData(9999)]
    public void New_OutsideTheAllowedRange_Throws(int value)
    {
        var act = () => Year.New(value);

        act.Should().Throw<Exception>();
    }

    [Fact]
    public void Load_FromText_ParsesTheNumber()
    {
        Year.Load("2030").Value.Should().Be(2030);
    }

    [Fact]
    public void Load_FromTextThatIsNotANumber_Throws()
    {
        var act = () => Year.Load("next year");

        act.Should().Throw<ArgumentException>().WithParameterName("value");
    }

    [Fact]
    public void Load_FromNumber_ValidatesTheRange()
    {
        Year.Load(2001).Value.Should().Be(2001);
        var act = () => Year.Load(1900);
        act.Should().Throw<Exception>();
    }

    [Fact]
    public void ImplicitConversions_RoundTripAndPrint()
    {
        Year year = 2025;
        int number = year;

        number.Should().Be(2025);
        year.ToString().Should().Be("2025");
    }
}
