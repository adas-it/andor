using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Contracts.FinancialMovements.Response;

public record ListFinancialMovementsOutput
    : PaginatedListOutput<FinancialMovementOutput>
{
    public ListFinancialMovementsOutput(
        int page,
        int perPage,
        int total,
        IReadOnlyList<FinancialMovementOutput> items)
        : base(page, perPage, total, items)
    {
    }

    /// <summary>Totals of the month and of the filter (computed on the server).</summary>
    public MovementsSummaryOutput? Summary { get; init; }
}
