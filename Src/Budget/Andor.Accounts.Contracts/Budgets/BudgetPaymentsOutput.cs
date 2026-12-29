namespace Andor.Accounts.Contracts.Budgets;

/// <summary>
/// Yearly recurring payments and monthly expense totals per subcategory, used by the Budget screen to compute reserves.
/// Exact contract: <c>contract/repeat-and-reserve.json</c> (<c>budget-payments</c>).
/// </summary>
public record BudgetPaymentsOutput(
    int Year,
    string? Currency,
    int FirstOpenMonth,
    IReadOnlyList<int> LockedMonths,
    IReadOnlyList<BudgetPaymentSubCategoryOutput> SubCategories);

public record BudgetPaymentSubCategoryOutput(
    string SubCategoryId,
    decimal MonthlyAmount,
    bool LongInterval,
    decimal[] Totals,
    IReadOnlyList<BudgetPaymentSeriesOutput> Series,
    IReadOnlyList<BudgetPaymentItemOutput> Payments);

public record BudgetPaymentSeriesOutput(
    string RecurrenceId,
    string Name,
    decimal Value,
    decimal MonthlyAmount,
    bool LongInterval,
    string? NextMovementId,
    BudgetPaymentSeriesRuleOutput Rule);

public record BudgetPaymentSeriesRuleOutput(
    string StartDate,
    string Unit,
    int Every,
    IReadOnlyList<int> Weekdays,
    string MonthBy,
    int? DayOfMonth,
    int? WeekOrdinal,
    string? EndDate,
    int? Count);

public record BudgetPaymentItemOutput(
    string Date,
    string Name,
    decimal Value,
    string Status,
    string? MovementId,
    string RecurrenceId);
