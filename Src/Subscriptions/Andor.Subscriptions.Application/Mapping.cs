using Andor.Authorizations.Domain.Entitlements;
using Andor.Subscriptions.Contracts.Responses;
using Andor.Subscriptions.Domain.Plans;
using Andor.Subscriptions.Domain.Subscriptions;

namespace Andor.Subscriptions.Application;

public static class Mapping
{
    public static PlanCatalogOutput ToOutput(this PlanCatalog catalog, IReadOnlyDictionary<string, int> running)
        => new(
            catalog.Version,
            catalog.UpdatedAt,
            catalog.UpdatedBy,
            catalog.Plans.OrderBy(p => p.SortOrder).Select(p => p.ToOutput(running.GetValueOrDefault(p.Code))).ToList(),
            EntitlementCatalog.All.Select(d => new EntitlementDefinitionOutput(
                d.Key, Lower(d.Kind), Lower(d.Scope), d.Unit, Lower(d.Window))).ToList());

    public static PlanOutput ToOutput(this Plan plan, int runningSubscriptions)
    {
        var features = new Dictionary<string, bool>(StringComparer.Ordinal);
        var limits = new Dictionary<string, LimitOutput>(StringComparer.Ordinal);

        foreach (var definition in EntitlementCatalog.All)
        {
            var setting = plan.Setting(definition.Key);
            if (definition.Kind == EntitlementKind.Feature)
            {
                features[definition.Key] = setting?.Enabled ?? false;
            }
            else
            {
                limits[definition.Key] = new LimitOutput(setting?.Limit, setting?.Unlimited ?? false);
            }
        }

        return new PlanOutput(plan.Code, plan.Name, plan.IsActive, plan.IsDefault,
            new PriceOutput(plan.CurrentPrice.AmountMinor / 100m, plan.CurrentPrice.Currency, plan.CurrentPrice.Interval),
            features, limits, runningSubscriptions, plan.CurrentPrice.ProviderPriceId, plan.IsPurchasable,
            plan.CurrentYearlyPrice is { } yearly
                ? new PriceOutput(yearly.AmountMinor / 100m, yearly.Currency, yearly.Interval)
                : null,
            plan.CurrentYearlyPrice?.ProviderPriceId,
            plan.CurrentPrice.AppleProductId,
            plan.CurrentYearlyPrice?.AppleProductId,
            plan.CurrentPrice.GoogleProductId,
            plan.CurrentYearlyPrice?.GoogleProductId);
    }

    public static PlanChangeOutput ToOutput(this PlanChangeLogEntry entry)
        => new(entry.Version, entry.ChangedAt, entry.ActorId, entry.ActorName,
            entry.Summary.Split('\n', StringSplitOptions.RemoveEmptyEntries));

    public static SubscriptionOutput ToOutput(this Subscription subscription)
        => new(subscription.PlanCode, Lower(subscription.Status), Lower(subscription.Provider), subscription.StartedAt,
            subscription.CurrentPeriodEnd, subscription.CancelAtPeriodEnd, subscription.TrialEndsAt);

    /// <summary>Unlimited limits are serialized as <c>null</c> (ADR-0010).</summary>
    public static EntitlementsOutput ToOutput(this EffectivePlan effective)
        => new(
            effective.UserId,
            new PlanSummaryOutput(effective.Plan.Code, effective.Plan.Name),
            effective.Subscription?.ToOutput(),
            effective.Entitlements.Where(e => e.Value is FeatureValue)
                .ToDictionary(e => e.Key, e => ((FeatureValue)e.Value).Enabled, StringComparer.Ordinal),
            effective.Entitlements.Where(e => e.Value is LimitValue)
                .ToDictionary(e => e.Key, e => ((LimitValue)e.Value).Max, StringComparer.Ordinal));

    /// <summary>Effective values of every catalog key; a key missing from the plan is off / zero (fails closed).</summary>
    public static PublicPlanOutput ToPublicOutput(this Plan plan)
    {
        var effective = plan.EffectiveEntitlements();
        return new PublicPlanOutput(plan.Code, plan.Name, plan.IsDefault, plan.IsPurchasable,
            new PriceOutput(plan.CurrentPrice.AmountMinor / 100m, plan.CurrentPrice.Currency, plan.CurrentPrice.Interval),
            effective.Where(e => e.Value is FeatureValue)
                .ToDictionary(e => e.Key, e => ((FeatureValue)e.Value).Enabled, StringComparer.Ordinal),
            effective.Where(e => e.Value is LimitValue)
                .ToDictionary(e => e.Key, e => ((LimitValue)e.Value).Max, StringComparer.Ordinal),
            plan.CurrentYearlyPrice is { } yearly
                ? new PriceOutput(yearly.AmountMinor / 100m, yearly.Currency, yearly.Interval)
                : null,
            plan.IsYearlyPurchasable);
    }

    private static string Lower<T>(T value) where T : Enum
        => System.Text.RegularExpressions.Regex.Replace(value.ToString(), "(?<!^)([A-Z])", "_$1", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)).ToLowerInvariant();
}
