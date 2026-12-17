using Andor.Accounts.Application.Planning;
using Andor.Accounts.Contracts.Planning;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

public sealed class PlanningQueriesRepository(AccountsContext context) : IPlanningQueriesRepository
{
    public async Task<List<AssetMovementsSummaryOutput>> GetAssetMovementSummariesAsync(
        AccountId accountId, int year, IReadOnlyList<AssetMovementQueryItem> assets, CancellationToken cancellationToken)
    {
        if (assets.Count == 0)
        {
            return [];
        }

        var assetIds = assets.Select(a => a.AssetId).Distinct().ToList();
        var movements = await context.Set<FinancialMovement>()
            .AsNoTracking()
            .Where(m => m.AccountId == accountId
                && !m.IsDeleted
                && m.AssetId != null
                && assetIds.Contains(m.AssetId.Value))
            .Select(m => new { AssetId = m.AssetId!.Value, m.Date, m.Value, m.Status })
            .ToListAsync(cancellationToken);

        var byAsset = movements.GroupBy(x => x.AssetId).ToDictionary(g => g.Key, g => g.ToList());
        var yearStart = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var yearEnd = new DateTime(year + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        return assets.Select(item =>
        {
            if (!byAsset.TryGetValue(item.AssetId, out var list))
            {
                return new AssetMovementsSummaryOutput(item.AssetId, 0m, 0m, 0);
            }

            var valueDateStart = item.ValueDate.ToDateTime(TimeOnly.MinValue);
            var sumSince = list
                .Where(m => m.Status == MovementStatus.Accomplished && m.Date >= valueDateStart)
                .Sum(m => m.Value);
            var yearTotal = list
                .Where(m => m.Status == MovementStatus.Accomplished && m.Date >= yearStart && m.Date < yearEnd)
                .Sum(m => m.Value);

            return new AssetMovementsSummaryOutput(
                item.AssetId,
                decimal.Round(sumSince, 2),
                decimal.Round(yearTotal, 2),
                list.Count);
        }).ToList();
    }

    public async Task<List<FinancialMovement>> GetGoalMovementsAsync(
        AccountId accountId, Guid goalId, CancellationToken cancellationToken)
        => await context.Set<FinancialMovement>()
            .AsNoTracking()
            .Include(m => m.SubCategory).ThenInclude(s => s!.Category)
            .Include(m => m.PaymentMethod)
            .Where(m => m.AccountId == accountId && !m.IsDeleted && m.GoalId == goalId)
            .OrderByDescending(m => m.Date)
            .ToListAsync(cancellationToken);

    public async Task<Guid?> GetFirstActivePaymentMethodIdAsync(AccountId accountId, CancellationToken cancellationToken)
    {
        var link = await context.Set<AccountPaymentMethod>()
            .AsNoTracking()
            .Include(x => x.PaymentMethod)
            .Where(x => x.AccountId == accountId && x.PaymentMethod != null && !x.PaymentMethod.IsDeleted)
            .OrderBy(x => x.PaymentMethod!.Name)
            .FirstOrDefaultAsync(cancellationToken);

        return link?.PaymentMethodId.Value;
    }

    public async Task ClearAssetReferencesAsync(AccountId accountId, Guid assetId, CancellationToken cancellationToken)
    {
        var movements = await context.Set<FinancialMovement>()
            .Where(m => m.AccountId == accountId && m.AssetId == assetId)
            .ToListAsync(cancellationToken);
        foreach (var m in movements)
        {
            m.ClearAssetId();
        }

        if (movements.Count > 0)
        {
            await context.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task ClearGoalReferencesAsync(AccountId accountId, Guid goalId, CancellationToken cancellationToken)
    {
        var movements = await context.Set<FinancialMovement>()
            .Where(m => m.AccountId == accountId && m.GoalId == goalId)
            .ToListAsync(cancellationToken);
        foreach (var m in movements)
        {
            m.ClearGoalId();
        }

        if (movements.Count > 0)
        {
            await context.SaveChangesAsync(cancellationToken);
        }
    }
}
