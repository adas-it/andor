using Andor.Assets.Domain.Investments.Areas;
using Andor.Assets.Domain.Investments.Areas.ValueObjects;

namespace Andor.Assets.Domain.Tests.Areas;

public class AreaTests
{
    [Fact]
    public async Task NewAsync_ShouldCreateAreaWithTheCreatorAsOnlyMember()
    {
        var id = AreaId.New();
        var userId = Guid.NewGuid();

        var (result, area) = await Area.NewAsync(id, "Fixed income", userId, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        area.Should().NotBeNull();
        area!.Id.Should().Be(id);
        area.Name.Value.Should().Be("Fixed income");
        area.Members.Should().Equal(userId);
        area.Tickers.Should().BeEmpty();
        area.IsDeleted.Should().BeFalse();
        area.Events.Should().BeEmpty();
    }

    [Fact]
    public void Empty_ShouldHaveNoNameMembersOrTickers()
    {
        var area = Area.Empty;

        area.Name.Value.Should().BeNullOrEmpty();
        area.Members.Should().BeEmpty();
        area.Tickers.Should().BeEmpty();
    }
}
