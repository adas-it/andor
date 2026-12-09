using Andor.Accounts.Application.Movements;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

/// <summary>What the daily planned-movements job (Larito) reads; no current user, it reads every account.</summary>
public sealed class PlannedMovementQueries(AccountsContext context) : IPlannedMovementQueries
{
    private IQueryable<FinancialMovement> Planned()
        => context.Set<FinancialMovement>().AsNoTracking().IgnoreQueryFilters().IgnoreAutoIncludes()
            .Where(x => !x.IsDeleted && x.Status == MovementStatus.Expected && x.Type != Domain.MovementTypes.MovementType.Transfer);

    private static DateTime Start(DateOnly day) => day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    public async Task<IReadOnlyList<Guid>> AccountsWithDueAutoRealizeAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var limit = Start(today.AddDays(1));
        var ids = await Planned().Where(x => x.AutoRealize && x.Date < limit).Select(x => x.AccountId).Distinct()
            .ToListAsync(cancellationToken);
        return ids.Select(x => x.Value).ToList();
    }

    public async Task<IReadOnlyList<Guid>> AccountsWithPlannedBetweenAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var start = Start(from);
        var limit = Start(to.AddDays(1));
        var ids = await Planned().Where(x => x.Date >= start && x.Date < limit).Select(x => x.AccountId).Distinct()
            .ToListAsync(cancellationToken);
        return ids.Select(x => x.Value).ToList();
    }

    public async Task<IReadOnlyList<PlannedMovementLine>> PlannedBetweenAsync(Guid accountId, DateOnly from, DateOnly to,
        CancellationToken cancellationToken)
    {
        var account = AccountId.Load(accountId);
        var start = Start(from);
        var limit = Start(to.AddDays(1));
        var rows = await Planned().Where(x => x.AccountId == account && x.Date >= start && x.Date < limit)
            .OrderBy(x => x.Date).ThenBy(x => x.Name)
            .Select(x => new { x.Id, x.Name, x.Value, x.Date, x.AutoRealize })
            .ToListAsync(cancellationToken);
        return rows.Select(x => new PlannedMovementLine(x.Id.Value, x.Name, x.Value, x.Date, x.AutoRealize)).ToList();
    }

    public async Task<string?> CurrencyAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var id = AccountId.Load(accountId);
        var account = await context.Set<Account>().AsNoTracking().IgnoreAutoIncludes().Include(a => a.Currency)
            .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        return account?.Currency?.Iso;
    }
}
