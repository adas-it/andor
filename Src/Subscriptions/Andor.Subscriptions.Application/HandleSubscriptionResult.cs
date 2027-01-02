using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Subscriptions.Contracts.Responses;
using Andor.Subscriptions.Domain.Errors;

namespace Andor.Subscriptions.Application;

/// <summary>Maps domain errors to API errors. A new <see cref="ErrorModel"/> is created per error, so messages never leak
/// between errors or requests.</summary>
public static class HandleSubscriptionResult
{
    private static readonly Dictionary<DomainErrorCode, Func<ErrorModel>> Mapping = new()
    {
        { SubscriptionsErrorCodes.Validation, SubscriptionErrors.Validation },
        { CommonErrorCodes.Validation, SubscriptionErrors.Validation },
        { SubscriptionsErrorCodes.CatalogVersionConflict, SubscriptionErrors.VersionConflict },
        { SubscriptionsErrorCodes.PlanNotFound, SubscriptionErrors.PlanNotFound },
        { SubscriptionsErrorCodes.DefaultPlanRule, SubscriptionErrors.DefaultPlanRule },
        { SubscriptionsErrorCodes.InvalidEntitlement, SubscriptionErrors.InvalidEntitlement },
        { SubscriptionsErrorCodes.PlanInactive, SubscriptionErrors.PlanInactive },
        { SubscriptionsErrorCodes.SubscriptionNotFound, SubscriptionErrors.SubscriptionNotFound },
        { SubscriptionsErrorCodes.CatalogNotFound, SubscriptionErrors.CatalogNotFound },
        { SubscriptionsErrorCodes.BillingNotConfigured, SubscriptionErrors.BillingNotConfigured },
        { SubscriptionsErrorCodes.AlreadySubscribed, SubscriptionErrors.AlreadySubscribed },
        { SubscriptionsErrorCodes.PlanNotPurchasable, SubscriptionErrors.PlanNotPurchasable },
        { SubscriptionsErrorCodes.ProviderPriceMismatch, SubscriptionErrors.ProviderPriceMismatch },
        { SubscriptionsErrorCodes.NoBillingAccount, SubscriptionErrors.NoBillingAccount },
        { SubscriptionsErrorCodes.TrialAlreadyUsed, SubscriptionErrors.TrialAlreadyUsed },
        { SubscriptionsErrorCodes.RetentionUnavailable, SubscriptionErrors.RetentionUnavailable },
        { SubscriptionsErrorCodes.SamePlan, SubscriptionErrors.SamePlan },
        { SubscriptionsErrorCodes.InvalidCancellationReason, SubscriptionErrors.InvalidCancellationReason },
        { SubscriptionsErrorCodes.StorePurchaseInvalid, SubscriptionErrors.StorePurchaseInvalid },
        { SubscriptionsErrorCodes.StorePurchaseOfAnotherUser, SubscriptionErrors.StorePurchaseOfAnotherUser },
    };

    public static ApplicationResult<T> Handle<T>(DomainResult result, ApplicationResult<T> response) where T : class?
    {
        foreach (var error in result.Errors)
        {
            var template = Mapping.TryGetValue(error.Error, out var factory) ? factory() : Errors.Generic();
            response.AddError(new ErrorModel(template.Code, template.Message, error.Message));
        }

        return response;
    }
}
