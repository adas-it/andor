namespace Andor.Accounts.Contracts.Budgets;

public sealed record CategoryLinkInput(
    Guid? Id,
    Guid SubCategoryId,
    Guid? AssetId,
    Guid? GoalId,
    decimal? PlannedMonthlyAmount);

public sealed record SaveCategoryLinksInput(List<CategoryLinkInput> Links);

public sealed record CategoryLinkOutput(
    Guid Id,
    Guid SubCategoryId,
    string SubCategoryName,
    Guid CategoryId,
    string CategoryName,
    decimal SubCategoryPlannedMonthly,
    Guid? AssetId,
    Guid? GoalId,
    decimal? PlannedMonthlyAmount);

public sealed record CategoryLinksOutput(
    int Year,
    int Month,
    List<CategoryLinkOutput> Links);
