using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.BudgetAreas;
using Andor.Accounts.Domain.SubCategories.ValueObjects;

namespace Andor.Accounts.Domain.Tests.BudgetAreas;

public class BudgetAreaPlanReplaceTests
{
    private static readonly AccountId Account = AccountId.New();
    private readonly SubCategoryId _inv = SubCategoryId.New();
    private readonly SubCategoryId _edu = SubCategoryId.New();
    private readonly SubCategoryId _food = SubCategoryId.New();

    private HashSet<SubCategoryId> Spending => [_inv, _edu, _food];

    [Fact]
    public void Replace_WithValidAreas_BuildsCustomizedPlanAndAssignsUnlinkedToDefault()
    {
        var values = new List<BudgetAreaValues>
        {
            new(null, "Investimentos", "#00796B", 35, IsDefault: false, IsSavings: true, [_inv]),
            new(null, "Dia a dia", "#1E88E5", 65, IsDefault: true, IsSavings: false, []),
        };

        var (result, plan) = BudgetAreaPlan.Replace(Account, values, Spending, current: null);

        Assert.True(result.IsSuccess);
        Assert.NotNull(plan);
        Assert.True(plan.IsCustomized);
        Assert.Equal(2, plan.Areas.Count);
        Assert.Equal([_inv], plan.SubCategoriesOf(plan.Areas[0], Spending));
        Assert.Equal([_edu, _food], plan.SubCategoriesOf(plan.DefaultArea, Spending));
        Assert.Empty(plan.DefaultArea.SubCategories);
    }

    [Fact]
    public void Replace_WithoutDeductions_KeepsTheDefaultsOutOfEveryArea()
    {
        var socialSecurity = SubCategoryId.Load(IncomeDeductions.SocialSecurity);
        var incomeTax = SubCategoryId.Load(IncomeDeductions.PersonalIncomeTax);
        HashSet<SubCategoryId> spending = [_inv, _food, socialSecurity, incomeTax];
        var values = new List<BudgetAreaValues>
        {
            new(null, "Investimentos", "#00796B", 35, IsDefault: false, IsSavings: true, [_inv, socialSecurity]),
            new(null, "Dia a dia", "#1E88E5", 65, IsDefault: true, IsSavings: false, []),
        };

        var (result, plan) = BudgetAreaPlan.Replace(Account, values, spending, current: null);

        Assert.True(result.IsSuccess);
        Assert.Equal(_inv, Assert.Single(plan!.Areas[0].SubCategories).SubCategoryId);
        Assert.Equal([_inv], plan.SubCategoriesOf(plan.Areas[0], spending));
        Assert.Equal([_food], plan.SubCategoriesOf(plan.DefaultArea, spending));
        Assert.True(plan.IsDeduction(socialSecurity));
        Assert.True(plan.IsDeduction(incomeTax));
    }

    [Fact]
    public void Replace_WithChosenDeductions_ReplacesTheDefaultsAndSurvivesLoad()
    {
        var incomeTax = SubCategoryId.Load(IncomeDeductions.PersonalIncomeTax);
        HashSet<SubCategoryId> spending = [_inv, _food, incomeTax];
        var values = new List<BudgetAreaValues> { new(null, "Dia a dia", "#1E88E5", 100, IsDefault: true, IsSavings: false, []) };

        var (result, saved) = BudgetAreaPlan.Replace(Account, values, spending, current: null, deductions: [_food]);
        var plan = BudgetAreaPlan.Load(Account, saved!.Rows);

        Assert.True(result.IsSuccess);
        Assert.Single(plan.Areas);
        Assert.True(plan.IsDeduction(_food));
        Assert.False(plan.IsDeduction(incomeTax));
        Assert.Equal([_inv, incomeTax], plan.SubCategoriesOf(plan.DefaultArea, spending));

        values[0] = values[0] with { Id = plan.DefaultArea.Id };
        var (_, none) = BudgetAreaPlan.Replace(Account, values, spending, plan, deductions: []);
        Assert.False(BudgetAreaPlan.Load(Account, none!.Rows).IsDeduction(incomeTax));
    }

    [Fact]
    public void Replace_WithSubCategoryInAnAreaAndInTheDeductions_FailsWithDuplicate()
    {
        var values = new List<BudgetAreaValues>
        {
            new(null, "Investimentos", "#00796B", 35, IsDefault: false, IsSavings: true, [_inv]),
            new(null, "Dia a dia", "#1E88E5", 65, IsDefault: true, IsSavings: false, []),
        };

        var (result, _) = BudgetAreaPlan.Replace(Account, values, Spending, current: null, deductions: [_inv]);

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.BudgetAreasDuplicateSubCategory);
    }

    [Fact]
    public void Replace_RemovingNonDefaultArea_MovesItsSubCategoriesToDefault()
    {
        var initial = new List<BudgetAreaValues>
        {
            new(null, "Investimentos", "#00796B", 30, IsDefault: false, IsSavings: true, [_inv]),
            new(null, "Educação", "#7E57C2", 10, IsDefault: false, IsSavings: false, [_edu]),
            new(null, "Dia a dia", "#1E88E5", 60, IsDefault: true, IsSavings: false, []),
        };
        var (_, saved) = BudgetAreaPlan.Replace(Account, initial, Spending, current: null);

        var withoutEdu = new List<BudgetAreaValues>
        {
            new(saved!.Areas[0].Id, "Investimentos", "#00796B", 30, IsDefault: false, IsSavings: true, [_inv]),
            new(saved.DefaultArea.Id, "Dia a dia", "#1E88E5", 70, IsDefault: true, IsSavings: false, []),
        };

        var (result, updated) = BudgetAreaPlan.Replace(Account, withoutEdu, Spending, saved);

        Assert.True(result.IsSuccess);
        Assert.NotNull(updated);
        Assert.Equal(updated.DefaultArea.Id, updated.AreaOf(_edu).Id);
        Assert.Equal([_edu, _food], updated.SubCategoriesOf(updated.DefaultArea, Spending));
    }

    [Fact]
    public void Replace_WhenSumIsNot100_FailsWithTotalNot100()
    {
        var values = new List<BudgetAreaValues>
        {
            new(null, "Investimentos", "#00796B", 30, IsDefault: false, IsSavings: true, [_inv]),
            new(null, "Dia a dia", "#1E88E5", 65, IsDefault: true, IsSavings: false, []),
        };

        var (result, plan) = BudgetAreaPlan.Replace(Account, values, Spending, current: null);

        Assert.True(result.IsFailure);
        Assert.Null(plan);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.BudgetAreasTotalNot100));
    }

    [Fact]
    public void Replace_WhenSubCategoryAppearsInTwoAreas_FailsWithDuplicateSubCategory()
    {
        var values = new List<BudgetAreaValues>
        {
            new(null, "Investimentos", "#00796B", 30, IsDefault: false, IsSavings: true, [_inv]),
            new(null, "Educação", "#7E57C2", 10, IsDefault: false, IsSavings: false, [_inv]),
            new(null, "Dia a dia", "#1E88E5", 60, IsDefault: true, IsSavings: false, []),
        };

        var (result, plan) = BudgetAreaPlan.Replace(Account, values, Spending, current: null);

        Assert.True(result.IsFailure);
        Assert.Null(plan);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.BudgetAreasDuplicateSubCategory));
    }

    [Fact]
    public void Replace_WithoutDefaultArea_FailsWithDefaultRequired()
    {
        var values = new List<BudgetAreaValues>
        {
            new(null, "Investimentos", "#00796B", 100, IsDefault: false, IsSavings: true, [_inv]),
        };

        var (result, plan) = BudgetAreaPlan.Replace(Account, values, Spending, current: null);

        Assert.True(result.IsFailure);
        Assert.Null(plan);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.BudgetAreasDefaultRequired));
    }

    [Fact]
    public void Replace_RemovingExistingDefaultArea_FailsWithDefaultRequired()
    {
        var (_, saved) = BudgetAreaPlan.Replace(Account,
        [
            new(null, "Investimentos", "#00796B", 30, IsDefault: false, IsSavings: true, [_inv]),
            new(null, "Dia a dia", "#1E88E5", 70, IsDefault: true, IsSavings: false, []),
        ], Spending, current: null);

        var (result, plan) = BudgetAreaPlan.Replace(Account,
        [
            new(saved!.Areas[0].Id, "Investimentos", "#00796B", 100, IsDefault: true, IsSavings: true, []),
        ], Spending, saved);

        Assert.True(result.IsFailure);
        Assert.Null(plan);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.BudgetAreasDefaultRequired));
    }

    [Fact]
    public void Replace_WithSubCategoryNotInAccountSpending_FailsWithInvalid()
    {
        var foreign = SubCategoryId.New();
        var values = new List<BudgetAreaValues>
        {
            new(null, "Investimentos", "#00796B", 30, IsDefault: false, IsSavings: true, [foreign]),
            new(null, "Dia a dia", "#1E88E5", 70, IsDefault: true, IsSavings: false, []),
        };

        var (result, plan) = BudgetAreaPlan.Replace(Account, values, Spending, current: null);

        Assert.True(result.IsFailure);
        Assert.Null(plan);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.BudgetAreasInvalid));
    }

    [Theory]
    [InlineData("", "#00796B", 100)]
    [InlineData("Dia a dia", "blue", 100)]
    [InlineData("Dia a dia", "#00796B", -1)]
    [InlineData("Dia a dia", "#00796B", 101)]
    [InlineData("Dia a dia", "#00796B", 99.9999999)]
    public void Replace_WithInvalidField_FailsWithInvalid(string name, string color, decimal percent)
    {
        var values = new List<BudgetAreaValues>
        {
            new(null, name, color, percent, IsDefault: true, IsSavings: false, []),
        };

        var (result, plan) = BudgetAreaPlan.Replace(Account, values, Spending, current: null);

        Assert.True(result.IsFailure);
        Assert.Null(plan);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.BudgetAreasInvalid));
    }

    [Fact]
    public void Replace_WithPercentsMadeFromAnAmount_KeepsTheirDecimals()
    {
        var values = new List<BudgetAreaValues>
        {
            new(null, "Gastos pessoais", "#D84315", 5.373113m, IsDefault: false, IsSavings: false, []),
            new(null, "Dia a dia", "#1E88E5", 94.626887m, IsDefault: true, IsSavings: false, []),
        };

        var (result, plan) = BudgetAreaPlan.Replace(Account, values, Spending, current: null);

        Assert.True(result.IsSuccess);
        Assert.Equal([5.373113m, 94.626887m], plan!.Areas.Select(x => x.Percent));
    }

    [Fact]
    public void Replace_WithForeignAreaIdOnCustomizedPlan_FailsWithInvalid()
    {
        var (_, saved) = BudgetAreaPlan.Replace(Account,
            [
                new(null, "Investimentos", "#00796B", 30, IsDefault: false, IsSavings: true, [_inv]),
                new(null, "Dia a dia", "#1E88E5", 70, IsDefault: true, IsSavings: false, []),
            ],
            Spending, current: null);

        var foreignId = Guid.NewGuid();
        var (result, plan) = BudgetAreaPlan.Replace(Account,
            [
                new(foreignId, "Investimentos", "#00796B", 30, IsDefault: false, IsSavings: true, [_inv]),
                new(saved!.DefaultArea.Id, "Dia a dia", "#1E88E5", 70, IsDefault: true, IsSavings: false, []),
            ],
            Spending, current: saved);

        Assert.True(result.IsFailure);
        Assert.Null(plan);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.BudgetAreasInvalid));
    }

    [Fact]
    public void Replace_WhenUncustomized_IgnoresClientSuppliedAreaIds()
    {
        var clientId1 = Guid.NewGuid();
        var clientId2 = Guid.NewGuid();

        var (result, plan) = BudgetAreaPlan.Replace(Account,
            [
                new(clientId1, "Investimentos", "#00796B", 30, IsDefault: false, IsSavings: true, [_inv]),
                new(clientId2, "Dia a dia", "#1E88E5", 70, IsDefault: true, IsSavings: false, []),
            ],
            Spending, current: null);

        Assert.True(result.IsSuccess);
        Assert.NotNull(plan);
        Assert.DoesNotContain(plan!.Areas, a => a.Id == clientId1 || a.Id == clientId2);
    }
}
