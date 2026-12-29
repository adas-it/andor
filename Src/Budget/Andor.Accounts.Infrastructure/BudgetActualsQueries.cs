using Andor.Accounts.Application.Budgets;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

/// <summary>Two aggregations per (subcategory, month): simple movements by their value, split ones by their lines.</summary>
public sealed class BudgetActualsQueries(AccountsContext context) : IBudgetActualsQueries
{
    /// <summary>Shared filter for counting movements in a year (realized and planned); reused by <see cref="BudgetPaymentsQueries"/>.</summary>
    internal static IQueryable<FinancialMovement> CountingMovements(
        AccountsContext context,
        AccountId account,
        DateTime start,
        DateTime end)
        => context.Set<FinancialMovement>().AsNoTracking()
            .Where(x => x.AccountId == account && !x.IsDeleted && x.Date >= start && x.Date < end && x.PaymentMethod != null)
            .CountsInResult();

    /// <summary>Signed amount of a simple (non-split) movement: cashback and expense offsets subtract; loan principal is excluded.</summary>
    internal static decimal SignedSimpleAmount(decimal value, decimal? principalValue, bool isCashbackCredit, bool offsetsExpense)
        => isCashbackCredit || offsetsExpense ? -value : value - (principalValue ?? 0m);

    public async Task<IReadOnlyList<ActualAmount>> ByMonthAsync(Guid accountId, int year, CancellationToken cancellationToken)
    {
        var account = AccountId.Load(accountId);
        var start = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = start.AddYears(1);
        var realized = MovementStatus.Accomplished;

        var movements = CountingMovements(context, account, start, end)
            .Where(x => x.Status == realized);

        var simple = await movements
            .Where(x => x.SubCategoryId != null)
            .GroupBy(x => new { SubCategoryId = x.SubCategoryId!, x.Date.Month })
            // a cashback credit takes from the spending of its subcategory (same rule as SignedSimpleAmount)
            .Select(g => new { g.Key.SubCategoryId, g.Key.Month, Amount = g.Sum(x => x.IsCashbackCredit || x.OffsetsExpense ? -x.Value : x.Value - (x.PrincipalValue ?? 0)) })
            .ToListAsync(cancellationToken);

        // a movement has a subcategory or lines, never both: only the movements without a subcategory can have lines
        var split = await movements
            .Where(x => x.SubCategoryId == null)
            .SelectMany(x => x.Lines.Select(l => new { l.SubCategoryId, x.Date.Month, l.Value }))
            .GroupBy(x => new { x.SubCategoryId, x.Month })
            .Select(g => new { g.Key.SubCategoryId, g.Key.Month, Amount = g.Sum(x => x.Value) })
            .ToListAsync(cancellationToken);

        return simple.Select(x => new ActualAmount(x.SubCategoryId.GetValueOrDefault().Value, x.Month, x.Amount))
            .Concat(split.Select(x => new ActualAmount(x.SubCategoryId.Value, x.Month, x.Amount)))
            .GroupBy(x => (x.SubCategoryId, x.Month))
            .Select(g => new ActualAmount(g.Key.SubCategoryId, g.Key.Month, g.Sum(x => x.Amount)))
            .ToList();
    }
}
