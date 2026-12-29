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
        { AccountErrorCode.BillingOwnerCannotLeave, AccountErrors.BillingOwnerCannotLeave() },
        { AccountErrorCode.CannotInviteExistingMember, AccountErrors.InviteExistingMember() },
        { AccountErrorCode.InvalidOpeningBalance, AccountErrors.InvalidOpeningBalance() },
        { AccountErrorCode.InviteAlreadyExists, AccountErrors.InviteAlreadyExists() },
        { AccountErrorCode.InviteExpired, AccountErrors.InviteExpired() },
        { AccountErrorCode.InviteNotFound, AccountErrors.InviteNotFound() },
        { AccountErrorCode.UserNotInvited, AccountErrors.InviteNotForUser() },
        { AccountErrorCode.UserAlreadyMember, AccountErrors.InviteExistingMember() },
        { AccountErrorCode.SubCategoryNameAlreadyExists, AccountErrors.SubCategoryNameTaken() },
        { AccountErrorCode.AnnualBudgetVersionConflict, AccountErrors.BudgetVersionConflict() },
        { AccountErrorCode.AnnualBudgetSubCategoryNotInAccount, AccountErrors.BudgetSubCategoryNotInAccount() },
        { AccountErrorCode.AnnualBudgetDuplicateSubCategory, AccountErrors.BudgetDuplicateSubCategory() },
        { AccountErrorCode.AnnualBudgetInvalidAmounts, AccountErrors.BudgetInvalidAmounts() },
        { AccountErrorCode.AnnualBudgetYearOutOfRange, AccountErrors.BudgetYearOutOfRange() },
        { AccountErrorCode.BudgetAreasTotalNot100, AccountErrors.BudgetAreasTotalNot100() },
        { AccountErrorCode.BudgetAreasDuplicateSubCategory, AccountErrors.BudgetAreasDuplicateSubCategory() },
        { AccountErrorCode.BudgetAreasDefaultRequired, AccountErrors.BudgetAreasDefaultRequired() },
        { AccountErrorCode.BudgetAreasInvalid, AccountErrors.BudgetAreasInvalid() },
        { AccountErrorCode.SubCategoryLimitReached, AccountErrors.SubCategoryLimitReached() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.NameRequired, AccountErrors.MovementNameRequired() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.CategoryOrLines, AccountErrors.MovementCategoryOrLines() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.LinesMustAddUp, AccountErrors.MovementLinesMustAddUp() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.LinesMixTypes, AccountErrors.MovementLinesMixTypes() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.InvoiceRequired, AccountErrors.MovementInvoiceRequired() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.InvoicePaymentShape, AccountErrors.MovementInvoicePaymentShape() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.PaymentMethodInactive, AccountErrors.MovementPaymentMethodInactive() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.InvalidInstallment, AccountErrors.MovementInvalidInstallment() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.EditedInApp, AccountErrors.MovementEditedInApp() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.OneInstallmentAtATime, AccountErrors.MovementOneInstallmentAtATime() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.CategoryTypeMismatch, AccountErrors.MovementCategoryTypeMismatch() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.InvalidDiscount, AccountErrors.MovementInvalidDiscount() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.InvalidCardCredit, AccountErrors.MovementInvalidCardCredit() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.DiscountOnlyOnExpense, AccountErrors.MovementDiscountOnlyOnExpense() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.RestoreWindowOver, AccountErrors.MovementRestoreWindowOver() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.NotDeleted, AccountErrors.MovementNotDeleted() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.NotRevertable, AccountErrors.MovementNotRevertable() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.AttachmentNotFound, AccountErrors.AttachmentNotFound() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.RecurrenceNotFound, AccountErrors.RecurrenceNotFound() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.ValueMustBeGreaterThanZero, AccountErrors.MovementInvalidValue() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.TransferCardRequired, AccountErrors.TransferCardRequired() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.TransferShape, AccountErrors.TransferShape() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.TransferDateInFuture, AccountErrors.TransferDateInFuture() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.TransferTypeImmutable, AccountErrors.TransferTypeImmutable() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.TransferFeeInvalid, AccountErrors.TransferFeeInvalid() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.TransferFeeSubCategoryUnavailable, AccountErrors.TransferFeeSubCategoryUnavailable() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.TransferParentInvalid, AccountErrors.TransferParentInvalid() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.TransferFeeFollowsAdvance, AccountErrors.TransferFeeFollowsAdvance() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.AdvanceInInstallmentsIsFixed, AccountErrors.AdvanceInInstallmentsIsFixed() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.SplitPaymentIsFixed, AccountErrors.SplitPaymentIsFixed() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.InvalidSplitPayment, AccountErrors.InvalidSplitPayment() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.SubCategoryNotInAccount, AccountErrors.SubCategoryNotFound() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.PaymentMethodNotInAccount, AccountErrors.PaymentMethodNotFound() },
        { AccountErrorCode.FinancialMovementNotFound, AccountErrors.MovementNotFound() },
        { AccountErrorCode.FinancialMovementSubCategoryNotFound, AccountErrors.SubCategoryNotFound() },
        { AccountErrorCode.FinancialMovementPaymentMethodNotFound, AccountErrors.PaymentMethodNotFound() },
        { AccountErrorCode.CategoryNameAlreadyExists, AccountErrors.CategoryNameTaken() },
        { AccountErrorCode.PaymentMethodNameAlreadyExists, AccountErrors.PaymentMethodNameTaken() },
        { AccountErrorCode.TemplateCannotBeDeleted, AccountErrors.TemplateCannotBeDeleted() },
        { AccountErrorCode.HasMovements, AccountErrors.HasMovements() },
        { AccountErrorCode.HasTrashedMovements, AccountErrors.HasTrashedMovements() },
        { AccountErrorCode.PaymentMethodLocked, AccountErrors.PaymentMethodLocked() },
        { AccountErrorCode.InvalidPeriod, AccountErrors.InvalidPeriod() },
        { Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.OutsidePeriod, AccountErrors.MovementOutsidePeriod() },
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
        { AccountErrorCode.CategoryLinkDistributionMismatch, new ErrorModel((int)AccountErrorCode.CategoryLinkDistributionMismatch, "Distribution does not match planned monthly amount.", "plannedMonthlyAmount") },
    };

    public static async Task HandleResultAccount<T>(DomainResult result,
        ApplicationResult<T> notifier) where T : class?
    {
        await HandleResult.Handle<T>(result, notifier, _errorsMapping);
    }
}
