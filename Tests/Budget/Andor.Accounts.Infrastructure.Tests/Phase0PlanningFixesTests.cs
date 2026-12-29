using Andor.Accounts.Application.Planning;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using FluentAssertions;
using Moq;

namespace Andor.Accounts.Infrastructure.Tests;

public sealed class Phase0PlanningFixesTests
{
    private static readonly CancellationToken Token = CancellationToken.None;

    [Fact]
    public async Task B04_TaskMovementRoleBackfillRunner_AssignsExpenseOnlyToNonInvestmentTaskMovements()
    {
        var accountId = AccountId.New();
        var carAssetId = Guid.NewGuid();
        var etfAssetId = Guid.NewGuid();
        var carMovementId = Guid.NewGuid();
        var etfMovementId = Guid.NewGuid();

        var queries = new Mock<IPlanningQueriesRepository>();
        queries.Setup(x => x.GetUnassignedTaskAssetMovementsAsync(Token))
            .ReturnsAsync(
            [
                new UnassignedTaskAssetMovement(carMovementId, accountId, carAssetId),
                new UnassignedTaskAssetMovement(etfMovementId, accountId, etfAssetId),
            ]);

        IReadOnlyCollection<Guid>? updatedIds = null;
        queries.Setup(x => x.AssignRoleToTaskMovementsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), AssetMovementRole.Expense, Token))
            .Callback<IReadOnlyCollection<Guid>, AssetMovementRole, CancellationToken>((ids, _, _) => updatedIds = ids)
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, AssetMovementRole _, CancellationToken _) => ids.Count);

        var lookup = new Mock<IAssetTypeLookup>();
        lookup.Setup(x => x.GetInvestmentAssetIdsAsync(accountId.Value, It.IsAny<IReadOnlyCollection<Guid>>(), Token))
            .ReturnsAsync(new HashSet<Guid> { etfAssetId });

        var runner = new TaskMovementRoleBackfillRunner(queries.Object, lookup.Object);
        var result = await runner.RunAsync(Token);

        result.UpdatedCount.Should().Be(1);
        result.SkippedInvestments.Should().Be(1);
        updatedIds.Should().BeEquivalentTo([carMovementId]);
    }
}
