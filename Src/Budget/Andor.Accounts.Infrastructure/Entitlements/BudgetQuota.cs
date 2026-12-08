using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure.Entitlements;

/// <summary>One row per billing owner; <see cref="Version"/> changes with every budget creation (concurrency token).</summary>
public sealed class BillingOwnerQuota
{
    public Guid UserId { get; set; }

    public int Version { get; set; }
}

public class BillingOwnerQuotaConfig : IEntityTypeConfiguration<BillingOwnerQuota>
{
    public void Configure(EntityTypeBuilder<BillingOwnerQuota> entity)
    {
        _ = entity.ToTable(nameof(BillingOwnerQuota), "Accounts");
        _ = entity.HasKey(x => x.UserId);
        _ = entity.Property(x => x.UserId).ValueGeneratedNever();
        _ = entity.Property(x => x.Version).IsConcurrencyToken();
    }
}

/// <summary>
/// The count is always the real number of budgets (no counter to drift); the row only makes two concurrent creations
/// for the same owner conflict: both read version N, the first save writes N+1, the second save matches no row (or hits
/// the primary key on the very first budget) and fails.
/// </summary>
public sealed class BudgetQuota(AccountsContext context) : IBudgetQuota
{
    public async Task<long> CountAndLockAsync(Guid billingOwnerId, CancellationToken cancellationToken)
    {
        // Order matters: the quota row first, then the count. A creation committed after the row was read makes this
        // save conflict; one committed before is already in the count. Counting first left a window where the count
        // was stale but the version current, and both creations were saved.
        var quota = await context.Set<BillingOwnerQuota>().FirstOrDefaultAsync(q => q.UserId == billingOwnerId, cancellationToken);

        var count = await context.Set<Account>().AsNoTracking()
            .LongCountAsync(a => a.BillingOwnerUserId == billingOwnerId && !a.IsDeleted, cancellationToken);
        if (quota is null)
        {
            context.Set<BillingOwnerQuota>().Add(new BillingOwnerQuota { UserId = billingOwnerId, Version = 1 });
        }
        else
        {
            quota.Version++;
            context.Entry(quota).State = EntityState.Modified;
        }

        return count;
    }

    public bool IsConcurrencyConflict(Exception exception)
        => exception is DbUpdateConcurrencyException
           || (exception is DbUpdateException && exception.InnerException?.Message.Contains("PRIMARY KEY", StringComparison.OrdinalIgnoreCase) == true)
           // EF InMemory (component tests) reports a duplicate key this way.
           || (exception is ArgumentException && exception.Message.Contains("same key", StringComparison.OrdinalIgnoreCase));
}

/// <summary>Monthly transaction count used by the <c>transactions.monthly.max</c> check.</summary>
public static class TransactionCounts
{
    public static Task<long> InMonthAsync(AccountsContext context, Guid accountId, DateTime date, CancellationToken cancellationToken)
    {
        var id = AccountId.Load(accountId);
        var monthStart = new DateTime(date.Year, date.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var nextMonth = monthStart.AddMonths(1);
        return context.Set<FinancialMovement>().AsNoTracking()
            .LongCountAsync(m => m.AccountId == id && !m.IsDeleted && !m.IsCashbackCredit && m.Date >= monthStart && m.Date < nextMonth, cancellationToken);
    }
}
