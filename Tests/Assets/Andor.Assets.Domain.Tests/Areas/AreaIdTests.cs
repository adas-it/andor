using Andor.Assets.Domain.Investments.Areas.ValueObjects;

namespace Andor.Assets.Domain.Tests.Areas;

public class AreaIdTests
{
    [Fact]
    public void New_ShouldGenerateDistinctNonEmptyIds()
    {
        var first = AreaId.New();
        var second = AreaId.New();

        first.Value.Should().NotBe(Guid.Empty);
        first.Should().NotBe(second);
    }

    [Fact]
    public void Load_WithGuidText_ShouldKeepTheValue()
    {
        var guid = Guid.NewGuid();

        var id = AreaId.Load(guid.ToString());

        id.Value.Should().Be(guid);
        id.ToString().Should().Be(guid.ToString());
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("")]
    public void Load_WithInvalidText_ShouldThrow(string text)
    {
        var act = () => AreaId.Load(text);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Load_WithEmptyGuid_ShouldThrow()
    {
        var act = () => AreaId.Load(Guid.Empty);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Load_WithGuid_ShouldRoundTripThroughImplicitConversions()
    {
        var guid = Guid.NewGuid();

        AreaId id = guid;
        Guid back = id;

        id.Should().Be(AreaId.Load(guid));
        back.Should().Be(guid);
    }

    [Fact]
    public void Empty_ShouldHoldTheEmptyGuid()
    {
        AreaId.Empty.Value.Should().Be(Guid.Empty);
    }
}
