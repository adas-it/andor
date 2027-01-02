using Andor.Subscriptions.Domain.Plans;
using Andor.Subscriptions.Domain.Repositories;
using Andor.Subscriptions.Domain.Subscriptions;
using Andor.Subscriptions.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Andor.Subscriptions.Infrastructure;

/// <summary>
/// The catalog is read on every entitlement lookup, so reads are cached. Saves on this instance remove the entry at
/// once; other replicas see the change within <see cref="CacheDuration"/>.
/// </summary>
public sealed class PlanCatalogRepository(SubscriptionsContext context, IMemoryCache cache) : IPlanCatalogRepository
{
    private const string CacheKey = "Subscriptions:PlanCatalog";
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);

    public async Task<PlanCatalog?> GetAsync(CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(CacheKey, out PlanCatalog? cached) && cached is not null)
        {
            return cached;
        }

        var catalog = await WithPlans().AsNoTracking().FirstOrDefaultAsync(x => x.Id == PlanCatalog.DefaultId, cancellationToken);
        if (catalog is not null)
        {
            cache.Set(CacheKey, catalog, CacheDuration);
        }

        return catalog;
    }

    public Task<PlanCatalog?> GetForUpdateAsync(CancellationToken cancellationToken)
        => WithPlans().FirstOrDefaultAsync(x => x.Id == PlanCatalog.DefaultId, cancellationToken);

    public async Task PersistAsync(PlanCatalog catalog, CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException(ex);
        }
        finally
        {
            cache.Remove(CacheKey);
        }
    }

    public async Task<IReadOnlyList<PlanChangeLogEntry>> GetChangeLogAsync(int take, CancellationToken cancellationToken)
        => await context.PlanChangeLog.AsNoTracking()
            .OrderByDescending(x => x.Version)
            .Take(take)
            .ToListAsync(cancellationToken);

    private IQueryable<PlanCatalog> WithPlans()
        => context.PlanCatalogs
            .Include(x => x.Plans).ThenInclude(x => x.Prices)
            .Include(x => x.Plans).ThenInclude(x => x.Entitlements)
            .AsSplitQuery();
}

public sealed class SubscriptionRepository(SubscriptionsContext context) : ISubscriptionRepository
{
    public Task<Subscription?> GetByUserAsync(Guid userId, CancellationToken cancellationToken)
        => context.Subscriptions.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);

    public Task<Subscription?> GetByUserForUpdateAsync(Guid userId, CancellationToken cancellationToken)
        => context.Subscriptions.FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);

    public async Task<Guid?> FindUserByProviderSubscriptionAsync(BillingProvider provider, string providerSubscriptionId,
        CancellationToken cancellationToken)
        => await context.Subscriptions.AsNoTracking()
            .Where(x => x.Provider == provider && x.ProviderSubscriptionId == providerSubscriptionId)
            .Select(x => (Guid?)x.UserId)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<string, int>> CountRunningByPlanAsync(DateTime utcNow, CancellationToken cancellationToken)
    {
        // Same rule as Subscription.IsRunning, translated to SQL.
        var periodEndAfter = utcNow - Subscription.RenewalGrace;
        return await context.Subscriptions.AsNoTracking()
            .Where(x => (x.Status == SubscriptionStatus.Active || x.Status == SubscriptionStatus.Trialing
                         || x.Status == SubscriptionStatus.PastDue)
                        && (x.CurrentPeriodEnd == null || x.CurrentPeriodEnd > periodEndAfter))
            .GroupBy(x => x.PlanCode)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
    }

    public async Task PersistAsync(Subscription subscription, CancellationToken cancellationToken)
    {
        if (context.Entry(subscription).State == EntityState.Detached)
        {
            _ = context.Subscriptions.Add(subscription);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            // Concurrency token, or the unique index on UserId when two replicas create the same subscription.
            throw new ConcurrencyConflictException(ex);
        }
    }
}
