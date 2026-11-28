using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.AnnualBudgets;

namespace Andor.Accounts.Domain.Tests.AnnualBudgets;

public class AnnualBudgetYearRangeTests
{
    private const int Now = 2026;

    [Theory]
    [InlineData(2025)]
    [InlineData(2026)]
    [InlineData(2031)]
    public void New_WithoutStartYear_AcceptsFromLastYearToFiveYearsAhead(int year)
    {
        var (result, budget) = AnnualBudget.New(AccountId.New(), year, null, Now);

        Assert.True(result.IsSuccess);
        Assert.Equal(year, budget!.Year);
        Assert.Equal(0, budget.Version);
        Assert.Empty(budget.Lines);
    }

    [Theory]
    [InlineData(2024)]
    [InlineData(2032)]
    public void New_WithoutStartYear_RejectsYearsOutside(int year)
        => AssertOutOfRange(year, null);

    [Fact]
    public void New_WithStartYear_AcceptsTheYearBeforeIt()
    {
        var (result, _) = AnnualBudget.New(AccountId.New(), 2021, 2022, Now);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void New_WithStartYear_RejectsTwoYearsBeforeIt()
        => AssertOutOfRange(2020, 2022);

    [Fact]
    public void New_WithStartYearNextYear_AcceptsTheCurrentYearOnly()
    {
        var (result, _) = AnnualBudget.New(AccountId.New(), 2026, 2027, Now);

        Assert.True(result.IsSuccess);
        AssertOutOfRange(2025, 2027);
    }

    private static void AssertOutOfRange(int year, int? startYear)
    {
        var (result, budget) = AnnualBudget.New(AccountId.New(), year, startYear, Now);

        Assert.True(result.IsFailure);
        Assert.Null(budget);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.AnnualBudgetYearOutOfRange));
    }
}
