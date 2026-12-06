using Andor.Assets.Domain.Investments.Tickers.ValueObjects;

namespace Andor.Assets.Domain.Tests.Tickers;

public class TickerIdTests
{
    [Fact]
    public void New_ShouldGenerateDistinctNonEmptyIds()
    {
        var first = TickerId.New();
        var second = TickerId.New();

        first.Value.Should().NotBe(Guid.Empty);
        first.Should().NotBe(second);
    }

    [Fact]
    public void Load_WithGuidText_ShouldKeepTheValue()
    {
        var guid = Guid.NewGuid();

        var id = TickerId.Load(guid.ToString());

        id.Value.Should().Be(guid);
        id.ToString().Should().Be(guid.ToString());
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("")]
    public void Load_WithInvalidText_ShouldThrow(string text)
    {
        var act = () => TickerId.Load(text);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Load_WithEmptyGuid_ShouldThrow()
    {
        var act = () => TickerId.Load(Guid.Empty);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Load_WithGuid_ShouldRoundTripThroughImplicitConversions()
    {
        var guid = Guid.NewGuid();

        TickerId id = guid;
        Guid back = id;

        id.Should().Be(TickerId.Load(guid));
        back.Should().Be(guid);
    }

}
