namespace Andor.Subscriptions.Contracts.Requests;

/// <summary>A limit as edited on the plans screen. <see cref="Value"/> is kept when <see cref="Unlimited"/> is true.</summary>
public sealed record LimitInput(long? Value, bool Unlimited);

/// <summary>
/// One plan as saved from the plans screen. Keys are the stable entitlement keys (ADR-0010). <see cref="ProviderPriceId"/>
/// is the Stripe price (<c>price_...</c>) of the current price: omitted keeps it, empty removes it. It must already
/// exist in Stripe with the same amount, currency and monthly interval; the platform never changes Stripe prices.
/// </summary>
public sealed record UpdatePlanInput(
    string Code,
    string Name,
    bool IsActive,
    decimal MonthlyPrice,
    IReadOnlyDictionary<string, bool>? Features,
    IReadOnlyDictionary<string, LimitInput>? Limits,
    string? ProviderPriceId = null,
    decimal? YearlyPrice = null,
    string? YearlyProviderPriceId = null,
    string? AppleProductId = null,
    string? AppleYearlyProductId = null,
    string? GoogleProductId = null,
    string? GoogleYearlyProductId = null);

/// <summary>Batch save of the plans screen. <see cref="Version"/> is the version that was loaded (optimistic concurrency).</summary>
public sealed record UpdatePlanCatalogInput(int Version, IReadOnlyList<UpdatePlanInput> Plans);

/// <summary>The signed-in user buys <see cref="PlanCode"/> through the billing provider's hosted checkout.</summary>
public sealed record CheckoutInput(string PlanCode, string? Interval = null);

/// <summary>Starts the 14-day free trial of <see cref="PlanCode"/> (no card).</summary>
public sealed record TrialInput(string PlanCode, string? Interval = null);

/// <summary>Previews or applies a plan change of the running subscription. The default (free) plan ends it at the period end.</summary>
public sealed record ChangePlanInput(string PlanCode);

/// <summary>
/// Cancels at the end of the period. <see cref="Reason"/>: <c>too_expensive</c>, <c>low_usage</c>,
/// <c>missing_features</c> or <c>other</c>.
/// </summary>
public sealed record CancelSubscriptionInput(string Reason, string? Comment);

/// <summary>Retention offer accepted on the cancel screen: <c>discount</c> or <c>pause</c>.</summary>
public sealed record RetentionInput(string Offer);

/// <summary>
/// A purchase made in the mobile app: the signed transaction (or its id) from the App Store, or the purchase token from
/// Google Play. It is only used to ask the store; nothing in it is trusted.
/// </summary>
public sealed record StorePurchaseInput(string Token);

/// <summary>Administrator grant of a plan to a paying user, without payment.</summary>
public sealed record GrantSubscriptionInput(string PlanCode, DateTime? CurrentPeriodEnd);
