using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Foundation.Api.Tests.Domain;

public class MonthTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(12)]
    public void New_WithAValidMonth_KeepsIt(int value)
    {
        Month.New(value).Value.Should().Be(value);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    [InlineData(-1)]
    public void New_OutsideOneToTwelve_Throws(int value)
    {
        var act = () => Month.New(value);

        act.Should().Throw<Exception>();
    }

    [Fact]
    public void Load_FromText_ParsesTheNumber()
    {
        Month.Load("7").Value.Should().Be(7);
    }

    [Fact]
    public void Load_FromTextThatIsNotANumber_Throws()
    {
        var act = () => Month.Load("july");

        act.Should().Throw<ArgumentException>().WithParameterName("value");
    }

    [Fact]
    public void Load_FromNumber_ValidatesTheRange()
    {
        Month.Load(3).Value.Should().Be(3);
        var act = () => Month.Load(14);
        act.Should().Throw<Exception>();
    }

    [Fact]
    public void ImplicitConversions_RoundTripAndPrint()
    {
        Month month = 9;
        int number = month;

        number.Should().Be(9);
        month.ToString().Should().Be("9");
    }
}
