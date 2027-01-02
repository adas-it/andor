namespace Andor.Subscriptions.Contracts.Responses;

public sealed record PriceOutput(decimal Amount, string Currency, string Interval);

public sealed record LimitOutput(long? Value, bool Unlimited);

public sealed record PlanOutput(
    string Code,
    string Name,
    bool IsActive,
    bool IsDefault,
    PriceOutput Price,
    IReadOnlyDictionary<string, bool> Features,
    IReadOnlyDictionary<string, LimitOutput> Limits,
    int RunningSubscriptions,
    string? ProviderPriceId = null,
    bool IsPurchasable = false,
    PriceOutput? YearlyPrice = null,
    string? YearlyProviderPriceId = null,
    string? AppleProductId = null,
    string? AppleYearlyProductId = null,
    string? GoogleProductId = null,
    string? GoogleYearlyProductId = null);

/// <summary>
/// A plan as the public pricing page shows it (anonymous). Leaves out what only administrators see: Stripe ids,
/// subscriber counts, the catalog version. In <see cref="Limits"/>, <c>null</c> means unlimited (ADR-0010).
/// </summary>
public sealed record PublicPlanOutput(
    string Code,
    string Name,
    bool IsDefault,
    bool IsPurchasable,
    PriceOutput Price,
    IReadOnlyDictionary<string, bool> Features,
    IReadOnlyDictionary<string, long?> Limits,
    PriceOutput? YearlyPrice = null,
    bool IsYearlyPurchasable = false);

public sealed record EntitlementDefinitionOutput(string Key, string Kind, string Scope, string Unit, string Window);

public sealed record PlanCatalogOutput(
    int Version,
    DateTime UpdatedAt,
    string? UpdatedBy,
    IReadOnlyList<PlanOutput> Plans,
    IReadOnlyList<EntitlementDefinitionOutput> Entitlements);

public sealed record PlanChangeOutput(int Version, DateTime ChangedAt, Guid ActorId, string? ActorName, IReadOnlyList<string> Changes);

public sealed record PlanSummaryOutput(string Code, string Name);

/// <summary>Where the browser goes next: the provider's checkout or billing portal (short-lived URL).</summary>
public sealed record BillingRedirectOutput(string Url);

public sealed record SubscriptionOutput(
    string PlanCode,
    string Status,
    string Provider,
    DateTime StartedAt,
    DateTime? CurrentPeriodEnd,
    bool CancelAtPeriodEnd,
    DateTime? TrialEndsAt = null);

/// <summary>The trial was requested at the provider; the local plan changes when its webhook arrives.</summary>
public sealed record TrialOutput(string PlanCode, string Status);

public sealed record PaymentMethodOutput(string Brand, string Last4);

public sealed record NextInvoiceOutput(decimal Amount, string Currency, DateTime? Date);

/// <summary>
/// The signed-in user's subscription for the billing screens, combined from the local subscription (plan, status) and the
/// provider (card, next invoice; cached briefly). <see cref="Status"/>: <c>trialing</c>, <c>active</c>, <c>past_due</c>,
/// <c>canceled</c>, <c>expired</c> or <c>incomplete</c>. <see cref="Provider"/>: <c>stripe</c>, <c>apple</c>,
/// <c>google</c> or <c>manual</c>; a store subscription is changed and canceled only at that store. <see cref="RetentionOffers"/> lists the offers the cancel screen
/// may show.
/// </summary>
public sealed record MySubscriptionOutput(
    string PlanCode,
    string Status,
    DateTime? TrialEnd,
    DateTime? CurrentPeriodEnd,
    bool CancelAtPeriodEnd,
    DateTime? PauseResumesAt,
    PaymentMethodOutput? PaymentMethod,
    NextInvoiceOutput? NextInvoice,
    string? ScheduledPlanCode,
    IReadOnlyList<string> RetentionOffers,
    string Provider = "stripe");

/// <summary>A store product the app may sell. Name and price shown to the user come from the store itself.</summary>
public sealed record StoreProductOutput(string PlanCode, string PlanName, string Interval, string ProductId);

/// <summary>
/// What the mobile app needs to sell plans. <see cref="AccountToken"/> goes with the purchase (Apple
/// <c>appAccountToken</c>, Google obfuscated account id) and ties it to this user. <see cref="BlockedBy"/>: the provider
/// (<c>stripe</c>, <c>apple</c>, <c>google</c>) the user already pays at, in which case the app must not sell; null when
/// it may. <see cref="Products"/> is empty until the store is configured and products are linked to the plans.
/// </summary>
public sealed record StoreCatalogOutput(Guid AccountToken, string? BlockedBy, IReadOnlyList<StoreProductOutput> Products);

/// <summary>
/// What a plan change costs. <see cref="Kind"/>: <c>upgrade</c> (charged now, prorated), <c>downgrade</c> (at the period
/// end) or <c>cancel</c> (to the default plan at the period end, nothing deleted).
/// </summary>
public sealed record ChangePlanPreviewOutput(
    string PlanCode,
    string Kind,
    decimal AmountDueToday,
    string Currency,
    decimal? NextRenewalAmount,
    DateTime? NextRenewalDate,
    DateTime? EffectiveAt);

/// <summary>
/// Effective entitlements of a paying user. In <see cref="Limits"/>, <c>null</c> means unlimited (ADR-0010).
/// </summary>
public sealed record EntitlementsOutput(
    Guid UserId,
    PlanSummaryOutput Plan,
    SubscriptionOutput? Subscription,
    IReadOnlyDictionary<string, bool> Features,
    IReadOnlyDictionary<string, long?> Limits);
