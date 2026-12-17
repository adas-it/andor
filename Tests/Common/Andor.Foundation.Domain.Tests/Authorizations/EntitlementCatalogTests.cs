using Andor.Authorizations.Domain.Entitlements;

namespace Andor.Foundation.Domain.Tests.Authorizations;

public class EntitlementCatalogTests
{
    [Fact]
    public void Keys_AreUnique()
    {
        var keys = EntitlementCatalog.All.Select(d => d.Key).ToList();

        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Features_HaveNoUnit_AndLimits_HaveOne()
    {
        Assert.All(EntitlementCatalog.All.Where(d => d.Kind == EntitlementKind.Feature), d => Assert.Equal("", d.Unit));
        Assert.All(EntitlementCatalog.All.Where(d => d.Kind == EntitlementKind.Limit), d => Assert.NotEqual("", d.Unit));
    }

    [Fact]
    public void BudgetsMax_IsCountedPerBillingOwner()
    {
        var definition = EntitlementCatalog.Find(EntitlementCatalog.Limits.BudgetsMax);

        Assert.NotNull(definition);
        Assert.Equal(EntitlementScope.BillingOwner, definition.Scope);
    }

    [Fact]
    public void MonthlyTransactions_UseMonthlyWindow()
    {
        Assert.Equal(LimitWindow.Monthly, EntitlementCatalog.Find(EntitlementCatalog.Limits.MonthlyTransactionsMax)!.Window);
    }

    [Theory]
    [InlineData(EntitlementCatalog.Limits.AssetsMax)]
    [InlineData(EntitlementCatalog.Limits.GoalsMax)]
    [InlineData(EntitlementCatalog.Limits.TasksMax)]
    public void PlanningLimits_ArePerBudgetLifetimeCounts(string key)
    {
        var definition = EntitlementCatalog.Find(key);

        Assert.NotNull(definition);
        Assert.Equal(EntitlementKind.Limit, definition.Kind);
        Assert.Equal(EntitlementScope.Budget, definition.Scope);
        Assert.Equal(LimitWindow.Lifetime, definition.Window);
        Assert.Equal("count", definition.Unit);
    }

    [Theory]
    [InlineData(EntitlementCatalog.Features.ReportsExport)]
    [InlineData(EntitlementCatalog.Features.SupportPriority)]
    public void IsValid_FeatureKeyWithFeatureValue_ReturnsTrue(string key)
        => Assert.True(EntitlementCatalog.IsValid(key, new FeatureValue(true)));

    [Fact]
    public void IsValid_FeatureKeyWithLimitValue_ReturnsFalse()
        => Assert.False(EntitlementCatalog.IsValid(EntitlementCatalog.Features.ReportsExport, new LimitValue(5)));

    [Fact]
    public void IsValid_LimitKeyWithFeatureValue_ReturnsFalse()
        => Assert.False(EntitlementCatalog.IsValid(EntitlementCatalog.Limits.MembersMax, new FeatureValue(true)));

    [Fact]
    public void IsValid_UnknownKey_ReturnsFalse()
        => Assert.False(EntitlementCatalog.IsValid("accounts.max", new LimitValue(5)));

    [Fact]
    public void IsValid_NegativeLimit_ReturnsFalse()
        => Assert.False(EntitlementCatalog.IsValid(EntitlementCatalog.Limits.MembersMax, new LimitValue(-1)));

    [Fact]
    public void IsValid_UnlimitedLimit_ReturnsTrue()
        => Assert.True(EntitlementCatalog.IsValid(EntitlementCatalog.Limits.MonthlyTransactionsMax, LimitValue.Unlimited));
}

public class LimitValueTests
{
    [Theory]
    [InlineData(5, 4, true)]
    [InlineData(5, 5, false)]
    [InlineData(0, 0, false)]
    public void AllowsOneMore_ComparesCurrentWithMax(long max, long current, bool expected)
        => Assert.Equal(expected, new LimitValue(max).AllowsOneMore(current));

    [Fact]
    public void AllowsOneMore_Unlimited_IsAlwaysTrue()
    {
        Assert.True(LimitValue.Unlimited.IsUnlimited);
        Assert.True(LimitValue.Unlimited.AllowsOneMore(long.MaxValue - 1));
    }

    [Fact]
    public void AllowsOneMore_LimitLoweredBelowUsage_BlocksNewButIsNotAnError()
    {
        // Plan went from 10 to 3 while the budget already has 7: existing data stays, nothing new is allowed.
        var lowered = new LimitValue(3);

        Assert.False(lowered.AllowsOneMore(7));
    }
}
