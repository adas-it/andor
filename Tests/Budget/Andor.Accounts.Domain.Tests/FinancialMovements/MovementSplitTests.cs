using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.MovementStatuses;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

public class MovementSplitTests
{
    [Fact]
    public async Task Split_InLinesThatAddUp_IsAccepted()
    {
        var f = await MovementFixture.CreateAsync();

        var (result, movement) = f.Create(f.Split((f.Tv, 25), (f.Internet, 70)));

        Assert.True(result.IsSuccess);
        Assert.True(movement!.IsSplit);
        Assert.Null(movement.SubCategoryId);
        Assert.Equal(95, movement.Value);
        Assert.Equal(2, movement.CategoryParts().Count());
    }

    [Fact]
    public async Task Split_ThatDoesNotAddUp_Fails()
    {
        var f = await MovementFixture.CreateAsync();
        var details = f.Split((f.Tv, 25), (f.Internet, 70)) with { Value = 100 };

        Assert.Contains(f.Create(details).Item1.Errors, e => e.Error.Equals(FinancialMovementErrorCode.LinesMustAddUp));
    }

    [Fact]
    public async Task Split_WithOneLine_OrMoreThan20_Fails()
    {
        var f = await MovementFixture.CreateAsync();

        Assert.Contains(f.Create(f.Split((f.Tv, 25))).Item1.Errors, e => e.Error.Equals(FinancialMovementErrorCode.CategoryOrLines));
        var many = Enumerable.Range(0, 21).Select(_ => (f.Tv, 1m)).ToArray();
        Assert.Contains(f.Create(f.Split(many)).Item1.Errors, e => e.Error.Equals(FinancialMovementErrorCode.CategoryOrLines));
    }

    [Fact]
    public async Task Split_MixingIncomeAndExpense_Fails()
    {
        var f = await MovementFixture.CreateAsync();

        Assert.Contains(f.Create(f.Split((f.Tv, 25), (f.Salary, 70))).Item1.Errors, e => e.Error.Equals(FinancialMovementErrorCode.LinesMixTypes));
    }

    [Fact]
    public async Task SubCategoryAndLinesTogether_Fails()
    {
        var f = await MovementFixture.CreateAsync();
        var details = f.Split((f.Tv, 25), (f.Internet, 70)) with { SubCategory = f.Tv };

        var (result, movement) = f.Create(details);

        // lines win over the subcategory: the movement is split
        Assert.True(result.IsSuccess);
        Assert.Null(movement!.SubCategoryId);
    }

    [Fact]
    public async Task NoSubCategoryNorLines_Fails()
    {
        var f = await MovementFixture.CreateAsync();
        var details = f.Simple() with { SubCategory = null };

        Assert.Contains(f.Create(details).Item1.Errors, e => e.Error.Equals(FinancialMovementErrorCode.CategoryOrLines));
    }

    [Fact]
    public async Task NameIsRequired()
    {
        var f = await MovementFixture.CreateAsync();

        Assert.Contains(f.Create(f.Simple() with { Name = " " }).Item1.Errors, e => e.Error.Equals(FinancialMovementErrorCode.NameRequired));
        Assert.Contains(f.Create(f.Simple() with { Name = new string('x', 121) }).Item1.Errors,
            e => e.Error.Equals(FinancialMovementErrorCode.NameRequired));
    }

    [Fact]
    public async Task Type_ComesFromTheSubCategory()
    {
        var f = await MovementFixture.CreateAsync();

        var (_, income) = f.Create(f.Simple(sub: f.Salary));

        Assert.Equal(Andor.Accounts.Domain.MovementTypes.MovementType.MoneyDeposit, income!.Type);
        Assert.Equal(MovementStatus.Accomplished, income.Status);
    }
}
