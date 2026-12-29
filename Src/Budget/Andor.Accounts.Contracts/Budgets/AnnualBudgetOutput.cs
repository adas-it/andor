using Andor.Accounts.Contracts.Accounts.Responses;

namespace Andor.Accounts.Contracts.Budgets;

/// <summary>
/// The planned amounts of a year. A year never saved has <c>Version = 0</c> and no lines. Planned values only: the
/// actual ones belong to a future "planned x actual" view.
/// </summary>
public record AnnualBudgetOutput(
    int Year,
    int Version,
    CurrencyOutput? Currency,
    DateTime? UpdatedAt,
    string? UpdatedBy,
    IReadOnlyList<AnnualBudgetLineOutput> Lines)
{
    /// <summary>Months out of the plan's history (spec avisos-limite §1d): their amounts come as 0 and are read-only.</summary>
    public IReadOnlyList<int> LockedMonths { get; init; } = [];
}

/// <summary>
/// One subcategory. <see cref="Deleted"/> lines belong to a subcategory deleted after the values were planned: they are
/// read-only and carry the <see cref="Name"/> and <see cref="CategoryId"/> the subcategory list no longer has.
/// </summary>
public record AnnualBudgetLineOutput(
    string SubCategoryId,
    decimal[] Amounts,
    string? Name = null,
    string? CategoryId = null,
    bool Deleted = false,
    decimal OpeningReserve = 0);
