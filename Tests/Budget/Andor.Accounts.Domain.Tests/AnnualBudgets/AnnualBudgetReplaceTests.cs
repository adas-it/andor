using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.AnnualBudgets;
using Andor.Accounts.Domain.AnnualBudgets.DomainEvents;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using static Andor.Accounts.Domain.Tests.AnnualBudgets.AnnualBudgetFixture;

namespace Andor.Accounts.Domain.Tests.AnnualBudgets;

public class AnnualBudgetReplaceTests
{
    private readonly SubCategoryId _rent = SubCategoryId.New();
    private readonly SubCategoryId _food = SubCategoryId.New();
    private readonly Guid _userId = Guid.NewGuid();

    [Fact]
    public void Replace_WithValidLines_StoresThemBumpsVersionAndRaisesEvent()
    {
        var budget = NewBudget();

        var result = budget.Replace(0, [Line(_rent, Repeat(437)), Line(_food, OnlyIn(5, 250.5m))], Usable(_rent, _food), _userId);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, budget.Version);
        Assert.Equal(_userId, budget.UpdatedBy);
        Assert.NotNull(budget.UpdatedAt);
        Assert.Equal(2, budget.Lines.Count);
        Assert.Equal(250.5m, budget.Lines.Single(x => x.SubCategoryId == _food).Amounts[5]);
        var saved = Assert.Single(budget.Events.OfType<AnnualBudgetSavedDomainEvent>());
        Assert.Equal(1, saved.Version);
    }

    [Fact]
    public void Replace_DropsLinesWithOnlyZeros()
    {
        var budget = NewBudget();

        var result = budget.Replace(0, [Line(_rent, Repeat(10)), Line(_food, Repeat(0))], Usable(_rent, _food), _userId);

        Assert.True(result.IsSuccess);
        Assert.Equal(_rent, Assert.Single(budget.Lines).SubCategoryId);
    }

    [Fact]
    public void Replace_SecondSave_ReplacesTheWholeYear()
    {
        var budget = NewBudget();
        _ = budget.Replace(0, [Line(_rent), Line(_food)], Usable(_rent, _food), _userId);

        var result = budget.Replace(1, [Line(_food, Repeat(5))], Usable(_rent, _food), _userId);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, budget.Version);
        Assert.Equal(_food, Assert.Single(budget.Lines).SubCategoryId);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Replace_WithWrongVersion_FailsWithConflict(int version)
    {
        var budget = NewBudget();

        var result = budget.Replace(version, [Line(_rent)], Usable(_rent), _userId);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.AnnualBudgetVersionConflict));
        Assert.Equal(0, budget.Version);
        Assert.Empty(budget.Lines);
        Assert.Empty(budget.Events);
    }

    [Fact]
    public void Replace_WithSubCategoryOfAnotherAccount_Fails()
    {
        var budget = NewBudget();

        var result = budget.Replace(0, [Line(SubCategoryId.New())], Usable(_rent), _userId);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.AnnualBudgetSubCategoryNotInAccount));
        Assert.Empty(budget.Lines);
    }

    [Fact]
    public void Replace_WithNegativeAmount_Fails()
        => AssertInvalidAmounts(OnlyIn(2, -1));

    [Fact]
    public void Replace_WithThreeDecimalPlaces_Fails()
        => AssertInvalidAmounts(OnlyIn(0, 10.125m));

    [Fact]
    public void Replace_WithElevenMonths_Fails()
        => AssertInvalidAmounts(Repeat(10).Take(11).ToArray());

    [Fact]
    public void Replace_AboveTheMaximumAmount_Fails()
        => AssertInvalidAmounts(OnlyIn(0, AnnualBudget.MaxAmount + 1));

    [Fact]
    public void Replace_WithRepeatedSubCategory_Fails()
    {
        var budget = NewBudget();

        var result = budget.Replace(0, [Line(_rent), Line(_rent, Repeat(1))], Usable(_rent), _userId);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.AnnualBudgetDuplicateSubCategory));
    }

    [Fact]
    public void Replace_KeepsAnUnchangedLineOfADeletedSubCategory()
    {
        var budget = NewBudget();
        _ = budget.Replace(0, [Line(_rent, Repeat(437)), Line(_food)], Usable(_rent, _food), _userId);

        // _rent was deleted afterwards: it is no longer usable, but its untouched line may stay.
        var result = budget.Replace(1, [Line(_rent, Repeat(437)), Line(_food, Repeat(1))], Usable(_food), _userId);

        Assert.True(result.IsSuccess);
        Assert.Contains(budget.Lines, x => x.SubCategoryId == _rent);
    }

    [Fact]
    public void Replace_ChangingALineOfADeletedSubCategory_Fails()
    {
        var budget = NewBudget();
        _ = budget.Replace(0, [Line(_rent, Repeat(437))], Usable(_rent), _userId);

        var result = budget.Replace(1, [Line(_rent, Repeat(500))], Usable(), _userId);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.AnnualBudgetSubCategoryNotInAccount));
    }

    [Fact]
    public void Replace_LeavingOutADeletedSubCategory_RemovesIt()
    {
        var budget = NewBudget();
        _ = budget.Replace(0, [Line(_rent, Repeat(437))], Usable(_rent), _userId);

        var result = budget.Replace(1, [], Usable(), _userId);

        Assert.True(result.IsSuccess);
        Assert.Empty(budget.Lines);
    }

    [Fact]
    public void Replace_AfterAFailure_CanSucceed()
    {
        var budget = NewBudget();
        _ = budget.Replace(5, [Line(_rent)], Usable(_rent), _userId);
        budget.ResetNotifications();

        var result = budget.Replace(0, [Line(_rent)], Usable(_rent), _userId);

        Assert.True(result.IsSuccess);
    }

    private void AssertInvalidAmounts(decimal[] amounts)
    {
        var budget = NewBudget();

        var result = budget.Replace(0, [Line(_rent, amounts)], Usable(_rent), _userId);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.AnnualBudgetInvalidAmounts));
        Assert.Empty(budget.Lines);
    }
}
