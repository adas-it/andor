using Andor.Goals.Application;
using Andor.Goals.Contracts;
using Andor.Goals.Domain;
using Andor.Goals.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Andor.Goals.ComponentTests;

/// <summary>What counts as progress of a goal, by its kind and by what its assets are.</summary>
public class GoalProgressTests
{
    private static readonly Guid AccountId = Guid.NewGuid();
    private static readonly Guid House = Guid.NewGuid();
    private static readonly Guid Savings = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<GoalOutput> ReadAsync(GoalKind kind, Guid? about, Guid[] funding, decimal target = 600m,
        decimal? houseDebt = 127_000m)
    {
        var accounts = new Mock<IAccountsGateway>();
        accounts.Setup(x => x.GetPlanningAccessAsync(AccountId, Token))
            .ReturnsAsync(new PlanningAccessDto(AccountId, true, true, true, Guid.NewGuid(), "EUR", 10, 10, 10));
        accounts.Setup(x => x.GetCategoryLinksAsync(AccountId, Token)).ReturnsAsync([
            new CategoryLinkSummaryDto(Guid.NewGuid(), House, null, 900m, 900m),
            new CategoryLinkSummaryDto(Guid.NewGuid(), Savings, null, 50m, 50m),
        ]);
        accounts.Setup(x => x.GetGoalMovementsAsync(AccountId, It.IsAny<Guid>(), Token))
            .ReturnsAsync([new GoalMovementOutput(Guid.NewGuid(), "Deposit", 150m, new DateOnly(2026, 2, 1), Guid.NewGuid(), "Home", 1)]);
        var assets = new Mock<IAssetsGateway>();
        assets.Setup(x => x.GetAssetsBatchAsync(AccountId, It.IsAny<IReadOnlyCollection<Guid>>(), Token))
            .ReturnsAsync(new Dictionary<Guid, AssetSnapshotDto>
            {
                [House] = new(House, "House", 2, 180_000m, 180_000m, houseDebt, false),
                [Savings] = new(Savings, "Savings", 1, 300m, 300m, null, false),
            });
        var context = new GoalsContext(new DbContextOptionsBuilder<GoalsContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var service = new GoalsService(new GoalRepository(context), accounts.Object, assets.Object, TimeProvider.System);

        var created = await service.CreateAsync(
            new CreateGoalRequest(AccountId, "Goal", (int)kind, target, DateOnly.FromDateTime(DateTime.UtcNow.AddYears(1)), about, funding, null),
            Token);
        var listed = (await service.ListAsync(AccountId, true, Token)).Data!.Items.Single();
        var detail = (await service.GetByIdAsync(AccountId, created.Data!.Id, Token)).Data!.Goal;

        detail.Should().BeEquivalentTo(listed);
        return listed;
    }

    [Theory]
    [InlineData(GoalKind.Project)]
    [InlineData(GoalKind.Save)]
    public async Task AHousePickedAsFunding_IsWhatTheGoalIsAbout_AndItsMovementsCount(GoalKind kind)
    {
        var goal = await ReadAsync(kind, null, [House]);

        goal.CurrentAmount.Should().Be(150m);
        goal.ProgressPercent.Should().Be(25m);
        goal.PaceStatus.Should().NotBe((int)GoalPaceStatus.Completed);
        goal.PlannedMonthly.Should().Be(0m);
        goal.AboutAssetId.Should().Be(House);
        goal.FundingAssetIds.Should().BeEmpty();
    }

    [Fact]
    public async Task OnlyTheSavingsCount_WhenAHouseWasPickedToo()
    {
        var goal = await ReadAsync(GoalKind.Project, null, [House, Savings]);

        goal.CurrentAmount.Should().Be(300m);
        goal.PlannedMonthly.Should().Be(50m);
        goal.FundingAssetIds.Should().Equal(Savings);
    }

    [Fact]
    public async Task PayingOffADebt_CountsWhatWasPaid_AlsoWithTheHouseAsFunding()
    {
        var goal = await ReadAsync(GoalKind.PayOffDebt, null, [House], target: 150_000m);

        goal.CurrentAmount.Should().Be(23_000m);
        goal.PlannedMonthly.Should().Be(900m);
    }

    [Fact]
    public async Task PayingOffADebt_OfAnAssetWithoutOne_HasNoProgress()
        => (await ReadAsync(GoalKind.PayOffDebt, House, [], target: 200_000m, houseDebt: null)).CurrentAmount.Should().Be(0m);
}
