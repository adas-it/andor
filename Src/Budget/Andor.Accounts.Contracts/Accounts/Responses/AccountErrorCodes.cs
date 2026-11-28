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
}
