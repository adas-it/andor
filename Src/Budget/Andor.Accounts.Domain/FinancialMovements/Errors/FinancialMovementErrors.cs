using Andor.Domain.Common.ValuesObjects;

namespace Andor.Accounts.Domain.FinancialMovements.Errors;

/// <summary>
/// Error messages for FinancialMovement domain operations.
/// </summary>
public static class FinancialMovementErrorMessages
{
    // Validation errors
    public const string ValueMustBeGreaterThanZero = "Value must be greater than zero.";
    public const string DateCannotBeTooFarInFuture = "Date cannot be more than 5 years in the future.";

    // Business rule errors (from Account aggregate operations)
    public const string FinancialMovementCannotBeNull = "Financial movement cannot be null.";
    public const string SubCategoryNotInAccount = "The subcategory does not belong to this account.";
    public const string PaymentMethodNotInAccount = "The payment method does not belong to this account.";
    public const string CategoryNotInAccount = "The category does not belong to this account.";
    public const string PaymentMethodTypeMismatch = "The payment method type must match the category type.";
    public const string NameRequired = "The movement needs a name (as it appears on the statement), up to 120 characters.";
    public const string CategoryOrLines = "A movement has either one subcategory or 2 to 20 lines.";
    public const string LinesMustAddUp = "The lines must add up to the movement value.";
    public const string LinesMixTypes = "All lines must be of the movement type.";
    public const string InvoiceRequired = "A credit card purchase needs its invoice (year and month).";
    public const string InvoicePaymentShape = "An invoice payment has no category, and needs the card and the invoice month.";
    public const string PaymentMethodInactive = "This payment method is deactivated in the account.";
    public const string OutsidePeriod = "The category or payment method is not used in the month of the movement.";
    public const string InvalidInstallment = "Invalid installment.";
    public const string InvalidDiscount = "The discount needs a value greater than zero (2 decimal places) and a supported kind.";
    public const string DiscountOnlyOnExpense = "Only an expense can have a discount.";
    public const string InvalidCardCredit =
        "A card credit needs a credit card, one category and a kind, and has no lines, discount, installments or repeat.";
    public const string EditedInApp =
        "Transfers, fees, purchases paid with more than one method and split categories are edited in the app.";
    public const string OneInstallmentAtATime = "Value and date change one installment at a time.";
    public const string CategoryTypeMismatch = "The category must be of the same type as the movement (expense or income).";
    public const string RestoreWindowOver = "Deleted movements can be restored for 30 days.";
    public const string NotDeleted = "The movement is not in the trash.";
    public const string NotRevertable = "Only the latest edit that was not reverted yet can be restored.";
    public const string AttachmentNotFound = "Attachment not found.";
    public const string RecurrenceNotFound = "Recurring movement not found.";
    public const string TransferCardRequired = "A card cash advance is made with an active credit card.";
    public const string TransferShape = "A transfer needs its kind, and has no category, lines, installments or recurrence.";
    public const string TransferDateInFuture = "A transfer is always realized: its date cannot be after today.";
    public const string TransferTypeImmutable = "The type of a movement does not change; delete it and add it again.";
    public const string TransferFeeInvalid = "The fee is only for a card cash advance, with a value greater than zero.";
    public const string TransferFeeSubCategoryUnavailable = "The account has no bank fees subcategory for the fee.";
    public const string TransferParentInvalid = "The fee must belong to a card cash advance of the account that has no fee yet and is not in the trash.";
    public const string TransferFeeFollowsAdvance = "The date, card and invoice of a fee are the ones of its cash advance: change them there.";
    public const string AdvanceInInstallmentsIsFixed = "The card of a cash advance in installments does not change: delete it and record it again.";
    public const string SplitPaymentIsFixed = "A purchase paid with more than one method does not change: delete it and record it again.";
    public const string InvalidSplitPayment = "A split payment is a single realized expense of 2 or 3 different methods whose values add up to the total, with no installments, lines or repetition.";
    public const string RepeatRuleInvalid = "Invalid repetition rule.";
    public const string RepeatPayslipMonthlyOnly = "A payslip can only repeat every month on the same day.";
    public const string PayslipNeedsIncome = "A payslip needs at least one income.";
}

/// <summary>
/// Error codes for FinancialMovement domain operations.
/// Codes in the 5000-5099 range.
/// </summary>
public sealed record FinancialMovementErrorCode
{
    public static readonly DomainErrorCode ValueMustBeGreaterThanZero = DomainErrorCode.New(5_000);
    public static readonly DomainErrorCode DateCannotBeTooFarInFuture = DomainErrorCode.New(5_001);

    public static readonly DomainErrorCode FinancialMovementCannotBeNull = DomainErrorCode.New(5_002);
    public static readonly DomainErrorCode SubCategoryNotInAccount = DomainErrorCode.New(5_003);
    public static readonly DomainErrorCode PaymentMethodNotInAccount = DomainErrorCode.New(5_004);
    public static readonly DomainErrorCode CategoryNotInAccount = DomainErrorCode.New(5_005);
    public static readonly DomainErrorCode PaymentMethodTypeMismatch = DomainErrorCode.New(5_006);
    public static readonly DomainErrorCode NameRequired = DomainErrorCode.New(5_007);
    public static readonly DomainErrorCode CategoryOrLines = DomainErrorCode.New(5_008);
    public static readonly DomainErrorCode LinesMustAddUp = DomainErrorCode.New(5_009);
    public static readonly DomainErrorCode LinesMixTypes = DomainErrorCode.New(5_010);
    public static readonly DomainErrorCode InvoiceRequired = DomainErrorCode.New(5_011);
    public static readonly DomainErrorCode InvoicePaymentShape = DomainErrorCode.New(5_012);
    public static readonly DomainErrorCode PaymentMethodInactive = DomainErrorCode.New(5_013);
    public static readonly DomainErrorCode OutsidePeriod = DomainErrorCode.New(5_090);
    public static readonly DomainErrorCode InvalidInstallment = DomainErrorCode.New(5_014);
    public static readonly DomainErrorCode RestoreWindowOver = DomainErrorCode.New(5_015);
    public static readonly DomainErrorCode NotDeleted = DomainErrorCode.New(5_016);
    public static readonly DomainErrorCode NotRevertable = DomainErrorCode.New(5_017);
    public static readonly DomainErrorCode AttachmentNotFound = DomainErrorCode.New(5_018);
    public static readonly DomainErrorCode RecurrenceNotFound = DomainErrorCode.New(5_019);
    public static readonly DomainErrorCode TransferCardRequired = DomainErrorCode.New(5_020);
    public static readonly DomainErrorCode TransferShape = DomainErrorCode.New(5_021);
    public static readonly DomainErrorCode TransferDateInFuture = DomainErrorCode.New(5_022);
    public static readonly DomainErrorCode TransferTypeImmutable = DomainErrorCode.New(5_023);
    public static readonly DomainErrorCode TransferFeeInvalid = DomainErrorCode.New(5_024);
    public static readonly DomainErrorCode TransferFeeSubCategoryUnavailable = DomainErrorCode.New(5_025);
    public static readonly DomainErrorCode TransferParentInvalid = DomainErrorCode.New(5_026);
    public static readonly DomainErrorCode TransferFeeFollowsAdvance = DomainErrorCode.New(5_029);
    public static readonly DomainErrorCode InvalidDiscount = DomainErrorCode.New(5_027);
    public static readonly DomainErrorCode DiscountOnlyOnExpense = DomainErrorCode.New(5_028);
    public static readonly DomainErrorCode AdvanceInInstallmentsIsFixed = DomainErrorCode.New(5_030);
    public static readonly DomainErrorCode SplitPaymentIsFixed = DomainErrorCode.New(5_031);
    public static readonly DomainErrorCode InvalidSplitPayment = DomainErrorCode.New(5_032);
    public static readonly DomainErrorCode InvalidCardCredit = DomainErrorCode.New(5_033);
    public static readonly DomainErrorCode EditedInApp = DomainErrorCode.New(5_034);
    public static readonly DomainErrorCode OneInstallmentAtATime = DomainErrorCode.New(5_035);
    public static readonly DomainErrorCode CategoryTypeMismatch = DomainErrorCode.New(5_036);
    public static readonly DomainErrorCode RepeatRuleInvalid = DomainErrorCode.New(5_037);
    public static readonly DomainErrorCode RepeatPayslipMonthlyOnly = DomainErrorCode.New(5_038);
    public static readonly DomainErrorCode PayslipNeedsIncome = DomainErrorCode.New(5_039);
}
