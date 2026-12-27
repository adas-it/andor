using Andor.Accounts.Application.Queries;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.Infrastructure;

public sealed class AccountHistoryQueries(AccountsContext context) : IAccountHistoryQueries
{
    private static readonly MovementEventAction[] Shown =
        [MovementEventAction.Created, MovementEventAction.Edited, MovementEventAction.Deleted, MovementEventAction.Restored];

    public Task<List<AccountEvent>> AccountEventsAsync(Guid accountId, DateTime since, IReadOnlyCollection<string>? kinds, Guid? actor,
        (DateTime At, Guid Id)? before, int take, CancellationToken cancellationToken)
    {
        var query = context.Set<AccountEvent>().AsNoTracking().Where(x => x.AccountId == accountId && x.OccurredAt >= since);
        if (kinds is not null)
        {
            query = query.Where(x => kinds.Contains(x.Kind));
        }

        if (actor is { } user)
        {
            query = query.Where(x => x.ActorUserId == user);
        }

        if (before is { } cursor)
        {
            var at = cursor.At;
            var id = cursor.Id;
            query = query.Where(x => x.OccurredAt < at || (x.OccurredAt == at && x.Id.CompareTo(id) < 0));
        }

        return query.OrderByDescending(x => x.OccurredAt).ThenByDescending(x => x.Id).Take(take).ToListAsync(cancellationToken);
    }

    /// <summary>Ids of the movements an import created: their "created" events are one import event instead.</summary>
    private async Task<HashSet<Guid>> ImportedAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var account = AccountId.Load(accountId);
        var ids = await context.Set<FinancialMovement>().AsNoTracking().IgnoreQueryFilters()
            .Where(m => m.AccountId == account && m.ImportBatchId != null)
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);
        return ids.Select(i => i.Value).ToHashSet();
    }

    public async Task<List<MovementHistoryRow>> MovementEventsAsync(Guid accountId, DateTime since, Guid? actor, (DateTime At, Guid Id)? before,
        int take, CancellationToken cancellationToken)
    {
        var imported = await ImportedAsync(accountId, cancellationToken);
        var query = context.Set<FinancialMovementEvent>().AsNoTracking()
            .Where(x => x.AccountId == accountId && x.OccurredAt >= since && Shown.Contains(x.Action));
        if (actor is { } user)
        {
            query = query.Where(x => x.ActorUserId == user);
        }

        if (before is { } cursor)
        {
            var at = cursor.At;
            var id = cursor.Id;
            query = query.Where(x => x.OccurredAt < at || (x.OccurredAt == at && x.Id.CompareTo(id) < 0));
        }

        // imported "created" events are skipped after reading, so read a bit more than a page
        var events = (await query.OrderByDescending(x => x.OccurredAt).ThenByDescending(x => x.Id).Take(take + imported.Count)
                .ToListAsync(cancellationToken))
            .Where(e => e.Action != MovementEventAction.Created || !imported.Contains(e.FinancialMovementId))
            .Take(take)
            .ToList();
        var ids = events.Select(e => FinancialMovementId.Load(e.FinancialMovementId)).Distinct().ToList();
        var movements = await context.Set<FinancialMovement>().AsNoTracking().IgnoreQueryFilters()
            .Where(m => ids.Contains(m.Id))
            .Select(m => new { m.Id, m.Name, m.Value, m.Date, m.IsDeleted, m.DeletedAt })
            .ToListAsync(cancellationToken);
        var limit = DateTime.UtcNow.AddDays(-FinancialMovement.TrashDays);
        return events.Select(e =>
            {
                var m = movements.FirstOrDefault(x => x.Id.Value == e.FinancialMovementId);
                return new MovementHistoryRow(e, m?.Name, m?.Value, m?.Date, m is { IsDeleted: true } && !(m.DeletedAt < limit));
            })
            .ToList();
    }

    public async Task<int> CountSinceAsync(Guid accountId, DateTime since, bool withMovements, CancellationToken cancellationToken)
    {
        var account = await context.Set<AccountEvent>().CountAsync(x => x.AccountId == accountId && x.OccurredAt >= since, cancellationToken);
        if (!withMovements)
        {
            return account;
        }

        var imported = await ImportedAsync(accountId, cancellationToken);
        var events = await context.Set<FinancialMovementEvent>().AsNoTracking()
            .Where(x => x.AccountId == accountId && x.OccurredAt >= since && Shown.Contains(x.Action))
            .Select(x => new { x.Action, x.FinancialMovementId })
            .ToListAsync(cancellationToken);
        return account + events.Count(e => e.Action != MovementEventAction.Created || !imported.Contains(e.FinancialMovementId));
    }

    public async Task<string?> CurrencyAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var id = AccountId.Load(accountId);
        var account = await context.Set<Account>().AsNoTracking().IgnoreAutoIncludes().Include(a => a.Currency)
            .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        return account?.Currency?.Iso;
    }

    public async Task<int> PurgeAsync(DateTime before, CancellationToken cancellationToken)
    {
        var old = await context.Set<AccountEvent>().Where(x => x.OccurredAt < before).ToListAsync(cancellationToken);
        context.RemoveRange(old);

        // "deleted" events of movements already purged from the trash (kept only for the 12-month history)
        var deleted = await context.Set<FinancialMovementEvent>()
            .Where(x => x.Action == MovementEventAction.Deleted && x.OccurredAt < before)
            .ToListAsync(cancellationToken);
        var ids = deleted.Select(d => FinancialMovementId.Load(d.FinancialMovementId)).Distinct().ToList();
        var alive = (await context.Set<FinancialMovement>().IgnoreQueryFilters().Where(m => ids.Contains(m.Id)).Select(m => m.Id)
                .ToListAsync(cancellationToken))
            .Select(i => i.Value)
            .ToHashSet();
        var gone = deleted.Where(d => !alive.Contains(d.FinancialMovementId)).ToList();
        context.RemoveRange(gone);
        _ = await context.SaveChangesAsync(cancellationToken);
        return old.Count + gone.Count;
    }
}

/// <summary>Daily: the account history keeps 12 months (spec configuracoes-conta §2).</summary>
public sealed class AccountEventRetentionJob(IServiceScopeFactory scopes, ILogger<AccountEventRetentionJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(3), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var purged = await scope.ServiceProvider.GetRequiredService<IAccountHistoryQueries>()
                    .PurgeAsync(DateTime.UtcNow.AddMonths(-AccountEvent.RetentionMonths), stoppingToken);
                if (purged > 0)
                {
                    logger.LogInformation("Purged {Count} history events older than 12 months", purged);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Account history retention failed; retrying tomorrow");
            }

            try
            {
                await Task.Delay(TimeSpan.FromDays(1), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
