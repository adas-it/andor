namespace Andor.Accounts.Contracts.Budgets;

/// <summary>
/// How the income should be split among areas (spec metas-por-area), with the planned and realized amounts of
/// <see cref="Year"/>. <see cref="IsCustomized"/> false = the default areas (nothing saved yet). Every spending
/// subcategory of the account is in exactly one area (the default one when nothing links it).
/// </summary>
public record BudgetAreasOutput(
    int Year,
    string? Currency,
    bool IsCustomized,
    decimal PlannedIncome,
    decimal ActualIncome,
    IReadOnlyList<BudgetAreaOutput> Areas);

/// <summary>One area: the target <see cref="Percent"/> and what was planned and realized in its subcategories in the year.</summary>
public record BudgetAreaOutput(
    string Id,
    string Name,
    string Color,
    decimal Percent,
    int Order,
    bool IsDefault,
    bool IsSavings,
    IReadOnlyList<string> SubCategoryIds,
    decimal PlannedAmount,
    decimal ActualAmount);

/// <summary>Replaces every area. The percents add up to 100; one area is the default one; a subcategory in one area only.</summary>
public record SaveBudgetAreasInput
{
    public List<BudgetAreaInput> Areas { get; init; } = [];
}

/// <summary><see cref="Id"/> null for a new area; <see cref="SubCategoryIds"/> of the default area are not stored (it takes the rest).</summary>
public record BudgetAreaInput(
    Guid? Id,
    string Name,
    string Color,
    decimal Percent,
    bool IsDefault,
    bool IsSavings,
    List<Guid>? SubCategoryIds);
