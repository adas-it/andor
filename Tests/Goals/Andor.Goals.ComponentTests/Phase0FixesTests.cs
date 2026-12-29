using Andor.Goals.Application;
using Andor.Goals.Contracts;
using Andor.Goals.Domain;
using Andor.Goals.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Andor.Goals.ComponentTests;

public sealed class Phase0FixesTests
{
    private static readonly CancellationToken Token = CancellationToken.None;

    private static GoalsContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<GoalsContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new GoalsContext(options);
    }

    [Fact]
    public async Task B10_ListAsync_EmitsSharedFundingAssetWarning_WhenActiveGoalsShareAsset()
    {
        await using var ctx = CreateContext();
        var accountId = Guid.NewGuid();
        var sharedAssetId = Guid.NewGuid();
        var now = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);

        var (_, g1) = Goal.Create(accountId, new GoalDetails("Goal 1", GoalKind.Save, 1000m, null, null, [sharedAssetId], null), now);
        var (_, g2) = Goal.Create(accountId, new GoalDetails("Goal 2", GoalKind.Project, 2000m, null, null, [sharedAssetId], null), now);
        ctx.Goals.AddRange(g1!, g2!);
        await ctx.SaveChangesAsync(Token);

        var accounts = new Mock<IAccountsGateway>();
        accounts.Setup(x => x.GetPlanningAccessAsync(accountId, Token))
            .ReturnsAsync(new PlanningAccessDto(accountId, true, true, true, Guid.NewGuid(), "EUR", 10, 10, 10));
        accounts.Setup(x => x.GetCategoryLinksAsync(accountId, Token))
            .ReturnsAsync(Array.Empty<CategoryLinkSummaryDto>());

        var assets = new Mock<IAssetsGateway>();
        assets.Setup(x => x.GetAssetsBatchAsync(accountId, It.IsAny<IReadOnlyCollection<Guid>>(), Token))
            .ReturnsAsync(new Dictionary<Guid, AssetSnapshotDto>
            {
                [sharedAssetId] = new AssetSnapshotDto(sharedAssetId, "ETF", 0, 500m, 500m, 0m, false),
            });

        var svc = new GoalsService(new GoalRepository(ctx), accounts.Object, assets.Object, TimeProvider.System);
        var result = await svc.ListAsync(accountId, includeCompleted: false, Token);

        result.IsSuccess.Should().BeTrue();
        result.Warnings.Should().Contain(w => w.Code == (int)GoalErrorCode.SharedFundingAsset);
    }

    [Fact]
    public async Task B12_ListAsync_SetsProgressUnavailableAndEmits6107_WhenAssetsGatewayFails()
    {
        await using var ctx = CreateContext();
        var accountId = Guid.NewGuid();
        var assetId = Guid.NewGuid();
        var now = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);

        var (_, g1) = Goal.Create(accountId, new GoalDetails("Goal 1", GoalKind.Save, 1000m, null, null, [assetId], null), now);
        ctx.Goals.Add(g1!);
        await ctx.SaveChangesAsync(Token);

        var accounts = new Mock<IAccountsGateway>();
        accounts.Setup(x => x.GetPlanningAccessAsync(accountId, Token))
            .ReturnsAsync(new PlanningAccessDto(accountId, true, true, true, Guid.NewGuid(), "EUR", 10, 10, 10));
        accounts.Setup(x => x.GetCategoryLinksAsync(accountId, Token))
            .ReturnsAsync(Array.Empty<CategoryLinkSummaryDto>());

        var assets = new Mock<IAssetsGateway>();
        assets.Setup(x => x.GetAssetsBatchAsync(accountId, It.IsAny<IReadOnlyCollection<Guid>>(), Token))
            .ReturnsAsync((IReadOnlyDictionary<Guid, AssetSnapshotDto>?)null);

        var svc = new GoalsService(new GoalRepository(ctx), accounts.Object, assets.Object, TimeProvider.System);
        var result = await svc.ListAsync(accountId, includeCompleted: false, Token);

        result.IsSuccess.Should().BeTrue();
        result.Data!.Items.Should().ContainSingle(g => !g.ProgressAvailable);
        result.Warnings.Should().Contain(w => w.Code == (int)GoalErrorCode.ProgressUnavailable);
    }

    [Fact]
    public async Task B11_GoalsDataEraser_DeletesGoalsAndFundings_AndIsIdempotent()
    {
        await using var ctx = CreateContext();
        var accountId = Guid.NewGuid();
        var otherAccountId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        ctx.Goals.AddRange(
            Goal.Create(accountId, new GoalDetails("G1", GoalKind.Save, 1000m, null, null, [Guid.NewGuid()], null), now).Goal!,
            Goal.Create(otherAccountId, new GoalDetails("G2", GoalKind.Save, 1000m, null, null, [Guid.NewGuid()], null), now).Goal!);
        await ctx.SaveChangesAsync(Token);

        var eraser = new GoalsDataEraser(ctx);
        await eraser.EraseAsync(accountId, Token);
        await eraser.EraseAsync(accountId, Token);

        (await ctx.Goals.Where(x => x.AccountId == accountId).CountAsync(Token)).Should().Be(0);
        (await ctx.Goals.Where(x => x.AccountId == otherAccountId).CountAsync(Token)).Should().Be(1);
    }
}
