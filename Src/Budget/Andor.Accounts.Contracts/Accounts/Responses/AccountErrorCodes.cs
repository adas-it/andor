using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Contracts.Accounts.Responses;

internal sealed record AccountErrorCodes : ApplicationErrorCode
{
    private AccountErrorCodes(int original) : base(original)
    {
    }

    public static readonly AccountErrorCodes NotFound = new(14_000);
    public static readonly AccountErrorCodes AccountValidation = new(14_001);
    public static readonly AccountErrorCodes CurrencyNotFound = new(14_002);
    public static readonly AccountErrorCodes PlanLimitReached = new(16_004);
    public static readonly AccountErrorCodes ConcurrentChange = new(16_005);
    public static readonly AccountErrorCodes NotMember = new(16_006);
    public static readonly AccountErrorCodes SubCategoryNameTaken = new(16_020);
    public static readonly AccountErrorCodes BudgetVersionConflict = new(16_021);
    public static readonly AccountErrorCodes BudgetSubCategoryNotInAccount = new(16_022);
    public static readonly AccountErrorCodes BudgetDuplicateSubCategory = new(16_023);
    public static readonly AccountErrorCodes BudgetInvalidAmounts = new(16_024);
    public static readonly AccountErrorCodes BudgetYearOutOfRange = new(16_025);
    public static readonly AccountErrorCodes SubCategoryLimitReached = new(16_030);
    public static readonly AccountErrorCodes CategoryNameTaken = new(16_031);
    public static readonly AccountErrorCodes PaymentMethodNameTaken = new(16_032);
    public static readonly AccountErrorCodes TemplateCannotBeDeleted = new(16_033);
    public static readonly AccountErrorCodes HasMovements = new(16_034);
    public static readonly AccountErrorCodes PaymentMethodLocked = new(16_035);
    public static readonly AccountErrorCodes HolderNotMember = new(16_036);
    public static readonly AccountErrorCodes PaymentMethodKindNotAllowed = new(16_037);
    public static readonly AccountErrorCodes SubCategoryTypeMismatch = new(16_038);
    public static readonly AccountErrorCodes CategoryNotFound = new(16_039);
    public static readonly AccountErrorCodes SubCategoryNotFound = new(16_040);
    public static readonly AccountErrorCodes PaymentMethodNotFound = new(16_041);
    public static readonly AccountErrorCodes InvalidVisuals = new(16_042);
    public static readonly AccountErrorCodes InvalidCardFields = new(16_043);
    public static readonly AccountErrorCodes PaymentMethodNotUsable = new(16_044);
}

public record AccountErrors
{
    public static ErrorModel AccountNotFound() => new(AccountErrorCodes.NotFound, "Account Not Found.");
    public static ErrorModel AccountValidation() => new(AccountErrorCodes.AccountValidation, "Account Validation.");
    public static ErrorModel CurrencyNotFound() => new(AccountErrorCodes.CurrencyNotFound, "Currency Not Found.");

    /// <summary>The plan of the budget's billing owner does not allow one more; the inner message names the limit.</summary>
    public static ErrorModel PlanLimitReached() => new(AccountErrorCodes.PlanLimitReached, "Plan limit reached.");

    public static ErrorModel ConcurrentChange() => new(AccountErrorCodes.ConcurrentChange, "Changed by another request. Try again.");

    public static ErrorModel NotMember() => new(AccountErrorCodes.NotMember, "User is not a member of this account.");

    public static ErrorModel SubCategoryNameTaken() => new(AccountErrorCodes.SubCategoryNameTaken, "This category already has a subcategory with this name.");

    /// <summary>Someone saved the budget after it was loaded: the client offers to reload it.</summary>
    public static ErrorModel BudgetVersionConflict() => new(AccountErrorCodes.BudgetVersionConflict, "The budget was saved by someone else.");

    public static ErrorModel BudgetSubCategoryNotInAccount() => new(AccountErrorCodes.BudgetSubCategoryNotInAccount, "A budget line is not a subcategory of this account.");

    public static ErrorModel BudgetDuplicateSubCategory() => new(AccountErrorCodes.BudgetDuplicateSubCategory, "A subcategory appears more than once.");

    public static ErrorModel BudgetInvalidAmounts() => new(AccountErrorCodes.BudgetInvalidAmounts, "Each line needs 12 amounts, zero or positive, with at most 2 decimal places.");

    public static ErrorModel BudgetYearOutOfRange() => new(AccountErrorCodes.BudgetYearOutOfRange, "This year cannot be planned.");

    public static ErrorModel SubCategoryLimitReached() => new(AccountErrorCodes.SubCategoryLimitReached, "A category can have up to 20 subcategories.");
    public static ErrorModel CategoryNameTaken() => new(AccountErrorCodes.CategoryNameTaken, "There is already a category of this type with this name.");
    public static ErrorModel PaymentMethodNameTaken() => new(AccountErrorCodes.PaymentMethodNameTaken, "There is already a payment method with this name.");
    public static ErrorModel TemplateCannotBeDeleted() => new(AccountErrorCodes.TemplateCannotBeDeleted, "System items cannot be deleted.");

    /// <summary>The inner message is the number of movements.</summary>
    public static ErrorModel HasMovements() => new(AccountErrorCodes.HasMovements, "Used by movements.");
    public static ErrorModel PaymentMethodLocked() => new(AccountErrorCodes.PaymentMethodLocked, "This system payment method cannot be changed.");
    public static ErrorModel HolderNotMember() => new(AccountErrorCodes.HolderNotMember, "The card holder must be a member of the account.");
    public static ErrorModel PaymentMethodKindNotAllowed() => new(AccountErrorCodes.PaymentMethodKindNotAllowed, "This kind of payment method cannot be created here.");
    public static ErrorModel SubCategoryTypeMismatch() => new(AccountErrorCodes.SubCategoryTypeMismatch, "A subcategory can only move to a category of the same type.");
    public static ErrorModel CategoryNotFound() => new(AccountErrorCodes.CategoryNotFound, "Category not found.");
    public static ErrorModel SubCategoryNotFound() => new(AccountErrorCodes.SubCategoryNotFound, "Subcategory not found.");
    public static ErrorModel PaymentMethodNotFound() => new(AccountErrorCodes.PaymentMethodNotFound, "Payment method not found.");
    public static ErrorModel InvalidVisuals() => new(AccountErrorCodes.InvalidVisuals, "Unknown icon or color.");
    public static ErrorModel InvalidCardFields() => new(AccountErrorCodes.InvalidCardFields, "Closing and due days must be 1–31 and the limit ≥ 0.");
    public static ErrorModel PaymentMethodNotUsable() => new(AccountErrorCodes.PaymentMethodNotUsable, "The payment method is not active in this account.");
}
