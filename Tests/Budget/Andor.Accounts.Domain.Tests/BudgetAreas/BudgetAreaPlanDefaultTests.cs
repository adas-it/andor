using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.BudgetAreas;
using Andor.Accounts.Domain.SubCategories.ValueObjects;

namespace Andor.Accounts.Domain.Tests.BudgetAreas;

public class BudgetAreaPlanDefaultTests
{
    private static readonly AccountId Account = AccountId.New();

    [Fact]
    public void Default_ReturnsFourAreasWithExpectedPercentsFlagsAndLinks()
    {
        var inv1 = SubCategoryId.Load(DefaultBudgetAreas.Investments[0]);
        var inv2 = SubCategoryId.Load(DefaultBudgetAreas.Investments[1]);
        var eduMonthly = SubCategoryId.Load(new Guid("934831fc-3a1a-4e76-b83f-3eab2a8442b4"));
        var eduCustom = SubCategoryId.New();
        var personalAllowance = SubCategoryId.Load(DefaultBudgetAreas.PersonalAllowance);
        var groceries = SubCategoryId.New();

        var spending = new List<(SubCategoryId Id, Guid CategoryId)>
        {
            (inv1, Guid.NewGuid()),
            (inv2, Guid.NewGuid()),
            (eduMonthly, DefaultBudgetAreas.EducationCategory),
            (eduCustom, DefaultBudgetAreas.EducationCategory),
            (personalAllowance, Guid.NewGuid()),
            (groceries, Guid.NewGuid()),
        };

        var plan = BudgetAreaPlan.Default(Account, spending);

        Assert.False(plan.IsCustomized);
        Assert.Equal(4, plan.Areas.Count);
        Assert.Equal(100m, plan.Areas.Sum(a => a.Percent));

        var investments = plan.Areas[0];
        var education = plan.Areas[1];
        var personal = plan.Areas[2];
        var dayToDay = plan.Areas[3];

        Assert.Equal(DefaultBudgetAreas.InvestmentsName, investments.Name);
        Assert.Equal(30m, investments.Percent);
        Assert.True(investments.IsSavings);
        Assert.False(investments.IsDefault);

        Assert.Equal(DefaultBudgetAreas.EducationName, education.Name);
        Assert.Equal(5m, education.Percent);
        Assert.False(education.IsSavings);
        Assert.False(education.IsDefault);

        Assert.Equal(DefaultBudgetAreas.PersonalName, personal.Name);
        Assert.Equal(10m, personal.Percent);
        Assert.False(personal.IsSavings);
        Assert.False(personal.IsDefault);

        Assert.Equal(DefaultBudgetAreas.DayToDayName, dayToDay.Name);
        Assert.Equal(55m, dayToDay.Percent);
        Assert.False(dayToDay.IsSavings);
        Assert.True(dayToDay.IsDefault);

        var spendingIds = spending.Select(x => x.Id).ToList();
        Assert.Equal([inv1, inv2], plan.SubCategoriesOf(investments, spendingIds));
        Assert.Equal([eduMonthly], plan.SubCategoriesOf(education, spendingIds));
        Assert.Equal([personalAllowance], plan.SubCategoriesOf(personal, spendingIds));
        Assert.Equal([eduCustom, groceries], plan.SubCategoriesOf(dayToDay, spendingIds));
    }

    [Fact]
    public void AreaOf_UnlinkedSubCategory_ReturnsDefaultArea()
    {
        var plan = BudgetAreaPlan.Default(Account, []);
        var newlyCreated = SubCategoryId.New();

        var area = plan.AreaOf(newlyCreated);

        Assert.True(area.IsDefault);
        Assert.Equal(DefaultBudgetAreas.DayToDayName, area.Name);
    }
}
