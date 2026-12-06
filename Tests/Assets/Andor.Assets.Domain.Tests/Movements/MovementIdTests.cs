using Andor.Assets.Domain.Investments.Movements.ValueObjects;

namespace Andor.Assets.Domain.Tests.Movements;

public class MovementIdTests
{
    [Fact]
    public void New_ShouldGenerateDistinctNonEmptyIds()
    {
        var first = MovementId.New();
        var second = MovementId.New();

        first.Value.Should().NotBe(Guid.Empty);
        first.Should().NotBe(second);
    }

    [Fact]
    public void Load_WithGuidText_ShouldKeepTheValue()
    {
        var guid = Guid.NewGuid();

        var id = MovementId.Load(guid.ToString());

        id.Value.Should().Be(guid);
        id.ToString().Should().Be(guid.ToString());
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("")]
    public void Load_WithInvalidText_ShouldThrow(string text)
    {
        var act = () => MovementId.Load(text);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Load_WithEmptyGuid_ShouldThrow()
    {
        var act = () => MovementId.Load(Guid.Empty);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Load_WithGuid_ShouldRoundTripThroughImplicitConversions()
    {
        var guid = Guid.NewGuid();

        MovementId id = guid;
        Guid back = id;

        id.Should().Be(MovementId.Load(guid));
        back.Should().Be(guid);
    }

}
