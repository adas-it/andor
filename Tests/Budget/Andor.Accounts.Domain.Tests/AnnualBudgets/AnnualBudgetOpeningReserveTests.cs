using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.AnnualBudgets;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using static Andor.Accounts.Domain.Tests.AnnualBudgets.AnnualBudgetFixture;

namespace Andor.Accounts.Domain.Tests.AnnualBudgets;

public sealed class AnnualBudgetOpeningReserveTests
{
    private readonly SubCategoryId _condo = SubCategoryId.New();
    private readonly SubCategoryId _water = SubCategoryId.New();
    private readonly Guid _userId = Guid.NewGuid();

    [Fact]
    public void Replace_KeepsLineWithTwelveZerosWhenOpeningReserveIsPositive()
    {
        var budget = NewBudget();

        var result = budget.Replace(0, [new(_condo, Repeat(0), 80m)], Usable(_condo), _userId);

        Assert.True(result.IsSuccess);
        var line = Assert.Single(budget.Lines);
        Assert.Equal(_condo, line.SubCategoryId);
        Assert.Equal(80m, line.OpeningReserve);
        Assert.All(line.Amounts, a => Assert.Equal(0m, a));
    }

    [Fact]
    public void Replace_WhenOpeningReserveIsNull_PreservesStoredOpeningReserve()
    {
        var budget = NewBudget();
        _ = budget.Replace(0, [new(_condo, Repeat(40m), 80m)], Usable(_condo), _userId);

        // Old client sends amounts without openingReserve (null)
        var result = budget.Replace(1, [new(_condo, Repeat(50m), null)], Usable(_condo), _userId);

        Assert.True(result.IsSuccess);
        var line = Assert.Single(budget.Lines);
        Assert.Equal(80m, line.OpeningReserve);
        Assert.All(line.Amounts, a => Assert.Equal(50m, a));
    }

    [Fact]
    public void Replace_WhenActiveSubCategoryWithOpeningReserveIsOmitted_PreservesItWithTwelveZeros()
    {
        var budget = NewBudget();
        _ = budget.Replace(0, [new(_condo, Repeat(40m), 80m), new(_water, Repeat(60m), 0m)], Usable(_condo, _water), _userId);

        // Old client omits _condo (e.g. all months zeroed)
        var result = budget.Replace(1, [new(_water, Repeat(65m), null)], Usable(_condo, _water), _userId);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, budget.Lines.Count);
        var condo = budget.Lines.Single(x => x.SubCategoryId == _condo);
        Assert.Equal(80m, condo.OpeningReserve);
        Assert.All(condo.Amounts, a => Assert.Equal(0m, a));
    }

    [Fact]
    public void Replace_WhenExplicitZeroSentWithTwelveZeros_RemovesLine()
    {
        var budget = NewBudget();
        _ = budget.Replace(0, [new(_condo, Repeat(0m), 80m)], Usable(_condo), _userId);

        var result = budget.Replace(1, [new(_condo, Repeat(0m), 0m)], Usable(_condo), _userId);

        Assert.True(result.IsSuccess);
        Assert.Empty(budget.Lines);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(10.125)]
    public void Replace_WithInvalidOpeningReserve_FailsWithInvalidAmounts(decimal badOpening)
    {
        var budget = NewBudget();

        var result = budget.Replace(0, [new(_condo, Repeat(40m), badOpening)], Usable(_condo), _userId);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.AnnualBudgetInvalidAmounts));
        Assert.Empty(budget.Lines);
    }

    [Fact]
    public void Replace_WithOpeningReserveAboveMaxAmount_FailsWithInvalidAmounts()
    {
        var budget = NewBudget();

        var result = budget.Replace(0, [new(_condo, Repeat(40m), AnnualBudget.MaxAmount + 1m)], Usable(_condo), _userId);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.AnnualBudgetInvalidAmounts));
    }

    [Fact]
    public void Replace_DeletedSubCategoryWithOpeningReserve_ReadOnlyAndRemovableWhenOmitted()
    {
        var budget = NewBudget();
        _ = budget.Replace(0, [new(_condo, Repeat(40m), 80m)], Usable(_condo), _userId);

        // Changing openingReserve on a deleted subcategory fails
        var changed = budget.Replace(1, [new(_condo, Repeat(40m), 90m)], Usable(), _userId);
        Assert.True(changed.IsFailure);
        Assert.Contains(changed.Errors, e => e.Error.Equals(AccountErrorCode.AnnualBudgetSubCategoryNotInAccount));

        budget.ResetNotifications();

        // Sending unchanged (including null openingReserve) keeps it
        var kept = budget.Replace(1, [new(_condo, Repeat(40m), null)], Usable(), _userId);
        Assert.True(kept.IsSuccess);
        Assert.Equal(80m, Assert.Single(budget.Lines).OpeningReserve);

        // Omitting deleted subcategory removes it (even with OpeningReserve > 0)
        var removed = budget.Replace(2, [], Usable(), _userId);
        Assert.True(removed.IsSuccess);
        Assert.Empty(budget.Lines);
    }
}
