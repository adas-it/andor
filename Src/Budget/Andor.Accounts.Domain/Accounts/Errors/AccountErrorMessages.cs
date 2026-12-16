namespace Andor.Accounts.Domain.Accounts.Errors;

internal static class AccountErrorMessages
{
    public const string AccountShouldHaveOneOwner = "At least one member must have owner permission.";
    public const string BillingOwnerCannotLeave = "The person whose plan pays this account cannot leave or be removed.";
    public const string CurrencyNotFound = "Currency not found.";

    public const string NameCannotBeNull = "Name cannot be null.";
    public const string CurrencyCannotBeNull = "Currency cannot be null.";

    // AddTemplateCategory errors
    public const string CategoryCannotBeNull = "Category cannot be null.";
    public const string CategoryMustBeTemplate = "Only template categories can be added through this method.";
    public const string CategoryAlreadyAdded = "Category already added to this account.";
    public const string CannotAddDeletedCategory = "Cannot add a deleted category.";
    public const string UserNotMember = "User is not a member of this account.";
    public const string InsufficientPermissions = "User does not have sufficient permissions to perform this action. Editor or Owner permission required.";

    // AddTemplateSubCategory errors
    public const string SubCategoryCannotBeNull = "SubCategory cannot be null.";
    public const string SubCategoryMustBeTemplate = "Only template subcategories can be added through this method.";
    public const string SubCategoryAlreadyAdded = "SubCategory already added to this account.";
    public const string SubCategoryCategoryNotInAccount = "The subcategory's category must belong to this account.";
    public const string PaymentMethodShouldBeSameTypeAsCategory = "Default payment method must have the same movement type as the subcategory.";
    public const string SubCategoryPaymentMethodNotInAccount = "The subcategory's default payment method must belong to this account.";
    public const string SubCategoryCategoryNotFound = "Category not found.";
    public const string SubCategoryDefaultPaymentMethodNotFound = "Default payment method not found.";

    // AddTemplatePaymentMethod errors
    public const string PaymentMethodCannotBeNull = "PaymentMethod cannot be null.";
    public const string PaymentMethodMustBeTemplate = "Only template payment methods can be added through this method.";
    public const string PaymentMethodAlreadyAdded = "PaymentMethod already added to this account.";
    public const string CannotAddDeletedPaymentMethod = "Cannot add a deleted payment method.";

    // LinkMember errors
    public const string UserCannotBeNull = "User cannot be null.";
    public const string UserAlreadyMember = "User is already a member of this account.";
    public const string OnlyOwnerCanLinkMembers = "Only account owners can add new members.";

    // InviteMember errors
    public const string InviteCannotBeNull = "Invite cannot be null.";
    public const string InviteAlreadyExists = "An invite for this user already exists.";
    public const string OnlyOwnerCanInviteMembers = "Only account owners can invite new members.";
    public const string CannotInviteExistingMember = "Cannot invite a user who is already a member of this account.";
    public const string InviteNotFound = "Invite not found.";
    public const string UserNotInvited = "User is not invited to this account or the invite does not belong to this user.";
    public const string InviteExpired = "The invite has expired. Ask for a new one.";

    // FinancialMovement errors
    public const string FinancialMovementCannotBeNull = "Financial movement cannot be null.";
    public const string FinancialMovementSubCategoryNotInAccount = "The financial movement's subcategory must belong to this account.";
    public const string FinancialMovementPaymentMethodNotInAccount = "The financial movement's payment method must belong to this account.";
    public const string FinancialMovementCategoryNotInAccount = "The financial movement's category must belong to this account.";
    public const string FinancialMovementPaymentMethodTypeMismatch = "The payment method type must match the category type.";

    // Start month
    public const string InvalidStartMonth = "The start month must be a valid month of a recent or the next year.";

    // Subcategories
    public const string SubCategoryNameAlreadyExists = "This category already has a subcategory with this name.";
    public const string SubCategoryLimitReached = "A category can have up to 20 subcategories.";
    public const string CategoryNameAlreadyExists = "There is already a category of this type with this name.";
    public const string PaymentMethodNameAlreadyExists = "There is already a payment method with this name.";
    public const string TemplateCannotBeDeleted = "System items cannot be deleted.";
    public const string TemplateCannotMove = "A system subcategory cannot move to another category.";
    public const string PaymentMethodLocked = "This system payment method cannot be changed.";
    public const string InvalidPeriod = "The period must end in or after the month it starts.";
    public const string HolderNotMember = "The card holder must be a member of the account.";
    public const string PaymentMethodKindNotAllowed = "This kind of payment method cannot be created here.";
    public const string SubCategoryTypeMismatch = "A subcategory can only move to a category of the same type.";
    public const string CategoryNotFound = "Category not found in this account.";
    public const string SubCategoryNotFound = "Subcategory not found in this account.";
    public const string PaymentMethodNotFound = "Payment method not found in this account.";
    public const string InvalidVisuals = "Unknown icon or color (#RRGGBB).";

    // Annual budget
    public const string AnnualBudgetVersionConflict = "The budget was saved by someone else. Reload it and try again.";
    public const string AnnualBudgetSubCategoryNotInAccount = "Every budget line must be a subcategory of this account.";
    public const string AnnualBudgetDuplicateSubCategory = "A subcategory can appear only once in the budget.";
    public const string AnnualBudgetInvalidAmounts = "Each line needs 12 amounts, zero or positive, with at most 2 decimal places.";
    public const string AnnualBudgetYearOutOfRange = "The budget year must be between the year before the account starts and five years from now.";

    // Budget areas (metas por área)
    public const string BudgetAreasTotalNot100 = "The percents of the areas must add up to 100.";
    public const string BudgetAreasDuplicateSubCategory = "A subcategory can be in only one area.";
    public const string BudgetAreasDefaultRequired = "Exactly one area is the default one, and it cannot be removed.";
    public const string BudgetAreasInvalid = "Each area needs a name, a #RRGGBB color, a percent from 0 to 100 and spending subcategories of this account (up to 12 areas).";
}
