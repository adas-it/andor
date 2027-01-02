using Andor.Domain.Common.ValuesObjects;

namespace Andor.Subscriptions.Domain.Errors;

public record SubscriptionsErrorCodes
{
    public static readonly DomainErrorCode Validation = DomainErrorCode.New(15_000);
    public static readonly DomainErrorCode CatalogVersionConflict = DomainErrorCode.New(15_001);
    public static readonly DomainErrorCode PlanNotFound = DomainErrorCode.New(15_002);
    public static readonly DomainErrorCode DefaultPlanRule = DomainErrorCode.New(15_003);
    public static readonly DomainErrorCode InvalidEntitlement = DomainErrorCode.New(15_004);
    public static readonly DomainErrorCode PlanInactive = DomainErrorCode.New(15_005);
    public static readonly DomainErrorCode SubscriptionNotFound = DomainErrorCode.New(15_006);
    public static readonly DomainErrorCode CatalogNotFound = DomainErrorCode.New(15_007);
    public static readonly DomainErrorCode BillingNotConfigured = DomainErrorCode.New(15_008);
    public static readonly DomainErrorCode AlreadySubscribed = DomainErrorCode.New(15_009);
    public static readonly DomainErrorCode PlanNotPurchasable = DomainErrorCode.New(15_010);
    public static readonly DomainErrorCode ProviderPriceMismatch = DomainErrorCode.New(15_011);
    public static readonly DomainErrorCode NoBillingAccount = DomainErrorCode.New(15_012);
    public static readonly DomainErrorCode TrialAlreadyUsed = DomainErrorCode.New(15_013);
    public static readonly DomainErrorCode RetentionUnavailable = DomainErrorCode.New(15_014);
    public static readonly DomainErrorCode SamePlan = DomainErrorCode.New(15_015);
    public static readonly DomainErrorCode InvalidCancellationReason = DomainErrorCode.New(15_016);
    public static readonly DomainErrorCode StorePurchaseInvalid = DomainErrorCode.New(15_017);
    public static readonly DomainErrorCode StorePurchaseOfAnotherUser = DomainErrorCode.New(15_018);
}
