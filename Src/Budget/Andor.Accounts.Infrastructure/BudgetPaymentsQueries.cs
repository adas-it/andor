using Andor.Accounts.Application.Budgets;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.RecurringMovements;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

/// <summary>
/// Loads all data needed by <see cref="BudgetPaymentsService"/> in strictly 2 SQL queries for the whole year:
/// (1) account movements for the year + recurrence occupancy/next-movement rows, (2) active recurrences.
/// </summary>
public sealed class BudgetPaymentsQueries(AccountsContext context) : IBudgetPaymentsQueries
{
    public async Task<BudgetPaymentsData> GetDataAsync(Guid accountId, int year, CancellationToken cancellationToken)
    {
        var account = AccountId.Load(accountId);
        var yearStart = new DateOnly(year, 1, 1);
        var yearEnd = new DateOnly(year, 12, 31);
        var yearStartUtc = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var yearEndUtc = yearStartUtc.AddYears(1);

        // Query 1: movements in the year (for totals/payments) plus any movement linked to a recurrence (for occupancy & nextMovementId).
        var rawMovements = await context.Set<FinancialMovement>().AsNoTracking()
            .Where(x => x.AccountId == account &&
                        ((!x.IsDeleted && x.Date >= yearStartUtc && x.Date < yearEndUtc && x.PaymentMethod != null) ||
                         (x.RecurrenceId != null &&
                          (!x.IsDeleted ||
                           (x.RecurrenceDate != null && x.RecurrenceDate >= yearStart && x.RecurrenceDate <= yearEnd) ||
                           (x.Date >= yearStartUtc && x.Date < yearEndUtc)))))
            .Select(x => new
            {
                x.Id,
                x.IsDeleted,
                x.Date,
                x.RecurrenceDate,
                x.RecurrenceId,
                x.Name,
                x.Value,
                x.PrincipalValue,
                x.IsCashbackCredit,
                x.OffsetsExpense,
                x.Status,
                x.SubCategoryId,
                x.Type,
                PaymentMethodKind = x.PaymentMethod != null ? (PaymentMethodKind?)x.PaymentMethod.Kind : null,
                Lines = x.Lines.Select(l => new { l.SubCategoryId, l.Value }).ToList(),
            })
            .ToListAsync(cancellationToken);

        var movements = rawMovements
            .Select(x => new BudgetPaymentMovementRow(
                x.Id.Value,
                x.IsDeleted,
                x.Date,
                x.RecurrenceDate,
                x.RecurrenceId,
                x.Name,
                BudgetActualsQueries.SignedSimpleAmount(x.Value, x.PrincipalValue, x.IsCashbackCredit, x.OffsetsExpense),
                x.Status == MovementStatus.Accomplished,
                x.SubCategoryId.HasValue ? x.SubCategoryId.Value.Value : null,
                x.PaymentMethodKind.HasValue && MovementResult.Counts(x.Type, x.PaymentMethodKind),
                x.Lines.Select(l => new BudgetPaymentMovementLineRow(l.SubCategoryId.Value, l.Value)).ToList()))
            .ToList();

        // Query 2: active recurrences of the account.
        var recurrences = await context.Set<RecurringMovement>().AsNoTracking()
            .Where(x => x.AccountId == accountId && x.IsActive)
            .ToListAsync(cancellationToken);

        return new BudgetPaymentsData(movements, recurrences);
    }
}
