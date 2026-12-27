using Andor.Domain.Common.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts.Errors;

public sealed record AccountErrorCode
{
    public static readonly DomainErrorCode AccountErrorOnDelete = DomainErrorCode.New(3_001);
    public static readonly DomainErrorCode AccountShouldHaveOneOwner = DomainErrorCode.New(3_002);
    public static readonly DomainErrorCode CurrencyNotFound = DomainErrorCode.New(3_003);
    public static readonly DomainErrorCode NameCannotBeNull = DomainErrorCode.New(3_004);
    public static readonly DomainErrorCode CurrencyCannotBeNull = DomainErrorCode.New(3_005);

    // AddTemplateCategory errors
    public static readonly DomainErrorCode CategoryCannotBeNull = DomainErrorCode.New(3_100);
    public static readonly DomainErrorCode CategoryMustBeTemplate = DomainErrorCode.New(3_101);
    public static readonly DomainErrorCode CategoryAlreadyAdded = DomainErrorCode.New(3_102);
    public static readonly DomainErrorCode CannotAddDeletedCategory = DomainErrorCode.New(3_103);
    public static readonly DomainErrorCode UserNotMember = DomainErrorCode.New(3_104);
    public static readonly DomainErrorCode InsufficientPermissions = DomainErrorCode.New(3_105);

    // AddTemplateSubCategory errors
    public static readonly DomainErrorCode SubCategoryCannotBeNull = DomainErrorCode.New(3_200);
    public static readonly DomainErrorCode SubCategoryMustBeTemplate = DomainErrorCode.New(3_201);
    public static readonly DomainErrorCode SubCategoryAlreadyAdded = DomainErrorCode.New(3_202);
    public static readonly DomainErrorCode SubCategoryCategoryNotInAccount = DomainErrorCode.New(3_203);
    public static readonly DomainErrorCode PaymentMethodShouldBeSameTypeAsCategory = DomainErrorCode.New(3_204);
    public static readonly DomainErrorCode SubCategoryPaymentMethodNotInAccount = DomainErrorCode.New(3_205);
    public static readonly DomainErrorCode SubCategoryCategoryNotFound = DomainErrorCode.New(3_206);
    public static readonly DomainErrorCode SubCategoryDefaultPaymentMethodNotFound = DomainErrorCode.New(3_207);
    public static readonly DomainErrorCode SubCategoryNameAlreadyExists = DomainErrorCode.New(3_208);

    // Categories and payment methods screen
    public static readonly DomainErrorCode SubCategoryLimitReached = DomainErrorCode.New(3_209);
    public static readonly DomainErrorCode CategoryNameAlreadyExists = DomainErrorCode.New(3_210);
    public static readonly DomainErrorCode PaymentMethodNameAlreadyExists = DomainErrorCode.New(3_211);
    public static readonly DomainErrorCode TemplateCannotBeDeleted = DomainErrorCode.New(3_212);
    /// <summary>The notification message is the number of movements.</summary>
    public static readonly DomainErrorCode HasMovements = DomainErrorCode.New(3_213);
    /// <summary>The notification message is the number of movements in the trash that would be gone for good.</summary>
    public static readonly DomainErrorCode HasTrashedMovements = DomainErrorCode.New(3_222);
    public static readonly DomainErrorCode PaymentMethodLocked = DomainErrorCode.New(3_214);
    public static readonly DomainErrorCode InvalidPeriod = DomainErrorCode.New(3_290);
    public static readonly DomainErrorCode HolderNotMember = DomainErrorCode.New(3_215);
    public static readonly DomainErrorCode PaymentMethodKindNotAllowed = DomainErrorCode.New(3_216);
    public static readonly DomainErrorCode SubCategoryTypeMismatch = DomainErrorCode.New(3_217);
    public static readonly DomainErrorCode CategoryNotFound = DomainErrorCode.New(3_218);
    public static readonly DomainErrorCode SubCategoryNotFound = DomainErrorCode.New(3_219);
    public static readonly DomainErrorCode PaymentMethodNotFound = DomainErrorCode.New(3_220);
    public static readonly DomainErrorCode InvalidVisuals = DomainErrorCode.New(3_221);

    // AddTemplatePaymentMethod errors
    public static readonly DomainErrorCode PaymentMethodCannotBeNull = DomainErrorCode.New(3_300);
    public static readonly DomainErrorCode PaymentMethodMustBeTemplate = DomainErrorCode.New(3_301);
    public static readonly DomainErrorCode PaymentMethodAlreadyAdded = DomainErrorCode.New(3_302);
    public static readonly DomainErrorCode CannotAddDeletedPaymentMethod = DomainErrorCode.New(3_303);

    // LinkMember errors
    public static readonly DomainErrorCode UserCannotBeNull = DomainErrorCode.New(3_400);
    public static readonly DomainErrorCode UserAlreadyMember = DomainErrorCode.New(3_401);
    public static readonly DomainErrorCode OnlyOwnerCanLinkMembers = DomainErrorCode.New(3_402);
    public static readonly DomainErrorCode BillingOwnerCannotLeave = DomainErrorCode.New(3_403);
    public static readonly DomainErrorCode InvalidOpeningBalance = DomainErrorCode.New(3_404);

    // InviteMember errors
    public static readonly DomainErrorCode InviteCannotBeNull = DomainErrorCode.New(3_500);
    public static readonly DomainErrorCode InviteAlreadyExists = DomainErrorCode.New(3_501);
    public static readonly DomainErrorCode OnlyOwnerCanInviteMembers = DomainErrorCode.New(3_502);
    public static readonly DomainErrorCode CannotInviteExistingMember = DomainErrorCode.New(3_503);
    public static readonly DomainErrorCode InviteNotFound = DomainErrorCode.New(3_504);
    public static readonly DomainErrorCode UserNotInvited = DomainErrorCode.New(3_505);
    public static readonly DomainErrorCode InviteExpired = DomainErrorCode.New(3_506);

    // FinancialMovement errors
    public static readonly DomainErrorCode FinancialMovementCannotBeNull = DomainErrorCode.New(3_600);
    public static readonly DomainErrorCode FinancialMovementSubCategoryNotInAccount = DomainErrorCode.New(3_601);
    public static readonly DomainErrorCode FinancialMovementPaymentMethodNotInAccount = DomainErrorCode.New(3_602);
    public static readonly DomainErrorCode FinancialMovementCategoryNotInAccount = DomainErrorCode.New(3_603);
    public static readonly DomainErrorCode FinancialMovementPaymentMethodTypeMismatch = DomainErrorCode.New(3_604);
    public static readonly DomainErrorCode FinancialMovementSubCategoryNotFound = DomainErrorCode.New(3_605);
    public static readonly DomainErrorCode FinancialMovementPaymentMethodNotFound = DomainErrorCode.New(3_606);
    public static readonly DomainErrorCode FinancialMovementNotFound = DomainErrorCode.New(3_607);

    // Plan limits (ADR-0010): the plan of the budget's billing owner does not allow one more resource
    public static readonly DomainErrorCode PlanLimitReached = DomainErrorCode.New(3_700);

    // Start month (onboarding)
    public static readonly DomainErrorCode InvalidStartMonth = DomainErrorCode.New(3_800);

    // Annual budget
    public static readonly DomainErrorCode AnnualBudgetVersionConflict = DomainErrorCode.New(3_900);
    public static readonly DomainErrorCode AnnualBudgetSubCategoryNotInAccount = DomainErrorCode.New(3_901);
    public static readonly DomainErrorCode AnnualBudgetDuplicateSubCategory = DomainErrorCode.New(3_902);
    public static readonly DomainErrorCode AnnualBudgetInvalidAmounts = DomainErrorCode.New(3_903);
    public static readonly DomainErrorCode AnnualBudgetYearOutOfRange = DomainErrorCode.New(3_904);

    // Budget areas (metas por área)
    public static readonly DomainErrorCode BudgetAreasTotalNot100 = DomainErrorCode.New(3_910);
    public static readonly DomainErrorCode BudgetAreasDuplicateSubCategory = DomainErrorCode.New(3_911);
    public static readonly DomainErrorCode BudgetAreasDefaultRequired = DomainErrorCode.New(3_912);
    public static readonly DomainErrorCode BudgetAreasInvalid = DomainErrorCode.New(3_913);

    // Planning (bens, metas, tarefas — ID-only links)
    public static readonly DomainErrorCode CategoryLinkInvalid = DomainErrorCode.New(3_920);
    public static readonly DomainErrorCode CategoryLinkDistributionMismatch = DomainErrorCode.New(3_921);
    public static readonly DomainErrorCode FinancialMovementAssetRequired = DomainErrorCode.New(3_922);
    public static readonly DomainErrorCode NoActivePaymentMethod = DomainErrorCode.New(3_923);
}
