using Andor.Foundation.Contracts.Results;

namespace Andor.Subscriptions.Contracts.Responses;

internal sealed record SubscriptionErrorCodes : ApplicationErrorCode
{
    private SubscriptionErrorCodes(int original) : base(original)
    {
    }

    public static readonly SubscriptionErrorCodes Validation = new(15_100);
    public static readonly SubscriptionErrorCodes VersionConflict = new(15_101);
    public static readonly SubscriptionErrorCodes PlanNotFound = new(15_102);
    public static readonly SubscriptionErrorCodes DefaultPlanRule = new(15_103);
    public static readonly SubscriptionErrorCodes InvalidEntitlement = new(15_104);
    public static readonly SubscriptionErrorCodes PlanInactive = new(15_105);
    public static readonly SubscriptionErrorCodes SubscriptionNotFound = new(15_106);
    public static readonly SubscriptionErrorCodes CatalogNotFound = new(15_107);
    public static readonly SubscriptionErrorCodes BillingNotConfigured = new(15_108);
    public static readonly SubscriptionErrorCodes AlreadySubscribed = new(15_109);
    public static readonly SubscriptionErrorCodes PlanNotPurchasable = new(15_110);
    public static readonly SubscriptionErrorCodes ProviderPriceMismatch = new(15_111);
    public static readonly SubscriptionErrorCodes NoBillingAccount = new(15_112);
    public static readonly SubscriptionErrorCodes TrialAlreadyUsed = new(15_113);
    public static readonly SubscriptionErrorCodes RetentionUnavailable = new(15_114);
    public static readonly SubscriptionErrorCodes SamePlan = new(15_115);
    public static readonly SubscriptionErrorCodes InvalidCancellationReason = new(15_116);
    public static readonly SubscriptionErrorCodes StorePurchaseInvalid = new(15_117);
    public static readonly SubscriptionErrorCodes StorePurchaseOfAnotherUser = new(15_118);
}

public record SubscriptionErrors
{
    public static ErrorModel Validation() => new(SubscriptionErrorCodes.Validation, "Validation failed.");
    public static ErrorModel VersionConflict() => new(SubscriptionErrorCodes.VersionConflict, "The plans were changed by someone else.");
    public static ErrorModel PlanNotFound() => new(SubscriptionErrorCodes.PlanNotFound, "Plan not found.");
    public static ErrorModel DefaultPlanRule() => new(SubscriptionErrorCodes.DefaultPlanRule, "The default plan is always free and active.");
    public static ErrorModel InvalidEntitlement() => new(SubscriptionErrorCodes.InvalidEntitlement, "Invalid entitlement.");
    public static ErrorModel PlanInactive() => new(SubscriptionErrorCodes.PlanInactive, "The plan is not available for new subscriptions.");
    public static ErrorModel SubscriptionNotFound() => new(SubscriptionErrorCodes.SubscriptionNotFound, "Subscription not found.");
    public static ErrorModel CatalogNotFound() => new(SubscriptionErrorCodes.CatalogNotFound, "The plan catalog is not initialized.");
    public static ErrorModel BillingNotConfigured() => new(SubscriptionErrorCodes.BillingNotConfigured, "Online payments are not configured.");
    public static ErrorModel AlreadySubscribed() => new(SubscriptionErrorCodes.AlreadySubscribed, "There is already a running subscription.");
    public static ErrorModel PlanNotPurchasable() => new(SubscriptionErrorCodes.PlanNotPurchasable, "This plan cannot be bought online.");
    public static ErrorModel ProviderPriceMismatch() => new(SubscriptionErrorCodes.ProviderPriceMismatch, "The Stripe price does not match the plan price.");
    public static ErrorModel NoBillingAccount() => new(SubscriptionErrorCodes.NoBillingAccount, "There is no billing account yet.");
    public static ErrorModel TrialAlreadyUsed() => new(SubscriptionErrorCodes.TrialAlreadyUsed, "The free trial was already used.");
    public static ErrorModel RetentionUnavailable() => new(SubscriptionErrorCodes.RetentionUnavailable, "This offer is not available.");
    public static ErrorModel SamePlan() => new(SubscriptionErrorCodes.SamePlan, "This is already the current plan.");
    public static ErrorModel InvalidCancellationReason() => new(SubscriptionErrorCodes.InvalidCancellationReason, "Unknown cancellation reason.");
    public static ErrorModel StorePurchaseInvalid() => new(SubscriptionErrorCodes.StorePurchaseInvalid, "The store does not recognize this purchase.");
    public static ErrorModel StorePurchaseOfAnotherUser() => new(SubscriptionErrorCodes.StorePurchaseOfAnotherUser, "This store subscription belongs to another user.");
}
