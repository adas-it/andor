using Andor.Accounts.Application.Planning;
using Andor.Accounts.Contracts.Planning;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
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
            .Select(m => new { AssetId = m.AssetId!.Value, m.AssetRole, m.Date, m.Value, m.Status, m.Type })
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

            var accomplished = list.Where(m => m.Status == MovementStatus.Accomplished).ToList();

            var contributionsSince = accomplished
                .Where(m => DateOnly.FromDateTime(m.Date) > item.ValueDate && (m.AssetRole is null or AssetMovementRole.Contribution))
                .Sum(m => m.Type == MovementType.MoneyDeposit ? -m.Value : m.Value);
            var debtPaymentsSince = accomplished
                .Where(m => DateOnly.FromDateTime(m.Date) > item.ValueDate && m.AssetRole == AssetMovementRole.DebtPayment)
                .Sum(m => m.Value);
            var yearContributions = accomplished
                .Where(m => m.Date >= yearStart && m.Date < yearEnd && (m.AssetRole is null or AssetMovementRole.Contribution))
                .Sum(m => m.Type == MovementType.MoneyDeposit ? -m.Value : m.Value);
            var yearExpenses = accomplished
                .Where(m => m.Date >= yearStart && m.Date < yearEnd && (m.AssetRole is AssetMovementRole.Expense or AssetMovementRole.DebtPayment))
                .Sum(m => m.Value);
            var acquisitionTotal = accomplished
                .Where(m => m.AssetRole == AssetMovementRole.Acquisition)
                .Sum(m => m.Value);
            var loanDisbursementTotal = accomplished
                .Where(m => m.AssetRole == AssetMovementRole.LoanDisbursement)
                .Sum(m => m.Value);

            return new AssetMovementsSummaryOutput(
                item.AssetId,
                decimal.Round(contributionsSince, 2),
                decimal.Round(yearContributions, 2),
                list.Count,
                decimal.Round(debtPaymentsSince, 2),
                decimal.Round(yearExpenses, 2),
                decimal.Round(acquisitionTotal, 2),
                decimal.Round(loanDisbursementTotal, 2));
        }).ToList();
    }

    public async Task<List<FinancialMovement>> GetAssetMovementsAsync(
        AccountId accountId, Guid assetId, CancellationToken cancellationToken)
        => await context.Set<FinancialMovement>()
            .AsNoTracking()
            .Include(m => m.SubCategory).ThenInclude(s => s!.Category)
            .Include(m => m.PaymentMethod)
            .Include(m => m.Lines).ThenInclude(l => l.SubCategory).ThenInclude(s => s!.Category)
            .Where(m => m.AccountId == accountId && !m.IsDeleted && m.AssetId == assetId)
            .OrderByDescending(m => m.Date)
            .ToListAsync(cancellationToken);

    public async Task<int> LinkMovementsToAssetAsync(
        AccountId accountId, Guid assetId, IReadOnlyList<Guid> movementIds, AssetMovementRole role, CancellationToken cancellationToken)
    {
        if (movementIds.Count == 0)
        {
            return 0;
        }

        var ids = movementIds.Distinct().Select(FinancialMovementId.Load).ToList();
        var movements = await context.Set<FinancialMovement>()
            .Where(m => m.AccountId == accountId && !m.IsDeleted && ids.Contains(m.Id))
            .ToListAsync(cancellationToken);

        foreach (var m in movements)
        {
            m.LinkToAsset(assetId, role);
        }

        if (movements.Count > 0)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return movements.Count;
    }

    public async Task<int> UnlinkMovementsFromAssetAsync(
        AccountId accountId, Guid assetId, IReadOnlyList<Guid> movementIds, CancellationToken cancellationToken)
    {
        if (movementIds.Count == 0)
        {
            return 0;
        }

        var ids = movementIds.Distinct().Select(FinancialMovementId.Load).ToList();
        var movements = await context.Set<FinancialMovement>()
            .Where(m => m.AccountId == accountId && !m.IsDeleted && m.AssetId == assetId && ids.Contains(m.Id))
            .ToListAsync(cancellationToken);

        foreach (var m in movements)
        {
            m.ClearAssetId();
        }

        if (movements.Count > 0)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return movements.Count;
    }

    public async Task<List<FinancialMovement>> SearchMovementsForPlanningAsync(
        AccountId accountId, string? query, int? year, int? month, bool unlinkedOnly, CancellationToken cancellationToken)
    {
        var q = context.Set<FinancialMovement>()
            .AsNoTracking()
            .Include(m => m.SubCategory).ThenInclude(s => s!.Category)
            .Include(m => m.PaymentMethod)
            .Include(m => m.Lines).ThenInclude(l => l.SubCategory).ThenInclude(s => s!.Category)
            .Where(m => m.AccountId == accountId && !m.IsDeleted);

        if (unlinkedOnly)
        {
            q = q.Where(m => m.AssetId == null);
        }

        if (year is { } y)
        {
            var start = month is >= 1 and <= 12
                ? new DateTime(y, month.Value, 1, 0, 0, 0, DateTimeKind.Utc)
                : new DateTime(y, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var end = month is >= 1 and <= 12
                ? start.AddMonths(1)
                : start.AddYears(1);
            q = q.Where(m => m.Date >= start && m.Date < end);
        }

        // Encrypted columns (Name/Description) are decrypted in memory; fetch a bounded recent window and filter if query is provided.
        var rows = await q.OrderByDescending(m => m.Date).Take(string.IsNullOrWhiteSpace(query) ? 50 : 300).ToListAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim();
            rows = rows.Where(m =>
                (m.Name?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                || (m.Description?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                || (m.SubCategory?.Name.Value.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                || (m.SubCategory?.Category?.Name.Value.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false))
                .Take(50)
                .ToList();
        }

        return rows;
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

    public async Task<Guid?> GetFirstActiveNonCreditPaymentMethodIdAsync(AccountId accountId, CancellationToken cancellationToken)
    {
        var link = await context.Set<AccountPaymentMethod>()
            .AsNoTracking()
            .Include(x => x.PaymentMethod)
            .Where(x => x.AccountId == accountId
                && x.PaymentMethod != null
                && !x.PaymentMethod.IsDeleted
                && x.PaymentMethod.Kind != PaymentMethodKind.Credit
                && x.PaymentMethod.Kind != PaymentMethodKind.InvoicePayment)
            .OrderBy(x => x.PaymentMethod!.Name)
            .FirstOrDefaultAsync(cancellationToken);

        return link?.PaymentMethodId.Value;
    }

    public async Task<bool> IsActiveNonCreditPaymentMethodAsync(AccountId accountId, Guid paymentMethodId, CancellationToken cancellationToken)
    {
        var pmId = PaymentMethodId.Load(paymentMethodId);
        return await context.Set<AccountPaymentMethod>()
            .AsNoTracking()
            .Include(x => x.PaymentMethod)
            .AnyAsync(x => x.AccountId == accountId
                && x.PaymentMethodId == pmId
                && x.PaymentMethod != null
                && !x.PaymentMethod.IsDeleted
                && x.PaymentMethod.Kind != PaymentMethodKind.Credit
                && x.PaymentMethod.Kind != PaymentMethodKind.InvoicePayment, cancellationToken);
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

    public async Task<List<UnassignedTaskAssetMovement>> GetUnassignedTaskAssetMovementsAsync(CancellationToken cancellationToken)
        => await context.Set<FinancialMovement>()
            .AsNoTracking()
            .Where(m => !m.IsDeleted
                && m.OriginDetail == "Task"
                && m.AssetId != null
                && m.AssetRole == null)
            .Select(m => new UnassignedTaskAssetMovement(m.Id.Value, m.AccountId, m.AssetId!.Value))
            .ToListAsync(cancellationToken);

    public async Task<int> AssignRoleToTaskMovementsAsync(
        IReadOnlyCollection<Guid> movementIds, AssetMovementRole role, CancellationToken cancellationToken)
    {
        if (movementIds.Count == 0)
        {
            return 0;
        }

        var ids = movementIds.Distinct().Select(FinancialMovementId.Load).ToList();
        var movements = await context.Set<FinancialMovement>()
            .Where(m => !m.IsDeleted && m.AssetId != null && m.AssetRole == null && ids.Contains(m.Id))
            .ToListAsync(cancellationToken);

        foreach (var m in movements)
        {
            m.LinkToAsset(m.AssetId!.Value, role);
        }

        if (movements.Count > 0)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return movements.Count;
    }

    public Task<FinancialMovement?> GetMovementForPlanningAsync(AccountId accountId, Guid movementId, CancellationToken cancellationToken)
        => context.Set<FinancialMovement>()
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.AccountId == accountId && m.Id == FinancialMovementId.Load(movementId) && !m.IsDeleted, cancellationToken);

    public async Task<FinancialMovement?> FindMatchingExpenseMovementAsync(
        AccountId accountId, decimal amount, DateOnly dueDate, Guid subCategoryId, CancellationToken cancellationToken)
    {
        var minDate = dueDate.AddDays(-15).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var maxDate = dueDate.AddDays(15).ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);
        var tolerance = Math.Max(amount * 0.10m, 1.00m);
        var minAmount = amount - tolerance;
        var maxAmount = amount + tolerance;
        var subId = SubCategoryId.Load(subCategoryId);

        var candidates = await context.Set<FinancialMovement>()
            .AsNoTracking()
            .Where(m => m.AccountId == accountId
                && !m.IsDeleted
                && m.Status == MovementStatus.Accomplished
                && m.Type == MovementType.MoneySpending
                && m.SubCategoryId == subId
                && m.AssetId == null
                && m.GoalId == null
                && m.PlanningTaskId == null
                && m.Date >= minDate && m.Date <= maxDate
                && m.Value >= minAmount && m.Value <= maxAmount)
            .ToListAsync(cancellationToken);

        return candidates
            .OrderBy(m => Math.Abs((DateOnly.FromDateTime(m.Date).DayNumber) - dueDate.DayNumber))
            .ThenBy(m => Math.Abs(m.Value - amount))
            .FirstOrDefault();
    }

    public async Task LinkExistingMovementToTaskAsync(
        AccountId accountId, Guid movementId, Guid planningTaskId, Guid? assetId, AssetMovementRole? assetRole, Guid? goalId, CancellationToken cancellationToken)
    {
        var movement = await context.Set<FinancialMovement>()
            .FirstOrDefaultAsync(m => m.AccountId == accountId && m.Id == FinancialMovementId.Load(movementId) && !m.IsDeleted, cancellationToken);
        if (movement is null)
        {
            return;
        }

        movement.SetPlanningTaskId(planningTaskId);
        if (assetId.HasValue)
        {
            movement.LinkToAsset(assetId.Value, assetRole ?? AssetMovementRole.Expense);
        }
        else if (goalId.HasValue)
        {
            movement.ClearAssetId();
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task UnlinkMovementFromTaskAsync(AccountId accountId, Guid movementId, CancellationToken cancellationToken)
    {
        var movement = await context.Set<FinancialMovement>()
            .FirstOrDefaultAsync(m => m.AccountId == accountId && m.Id == FinancialMovementId.Load(movementId) && !m.IsDeleted, cancellationToken);
        if (movement is null)
        {
            return;
        }

        movement.SetPlanningTaskId(null);
        movement.ClearAssetId();
        movement.ClearGoalId();
        await context.SaveChangesAsync(cancellationToken);
    }
}
