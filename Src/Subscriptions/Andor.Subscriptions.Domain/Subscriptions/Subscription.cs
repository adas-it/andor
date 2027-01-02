using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Subscriptions.Domain.Errors;
using Andor.Subscriptions.Domain.Events;
using Andor.Subscriptions.Domain.Plans;
using Andor.Subscriptions.Domain.ValueObjects;

namespace Andor.Subscriptions.Domain.Subscriptions;

public enum SubscriptionStatus
{
    Active = 1,
    Trialing = 2,

    /// <summary>Payment failed; the plan keeps applying while the provider retries.</summary>
    PastDue = 3,
    Canceled = 4,
    Expired = 5,

    /// <summary>Created at the provider but not paid yet; the plan does not apply.</summary>
    Incomplete = 6,
}

public enum BillingProvider
{
    /// <summary>Granted by an administrator (support, tests, partners). No payment involved.</summary>
    Manual = 1,
    Stripe = 2,

    /// <summary>Bought in the iOS app (App Store in-app purchase). Only Apple or the user can change or cancel it.</summary>
    Apple = 3,

    /// <summary>Bought in the Android app (Google Play Billing). Only Google or the user can change or cancel it.</summary>
    Google = 4,
}

/// <summary>
/// State of a subscription at the billing provider, as read from it (never from a webhook payload alone).
/// <see cref="SubscriptionId"/> is the Stripe subscription id, Apple's original transaction id or Google's purchase
/// token; <see cref="PriceId"/> the Stripe price or the store product. The stores have no customer id.
/// </summary>
public sealed record ProviderSubscriptionState(
    string SubscriptionId,
    string? CustomerId,
    string PriceId,
    SubscriptionStatus Status,
    DateTime? CurrentPeriodEnd,
    bool CancelAtPeriodEnd,
    DateTime? TrialEnd = null,
    BillingProvider Provider = BillingProvider.Stripe);

/// <summary>
/// The plan a paying user (billing owner) has bought (ADR-0010). There is at most one per user; a user without a
/// running subscription is on the default plan, which never exists at the billing provider.
/// </summary>
public sealed class Subscription : AggregateRoot<SubscriptionId>
{
    public const int ProviderIdMaxLength = 128;

    /// <summary>Google Play purchase tokens are longer than the ids of the other providers.</summary>
    public const int ProviderSubscriptionIdMaxLength = 512;

    /// <summary>
    /// How long after the period end the plan still applies, so a renewal that the provider reports late does not
    /// downgrade a paying user.
    /// </summary>
    public static readonly TimeSpan RenewalGrace = BillingRules.RenewalGrace;

    private Subscription()
    {
    }

    /// <summary>The billing owner.</summary>
    public Guid UserId { get; private set; }

    public string PlanCode { get; private set; } = "";

    public SubscriptionStatus Status { get; private set; }

    public BillingProvider Provider { get; private set; }

    public DateTime StartedAt { get; private set; }

    public DateTime? CurrentPeriodEnd { get; private set; }

    public bool CancelAtPeriodEnd { get; private set; }

    /// <summary>End of the free trial at the provider (14 days, no card). Set from the first trialing state on.</summary>
    public DateTime? TrialEndsAt { get; private set; }

    public string? ProviderCustomerId { get; private set; }

    public string? ProviderSubscriptionId { get; private set; }

    public string? ProviderPriceId { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    /// <summary>True while the subscribed plan applies.</summary>
    public bool IsRunning(DateTime utcNow) => BillingRules.IsRunning(Status.ToString(), CurrentPeriodEnd, utcNow);

    /// <summary>An administrator grants <paramref name="plan"/> without payment. Only active, non-default plans.</summary>
    public static (DomainResult, Subscription?) GrantManually(
        Guid userId, Plan plan, DateTime? periodEnd, Guid actorId, DateTime utcNow)
    {
        var errors = CheckGrant(userId, plan, periodEnd, utcNow);
        if (errors is not null)
        {
            return (errors, null);
        }

        var subscription = new Subscription
        {
            Id = SubscriptionId.New(),
            UserId = userId,
            Provider = BillingProvider.Manual,
            StartedAt = utcNow,
        };

        subscription.Apply(plan.Code, SubscriptionStatus.Active, periodEnd, utcNow, actorId);
        return (DomainResult.Success(), subscription);
    }

    /// <summary>Re-grants or changes a manual subscription. A provider subscription is only changed by the provider.</summary>
    public DomainResult ChangeManually(Plan plan, DateTime? periodEnd, Guid actorId, DateTime utcNow)
    {
        if (Provider != BillingProvider.Manual && IsRunning(utcNow))
        {
            return Failure("provider", "This subscription is managed by the billing provider.", SubscriptionsErrorCodes.Validation);
        }

        var errors = CheckGrant(UserId, plan, periodEnd, utcNow);
        if (errors is not null)
        {
            return errors;
        }

        if (!IsRunning(utcNow))
        {
            StartedAt = utcNow;
        }

        Provider = BillingProvider.Manual;
        ProviderCustomerId = null;
        ProviderSubscriptionId = null;
        ProviderPriceId = null;
        CancelAtPeriodEnd = false;
        Apply(plan.Code, SubscriptionStatus.Active, periodEnd, utcNow, actorId);
        return DomainResult.Success();
    }

    /// <summary>First subscription of a user, bought at the billing provider.</summary>
    public static (DomainResult, Subscription?) StartFromProvider(
        Guid userId, ProviderSubscriptionState state, string planCode, DateTime utcNow)
    {
        if (userId == Guid.Empty)
        {
            return (Failure("userId", "A billing owner is required.", SubscriptionsErrorCodes.Validation), null);
        }

        var subscription = new Subscription
        {
            Id = SubscriptionId.New(),
            UserId = userId,
            Provider = state.Provider,
            StartedAt = utcNow,
        };

        subscription.ApplyProvider(state, planCode, utcNow);
        return (DomainResult.Success(), subscription);
    }

    /// <summary>
    /// Applies the provider's current state. Returns false (and changes nothing) when the state is already applied,
    /// or when it is about another provider subscription that no longer runs while the current one does: an event
    /// about an old, canceled subscription must not end the one the user pays for now. A running paid subscription
    /// replaces a manual grant. Between two paying providers the running one stays (see <see cref="BlocksPurchaseFrom"/>):
    /// swapping them on every event would make the plan jump between both.
    /// </summary>
    public bool SyncFromProvider(ProviderSubscriptionState state, string planCode, DateTime utcNow)
    {
        var sameSubscription = Provider == state.Provider && ProviderSubscriptionId == state.SubscriptionId;
        var incomingRuns = BillingRules.IsRunning(state.Status.ToString(), state.CurrentPeriodEnd, utcNow);

        if (!sameSubscription && IsRunning(utcNow) && (!incomingRuns || BlocksPurchaseFrom(state.Provider, utcNow)))
        {
            return false;
        }

        if (sameSubscription && PlanCode == planCode && Status == state.Status && CurrentPeriodEnd == state.CurrentPeriodEnd
            && CancelAtPeriodEnd == state.CancelAtPeriodEnd && ProviderPriceId == state.PriceId
            && ProviderCustomerId == state.CustomerId && TrialEndsAt == (state.TrialEnd ?? TrialEndsAt))
        {
            return false;
        }

        if (!sameSubscription && !IsRunning(utcNow))
        {
            StartedAt = utcNow;
        }

        ApplyProvider(state, planCode, utcNow);
        return true;
    }

    /// <summary>
    /// True when this running subscription is paid at another provider, so a purchase at <paramref name="provider"/>
    /// would charge the user twice. Manual grants and the card-free trial at Stripe give way to a store purchase.
    /// </summary>
    public bool BlocksPurchaseFrom(BillingProvider provider, DateTime utcNow)
        => IsRunning(utcNow) && Provider != provider && Provider != BillingProvider.Manual
           && !(Provider == BillingProvider.Stripe && Status == SubscriptionStatus.Trialing);

    /// <summary>
    /// Forgets the provider's ids of a subscription that ended, so the same store account can subscribe for another
    /// user of this platform (the store reuses the id). A running subscription keeps them.
    /// </summary>
    public DomainResult ReleaseProviderSubscription(DateTime utcNow)
    {
        if (IsRunning(utcNow))
        {
            return Failure("provider", "The subscription is still running.", SubscriptionsErrorCodes.AlreadySubscribed);
        }

        ProviderSubscriptionId = null;
        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    private void ApplyProvider(ProviderSubscriptionState state, string planCode, DateTime utcNow)
    {
        Provider = state.Provider;
        ProviderCustomerId = state.CustomerId;
        ProviderSubscriptionId = state.SubscriptionId;
        ProviderPriceId = state.PriceId;
        CancelAtPeriodEnd = state.CancelAtPeriodEnd;
        // Once trialed, always trialed: the end date is kept after the trial converts, so a second trial is refused.
        TrialEndsAt = state.TrialEnd ?? TrialEndsAt;
        Apply(planCode, state.Status, state.CurrentPeriodEnd, utcNow, Guid.Empty);
    }

    /// <summary>
    /// The provider announced that the free trial ends soon (3 days before, for Stripe). Raises
    /// <see cref="SubscriptionTrialWillEnd"/> so Communications can e-mail the user; it goes out through the Outbox.
    /// </summary>
    public DomainResult NotifyTrialWillEnd(DateTime utcNow)
    {
        if (Provider != BillingProvider.Stripe || Status != SubscriptionStatus.Trialing || TrialEndsAt is null)
        {
            return Failure("status", "The subscription is not in a free trial.", SubscriptionsErrorCodes.Validation);
        }

        RaiseDomainEvent(SubscriptionTrialWillEnd.From(this, utcNow));
        return DomainResult.Success();
    }

    /// <summary>Ends the subscription now; the user falls back to the default plan. Their data is never deleted.</summary>
    public DomainResult Cancel(Guid actorId, DateTime utcNow)
    {
        if (Status is SubscriptionStatus.Canceled or SubscriptionStatus.Expired)
        {
            return DomainResult.Success();
        }

        // Canceling only here would leave the provider charging the user: it is canceled at the provider (billing
        // portal or Stripe dashboard) and the webhook updates it here.
        if (Provider != BillingProvider.Manual && IsRunning(utcNow))
        {
            return Failure("provider", "This subscription is paid through the billing provider; cancel it there.",
                SubscriptionsErrorCodes.Validation);
        }

        Apply(PlanCode, SubscriptionStatus.Canceled, CurrentPeriodEnd, utcNow, actorId);
        return DomainResult.Success();
    }

    private void Apply(string planCode, SubscriptionStatus status, DateTime? periodEnd, DateTime utcNow, Guid actorId)
    {
        PlanCode = planCode;
        Status = status;
        CurrentPeriodEnd = periodEnd;
        UpdatedAt = utcNow;
        RaiseDomainEvent(SubscriptionChanged.From(this, actorId));
    }

    private static DomainResult? CheckGrant(Guid userId, Plan plan, DateTime? periodEnd, DateTime utcNow)
    {
        if (userId == Guid.Empty)
        {
            return Failure("userId", "A billing owner is required.", SubscriptionsErrorCodes.Validation);
        }

        if (plan.IsDefault)
        {
            return Failure("planCode", "The default plan needs no subscription; cancel the subscription instead.",
                SubscriptionsErrorCodes.DefaultPlanRule);
        }

        if (!plan.IsActive)
        {
            return Failure("planCode", $"Plan '{plan.Code}' is not available for new subscriptions.",
                SubscriptionsErrorCodes.PlanInactive);
        }

        if (periodEnd is { } end && end <= utcNow)
        {
            return Failure("currentPeriodEnd", "The period end must be in the future.", SubscriptionsErrorCodes.Validation);
        }

        return null;
    }

    private static DomainResult Failure(string field, string message, Andor.Domain.Common.ValuesObjects.DomainErrorCode code)
        => DomainResult.Failure(errors: [new Notification(field, message, code)]);
}
