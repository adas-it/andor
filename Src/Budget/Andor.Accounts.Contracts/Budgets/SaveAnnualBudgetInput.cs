namespace Andor.Accounts.Contracts.Budgets;

/// <summary>Replaces the whole year. <see cref="Version"/> is the one the client loaded (0 for a budget never saved).</summary>
public record SaveAnnualBudgetInput
{
    public int Version { get; init; }
    public List<AnnualBudgetLineInput> Lines { get; init; } = [];
}

/// <summary>12 amounts, January to December; zero or positive, at most 2 decimal places. <see cref="OpeningReserve"/> is optional; null preserves the stored value.</summary>
public record AnnualBudgetLineInput(Guid SubCategoryId, decimal[] Amounts, decimal? OpeningReserve = null);
