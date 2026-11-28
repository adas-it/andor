using Andor.Authorizations.Domain.Entitlements;
using Andor.Subscriptions.Domain.Plans;

namespace Andor.Subscriptions.Domain.Subscriptions;

/// <summary>The plan and entitlements that apply to a billing owner right now.</summary>
public sealed record EffectivePlan(
    Guid UserId,
    Plan Plan,
    Subscription? Subscription,
    IReadOnlyDictionary<string, EntitlementValue> Entitlements)
{
    /// <summary>
    /// A running subscription gives its plan, even if that plan was deactivated afterwards (deactivation only stops new
    /// subscriptions). Anything else (no subscription, cancelled, expired, unpaid, or a plan that no longer exists)
    /// gives the default plan.
    /// </summary>
    public static EffectivePlan Resolve(Guid userId, Subscription? subscription, PlanCatalog catalog, DateTime utcNow)
    {
        var plan = subscription is not null && subscription.IsRunning(utcNow)
            ? catalog.Find(subscription.PlanCode) ?? catalog.DefaultPlan
            : catalog.DefaultPlan;

        return new EffectivePlan(userId, plan, subscription, plan.EffectiveEntitlements());
    }
}
