using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.AnnualBudgets;
using Andor.Accounts.Domain.SubCategories.ValueObjects;

namespace Andor.Accounts.Domain.Tests.AnnualBudgets;

public static class AnnualBudgetFixture
{
    public static int CurrentYear => DateTime.UtcNow.Year;

    /// <summary>A never-saved budget (version 0) of the current year, for an account without a start month.</summary>
    public static AnnualBudget NewBudget(int? year = null, int? accountStartYear = null)
    {
        var (result, budget) = AnnualBudget.New(AccountId.New(), year ?? CurrentYear, accountStartYear, CurrentYear);
        Assert.True(result.IsSuccess);
        return budget!;
    }

    public static decimal[] Repeat(decimal value) => Enumerable.Repeat(value, AnnualBudget.Months).ToArray();

    public static decimal[] OnlyIn(int monthIndex, decimal value)
    {
        var amounts = Repeat(0);
        amounts[monthIndex] = value;
        return amounts;
    }

    public static AnnualBudgetLineValues Line(SubCategoryId id, params decimal[] amounts)
        => new(id, amounts.Length == 0 ? Repeat(100) : amounts);

    public static HashSet<SubCategoryId> Usable(params SubCategoryId[] ids) => [.. ids];
}
