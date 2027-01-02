using Andor.Subscriptions.Domain.Plans;
using Andor.Subscriptions.Domain.Subscriptions;

namespace Andor.Subscriptions.Domain.Repositories;

public interface IPlanCatalogRepository
{
    /// <summary>Untracked copy for reads; may be cached.</summary>
    Task<PlanCatalog?> GetAsync(CancellationToken cancellationToken);

    /// <summary>Tracked, uncached copy for a change.</summary>
    Task<PlanCatalog?> GetForUpdateAsync(CancellationToken cancellationToken);

    Task PersistAsync(PlanCatalog catalog, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlanChangeLogEntry>> GetChangeLogAsync(int take, CancellationToken cancellationToken);
}

public interface ISubscriptionRepository
{
    Task<Subscription?> GetByUserAsync(Guid userId, CancellationToken cancellationToken);

    Task<Subscription?> GetByUserForUpdateAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Who has the subscription with this provider id (Apple original transaction, Google purchase token).</summary>
    Task<Guid?> FindUserByProviderSubscriptionAsync(BillingProvider provider, string providerSubscriptionId,
        CancellationToken cancellationToken);

    /// <summary>Running subscriptions per plan code, for the plans screen.</summary>
    Task<IReadOnlyDictionary<string, int>> CountRunningByPlanAsync(DateTime utcNow, CancellationToken cancellationToken);

    Task PersistAsync(Subscription subscription, CancellationToken cancellationToken);
}

/// <summary>Someone else saved the same aggregate first (detected by the database, e.g. on another replica).</summary>
public sealed class ConcurrencyConflictException(Exception inner)
    : Exception("The data was changed by another request.", inner);
