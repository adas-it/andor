using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.Events;
using Andor.Subscriptions.Domain.Plans;
using Andor.Subscriptions.Domain.Subscriptions;

namespace Andor.Subscriptions.Domain.Events;

/// <summary>Effective values of one plan, as carried by <see cref="PlanCatalogChanged"/>. Limits: null = unlimited.</summary>
public sealed record PlanSnapshot(
    string Code,
    string Name,
    bool IsDefault,
    bool IsActive,
    IReadOnlyDictionary<string, bool> Features,
    IReadOnlyDictionary<string, long?> Limits)
{
    public static PlanSnapshot From(Plan plan)
    {
        var values = plan.EffectiveEntitlements();
        return new PlanSnapshot(plan.Code, plan.Name, plan.IsDefault, plan.IsActive,
            values.Where(v => v.Value is FeatureValue).ToDictionary(v => v.Key, v => ((FeatureValue)v.Value).Enabled),
            values.Where(v => v.Value is LimitValue).ToDictionary(v => v.Key, v => ((LimitValue)v.Value).Max));
    }
}

/// <summary>
/// Published when administrators save the plan catalog, and once at every start of the service so a new consumer
/// gets the current state. Carries every plan's effective entitlements (event-carried state, ADR-0010), so consumers
/// keep a local copy without calling this service. Consumers ignore versions older than the one they have.
/// <see cref="DomainEvent.UserId"/> is the administrator (<see cref="Guid.Empty"/> for the startup snapshot).
/// </summary>
public record PlanCatalogChanged : DomainEvent
{
    public int Version { get; init; }

    public IReadOnlyList<string> ChangedPlans { get; init; } = [];

    public IReadOnlyList<PlanSnapshot> Plans { get; init; } = [];

    public static PlanCatalogChanged From(PlanCatalog catalog, IReadOnlyList<string> changedPlans, Guid actorId)
        => new()
        {
            Id = catalog.Id,
            EventName = nameof(PlanCatalogChanged),
            UserId = actorId,
            Version = catalog.Version,
            ChangedPlans = changedPlans,
            Plans = catalog.Plans.OrderBy(p => p.SortOrder).Select(PlanSnapshot.From).ToList(),
        };
}

/// <summary>
/// Published whenever the plan that applies to a paying user may have changed (new, changed, cancelled or expired
/// subscription). Consumers invalidate that billing owner's entitlements. <see cref="DomainEvent.UserId"/> is who made
/// the change (an administrator, the user, or <see cref="Guid.Empty"/> for the billing provider).
/// </summary>
public record SubscriptionChanged : DomainEvent
{
    public Guid BillingOwnerId { get; init; }

    public string PlanCode { get; init; } = "";

    public string Status { get; init; } = "";

    public DateTime? CurrentPeriodEnd { get; init; }

    public static SubscriptionChanged From(Subscription subscription, Guid actorId)
        => new()
        {
            Id = subscription.Id,
            EventName = nameof(SubscriptionChanged),
            UserId = actorId,
            BillingOwnerId = subscription.UserId,
            PlanCode = subscription.PlanCode,
            Status = subscription.Status.ToString(),
            CurrentPeriodEnd = subscription.CurrentPeriodEnd,
        };
}

/// <summary>
/// Integration event: the free trial of <see cref="BillingOwnerId"/> ends at <see cref="TrialEndsAt"/> (Stripe announces
/// it three days before). Communications sends the "your trial ends in 3 days" e-mail. Published through the Outbox.
/// </summary>
public record SubscriptionTrialWillEnd : DomainEvent
{
    public Guid BillingOwnerId { get; init; }

    public string PlanCode { get; init; } = "";

    public DateTime TrialEndsAt { get; init; }

    public static SubscriptionTrialWillEnd From(Subscription subscription, DateTime utcNow)
        => new()
        {
            Id = subscription.Id,
            EventName = nameof(SubscriptionTrialWillEnd),
            UserId = Guid.Empty,
            BillingOwnerId = subscription.UserId,
            PlanCode = subscription.PlanCode,
            TrialEndsAt = subscription.TrialEndsAt!.Value,
        };
}
