namespace Andor.Accounts.Application.Entitlements;

/// <summary>Local copy of a paying user's subscription state, kept from Subscriptions' <c>SubscriptionChanged</c> (ADR-0010).</summary>
public sealed class BillingOwnerSubscription
{
    public Guid UserId { get; set; }

    public string PlanCode { get; set; } = "";

    public string Status { get; set; } = "";

    public DateTime? CurrentPeriodEnd { get; set; }

    /// <summary>Time of the event applied last; older events are ignored.</summary>
    public DateTime EventDate { get; set; }
}

/// <summary>Local copy of one plan's effective entitlements, kept from Subscriptions' <c>PlanCatalogChanged</c>.</summary>
public sealed class PlanEntitlementsSnapshot
{
    public string PlanCode { get; set; } = "";

    public string Name { get; set; } = "";

    public bool IsDefault { get; set; }

    public int CatalogVersion { get; set; }

    /// <summary>JSON object key → bool.</summary>
    public string FeaturesJson { get; set; } = "{}";

    /// <summary>JSON object key → number or null (unlimited).</summary>
    public string LimitsJson { get; set; } = "{}";
}

/// <summary>One cell of the "Account roles" matrix: <see cref="Role"/> has <see cref="Permission"/>.</summary>
public sealed class AccountRolePermission
{
    public string Role { get; set; } = "";

    public string Permission { get; set; } = "";
}

/// <summary>A plan as received from Subscriptions.</summary>
public sealed record PlanSnapshotInput(
    string Code,
    string Name,
    bool IsDefault,
    IReadOnlyDictionary<string, bool> Features,
    IReadOnlyDictionary<string, long?> Limits);

/// <summary>Applies Subscriptions events to the local copies and invalidates the caches.</summary>
public interface IEntitlementsProjection
{
    /// <summary>Replaces every plan when <paramref name="catalogVersion"/> is not older than the stored one.</summary>
    Task ApplyPlanCatalogAsync(int catalogVersion, IReadOnlyList<PlanSnapshotInput> plans, CancellationToken cancellationToken);

    /// <summary>Stores a billing owner's subscription state unless a newer event was applied already.</summary>
    Task ApplySubscriptionAsync(Guid billingOwnerId, string planCode, string status, DateTime? currentPeriodEnd,
        DateTime eventDate, CancellationToken cancellationToken);
}

/// <summary>Current consumption of the quantitative limits of one budget and of its billing owner.</summary>
public sealed record AccountUsage(long Budgets, long Members, long CustomCategories, long TransactionsThisMonth);

public interface IAccountUsageQueries
{
    Task<AccountUsage> GetAsync(Guid accountId, Guid billingOwnerId, DateTime utcNow, CancellationToken cancellationToken);

    /// <summary>Movements of the account dated in the calendar month of <paramref name="date"/>.</summary>
    Task<long> CountTransactionsInMonthAsync(Guid accountId, DateTime date, CancellationToken cancellationToken);
}

/// <summary>
/// Serializes budget creation per billing owner (ADR-0010). Budgets are separate aggregates handled by separate actors,
/// so the actor mailbox cannot protect <c>budgets.max</c>; a per-owner row with a concurrency token does, also across
/// replicas: of two concurrent creations only the first save succeeds.
/// </summary>
public interface IBudgetQuota
{
    /// <summary>
    /// Counts the owner's budgets and stages a change of the owner's quota row in the current unit of work, so the
    /// account save also checks that nobody else created a budget meanwhile.
    /// </summary>
    Task<long> CountAndLockAsync(Guid billingOwnerId, CancellationToken cancellationToken);

    /// <summary>True when <paramref name="exception"/> means another request saved first.</summary>
    bool IsConcurrencyConflict(Exception exception);
}

/// <summary>
/// Serializes budget creations of one billing owner inside this process (striped locks, no per-user state kept).
/// Each budget is its own actor, so the actor mailbox does not order them. The quota row's concurrency token still
/// protects against other replicas; this gate makes conflicts rare and the check deterministic on one node.
/// </summary>
public static class BillingOwnerGate
{
    private static readonly SemaphoreSlim[] Stripes = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    public static async Task<IDisposable> EnterAsync(Guid billingOwnerId, CancellationToken cancellationToken)
    {
        var stripe = Stripes[(billingOwnerId.GetHashCode() & int.MaxValue) % Stripes.Length];
        await stripe.WaitAsync(cancellationToken);
        return new Release(stripe);
    }

    private sealed class Release(SemaphoreSlim stripe) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                stripe.Release();
            }
        }
    }
}

/// <summary>Append-only audit of the "Account roles" matrix (ADR-0010).</summary>
public sealed class AccountRoleChange
{
    public Guid Id { get; set; }

    public DateTime ChangedAt { get; set; }

    public string Role { get; set; } = "";

    public Guid ActorId { get; set; }

    public string? ActorName { get; set; }

    /// <summary>Comma-separated permission keys.</summary>
    public string Added { get; set; } = "";

    public string Removed { get; set; } = "";
}

/// <summary>Administration of the "Account roles" matrix (Admin Portal).</summary>
public interface IAccountRolesService
{
    Task<Andor.Foundation.Contracts.Results.ApplicationResult<Andor.Accounts.Contracts.Entitlements.AccountRolesOutput?>> GetAsync(
        CancellationToken cancellationToken);

    Task<Andor.Foundation.Contracts.Results.ApplicationResult<Andor.Accounts.Contracts.Entitlements.AccountRolesOutput?>> UpdateAsync(
        string role, IReadOnlyList<string> permissions, Guid actorId, string? actorName, CancellationToken cancellationToken);

    Task<IReadOnlyList<Andor.Accounts.Contracts.Entitlements.AccountRoleChangeOutput>> GetChangesAsync(int take,
        CancellationToken cancellationToken);
}
