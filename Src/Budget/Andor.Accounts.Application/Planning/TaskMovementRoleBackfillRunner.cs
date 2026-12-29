using Andor.Accounts.Domain.FinancialMovements;

namespace Andor.Accounts.Application.Planning;

/// <summary>
/// Resolves which assets are investments (AssetType.Investment = 1) so task movements linked to
/// non-investment assets can be backfilled with role Expense while investment ones remain contributions.
/// </summary>
public interface IAssetTypeLookup
{
    Task<IReadOnlySet<Guid>?> GetInvestmentAssetIdsAsync(
        Guid accountId,
        IReadOnlyCollection<Guid> assetIds,
        CancellationToken cancellationToken);
}

public sealed record TaskMovementRoleBackfillResult(int UpdatedCount, int SkippedInvestments, int SkippedAccounts);

/// <summary>
/// One-off idempotent runner for B-04 (section 9.1 of Planning v2):
/// Movements created by a task (<c>OriginDetail == "Task"</c>) with an <c>AssetId</c> and no <c>AssetRole</c>
/// get role <see cref="AssetMovementRole.Expense"/> when the asset is not an Investment.
/// Investment movements stay without a role (they count as contributions).
/// </summary>
public sealed class TaskMovementRoleBackfillRunner(
    IPlanningQueriesRepository queries,
    IAssetTypeLookup assetTypeLookup)
{
    public async Task<TaskMovementRoleBackfillResult> RunAsync(CancellationToken cancellationToken)
    {
        var candidates = await queries.GetUnassignedTaskAssetMovementsAsync(cancellationToken);
        if (candidates.Count == 0)
        {
            return new TaskMovementRoleBackfillResult(0, 0, 0);
        }

        var updated = 0;
        var skippedInvestments = 0;
        var skippedAccounts = 0;

        foreach (var group in candidates.GroupBy(x => x.AccountId.Value))
        {
            var assetIds = group.Select(x => x.AssetId).Distinct().ToList();
            var investmentIds = await assetTypeLookup.GetInvestmentAssetIdsAsync(group.Key, assetIds, cancellationToken);
            if (investmentIds is null)
            {
                skippedAccounts++;
                continue;
            }

            var toMarkExpense = new List<Guid>();
            foreach (var item in group)
            {
                if (investmentIds.Contains(item.AssetId))
                {
                    skippedInvestments++;
                }
                else
                {
                    toMarkExpense.Add(item.MovementId);
                }
            }

            if (toMarkExpense.Count > 0)
            {
                updated += await queries.AssignRoleToTaskMovementsAsync(toMarkExpense, AssetMovementRole.Expense, cancellationToken);
            }
        }

        return new TaskMovementRoleBackfillResult(updated, skippedInvestments, skippedAccounts);
    }
}
