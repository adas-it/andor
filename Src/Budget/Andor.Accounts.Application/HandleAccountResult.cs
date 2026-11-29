using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Application;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application;

public static class HandleAccountResult
{
    private static readonly Dictionary<DomainErrorCode, ErrorModel> _errorsMapping = new()
    {
        { AccountErrorCode.AccountShouldHaveOneOwner, AccountErrors.AccountValidation() },
        { AccountErrorCode.CurrencyNotFound, AccountErrors.CurrencyNotFound() },
        { AccountErrorCode.PlanLimitReached, AccountErrors.PlanLimitReached() },
        { AccountErrorCode.UserNotMember, AccountErrors.NotMember() },
        { AccountErrorCode.SubCategoryNameAlreadyExists, AccountErrors.SubCategoryNameTaken() },
        { AccountErrorCode.AnnualBudgetVersionConflict, AccountErrors.BudgetVersionConflict() },
        { AccountErrorCode.AnnualBudgetSubCategoryNotInAccount, AccountErrors.BudgetSubCategoryNotInAccount() },
        { AccountErrorCode.AnnualBudgetDuplicateSubCategory, AccountErrors.BudgetDuplicateSubCategory() },
        { AccountErrorCode.AnnualBudgetInvalidAmounts, AccountErrors.BudgetInvalidAmounts() },
        { AccountErrorCode.AnnualBudgetYearOutOfRange, AccountErrors.BudgetYearOutOfRange() },
        { AccountErrorCode.SubCategoryLimitReached, AccountErrors.SubCategoryLimitReached() },
        { AccountErrorCode.CategoryNameAlreadyExists, AccountErrors.CategoryNameTaken() },
        { AccountErrorCode.PaymentMethodNameAlreadyExists, AccountErrors.PaymentMethodNameTaken() },
        { AccountErrorCode.TemplateCannotBeDeleted, AccountErrors.TemplateCannotBeDeleted() },
        { AccountErrorCode.HasMovements, AccountErrors.HasMovements() },
        { AccountErrorCode.PaymentMethodLocked, AccountErrors.PaymentMethodLocked() },
        { AccountErrorCode.HolderNotMember, AccountErrors.HolderNotMember() },
        { AccountErrorCode.PaymentMethodKindNotAllowed, AccountErrors.PaymentMethodKindNotAllowed() },
        { AccountErrorCode.SubCategoryTypeMismatch, AccountErrors.SubCategoryTypeMismatch() },
        { AccountErrorCode.CategoryNotFound, AccountErrors.CategoryNotFound() },
        { AccountErrorCode.SubCategoryCategoryNotFound, AccountErrors.CategoryNotFound() },
        { AccountErrorCode.SubCategoryNotFound, AccountErrors.SubCategoryNotFound() },
        { AccountErrorCode.PaymentMethodNotFound, AccountErrors.PaymentMethodNotFound() },
        { AccountErrorCode.SubCategoryDefaultPaymentMethodNotFound, AccountErrors.PaymentMethodNotFound() },
        { AccountErrorCode.SubCategoryPaymentMethodNotInAccount, AccountErrors.PaymentMethodNotUsable() },
        { AccountErrorCode.InvalidVisuals, AccountErrors.InvalidVisuals() },
        { Andor.Accounts.Domain.Categories.Errors.CategoryErrorCode.InvalidAvatar, AccountErrors.InvalidVisuals() },
        { Andor.Accounts.Domain.Categories.Errors.CategoryErrorCode.InvalidColor, AccountErrors.InvalidVisuals() },
        { Andor.Accounts.Domain.PaymentMethods.Errors.PaymentMethodErrorCode.InvalidCardDays, AccountErrors.InvalidCardFields() },
        { Andor.Accounts.Domain.PaymentMethods.Errors.PaymentMethodErrorCode.InvalidLimit, AccountErrors.InvalidCardFields() },
        { Andor.Accounts.Domain.PaymentMethods.Errors.PaymentMethodErrorCode.InvalidColor, AccountErrors.InvalidVisuals() },
    };

    public static async Task HandleResultAccount<T>(DomainResult result,
        ApplicationResult<T> notifier) where T : class?
    {
        await HandleResult.Handle<T>(result, notifier, _errorsMapping);
    }
}
