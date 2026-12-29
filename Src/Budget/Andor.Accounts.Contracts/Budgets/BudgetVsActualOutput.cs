namespace Andor.Accounts.Contracts.Budgets;

/// <summary>
/// <c>GET .../budget/{year}/vs-actual</c> (spec Orçado x Realizado §2.1). Totals and statuses are computed by the client.
/// <c>CurrentMonth</c> is null when the year is not the current one. <c>Actual</c> is null in future months and in
/// <c>LockedMonths</c> (out of the plan's history: values never leave the server, spec avisos-limite §1d).
/// </summary>
public record BudgetVsActualOutput(
    int Year,
    string? Currency,
    int? CurrentMonth,
    IReadOnlyList<int> LockedMonths,
    IReadOnlyList<decimal?> CarryOver,
    IReadOnlyList<BudgetVsActualSectionOutput> Sections)
{
    /// <summary>True when the budget of the year was never saved (the client shows "Montar orçamento").</summary>
    public bool HasBudget { get; init; }
}

/// <summary><c>Type</c>: income | expense.</summary>
public record BudgetVsActualSectionOutput(string Type, IReadOnlyList<BudgetVsActualCategoryOutput> Categories);

public record BudgetVsActualCategoryOutput(
    string Id,
    string Name,
    string? Icon,
    string? Color,
    IReadOnlyList<BudgetVsActualSubCategoryOutput> SubCategories);

/// <summary>
/// 12 values each; <c>Planned</c> is 0 when nothing was planned, <c>Actual</c> and <c>FromSaved</c> are null for future/locked months.
/// <c>OpeningReserve</c> is the amount already set aside on January 1; <c>FromSaved</c> is the part of the month's realized spending
/// covered by what was set aside earlier (0 for subcategories without a long-interval recurrence or opening reserve).
/// </summary>
public record BudgetVsActualSubCategoryOutput(
    string Id,
    string Name,
    IReadOnlyList<decimal?> Planned,
    IReadOnlyList<decimal?> Actual,
    decimal OpeningReserve,
    IReadOnlyList<decimal?> FromSaved);
