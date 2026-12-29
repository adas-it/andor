using Andor.Accounts.Domain.AnnualBudgets.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;

namespace Andor.Accounts.Domain.AnnualBudgets;

/// <summary>The 12 planned amounts (January to December) of one subcategory in an <see cref="AnnualBudget"/>.</summary>
public class AnnualBudgetLine
{
    /// <summary>Row identity: a replaced budget gets new lines, so this never clashes with the rows being removed.</summary>
    public Guid Id { get; private set; }
    public AnnualBudgetId AnnualBudgetId { get; private set; }
    public SubCategoryId SubCategoryId { get; private set; }

    public decimal M01 { get; private set; }
    public decimal M02 { get; private set; }
    public decimal M03 { get; private set; }
    public decimal M04 { get; private set; }
    public decimal M05 { get; private set; }
    public decimal M06 { get; private set; }
    public decimal M07 { get; private set; }
    public decimal M08 { get; private set; }
    public decimal M09 { get; private set; }
    public decimal M10 { get; private set; }
    public decimal M11 { get; private set; }
    public decimal M12 { get; private set; }

    /// <summary>Amount already set aside on January 1st of the year for this subcategory's reserve.</summary>
    public decimal OpeningReserve { get; private set; }

    /// <summary>January to December.</summary>
    public IReadOnlyList<decimal> Amounts => [M01, M02, M03, M04, M05, M06, M07, M08, M09, M10, M11, M12];

    protected AnnualBudgetLine()
    {
    }

    internal static AnnualBudgetLine New(
        AnnualBudgetId budgetId,
        SubCategoryId subCategoryId,
        IReadOnlyList<decimal> amounts,
        decimal openingReserve = 0m)
        => new()
        {
            Id = Guid.NewGuid(),
            AnnualBudgetId = budgetId,
            SubCategoryId = subCategoryId,
            M01 = amounts[0], M02 = amounts[1], M03 = amounts[2], M04 = amounts[3],
            M05 = amounts[4], M06 = amounts[5], M07 = amounts[6], M08 = amounts[7],
            M09 = amounts[8], M10 = amounts[9], M11 = amounts[10], M12 = amounts[11],
            OpeningReserve = openingReserve,
        };
}
