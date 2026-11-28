using Andor.Authorizations.Domain.Entitlements;
using Andor.Subscriptions.Domain.Errors;
using Andor.Subscriptions.Domain.Events;
using Andor.Subscriptions.Domain.Plans;
using static Andor.Subscriptions.Domain.Tests.PlanCatalogFixture;
using Limits = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits;
using Features = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Features;

namespace Andor.Subscriptions.Domain.Tests;

public class PlanCatalogUpdateTests
{
    private static (Foundation.Domain.ValuesObjects.DomainResult Result, IReadOnlyList<string> Changes) Save(
        PlanCatalog catalog, params PlanUpdate[] updates)
        => catalog.Update(catalog.Version, updates, Admin, "Rita", Now);

    [Fact]
    public void Update_WithChanges_BumpsVersion_LogsAndRaisesEvent()
    {
        var catalog = Create();

        var (result, changes) = Save(catalog, Same(catalog, "pro").With(Limits.MembersMax, EntitlementSetting.Limited(4)));

        Assert.True(result.IsSuccess);
        Assert.Equal(2, catalog.Version);
        Assert.Equal("pro: members.max 3 → 4", Assert.Single(changes));
        Assert.Equal(2, Assert.Single(catalog.ChangeLog).Version);
        var changed = Assert.IsType<PlanCatalogChanged>(Assert.Single(catalog.Events));
        Assert.Equal(["pro"], changed.ChangedPlans);
        Assert.Equal(Admin, changed.UserId);
    }

    [Fact]
    public void Update_WithoutRealChanges_KeepsVersionAndRaisesNothing()
    {
        var catalog = Create();

        var (result, changes) = Save(catalog, Same(catalog, "free"), Same(catalog, "pro"));

        Assert.True(result.IsSuccess);
        Assert.Empty(changes);
        Assert.Equal(1, catalog.Version);
        Assert.Empty(catalog.Events);
    }

    [Fact]
    public void Update_WithStaleVersion_IsRejected()
    {
        var catalog = Create();
        _ = Save(catalog, Same(catalog, "pro") with { Name = "Pro 2" });

        var (result, _) = catalog.Update(1, [Same(catalog, "plus") with { Name = "Plus 2" }], Admin, "Mei", Now);

        Assert.True(result.IsFailure);
        Assert.Equal(SubscriptionsErrorCodes.CatalogVersionConflict, Assert.Single(result.Errors).Error);
        Assert.Equal("Plus", catalog.Find("plus")!.Name);
    }

    [Fact]
    public void PriceChange_ClosesTheCurrentPriceAndOpensANewOne()
    {
        var catalog = Create();
        var oldPrice = catalog.Find("pro")!.CurrentPrice;

        var (result, _) = Save(catalog, Same(catalog, "pro") with { MonthlyPriceMinor = 599 });

        Assert.True(result.IsSuccess);
        var pro = catalog.Find("pro")!;
        Assert.Equal(599, pro.CurrentPrice.AmountMinor);
        Assert.Equal(Now, oldPrice.ValidTo);
        Assert.Equal(499, oldPrice.AmountMinor);
        Assert.Equal(2, pro.Prices.Count);
    }

    [Fact]
    public void Unlimited_KeepsTheStoredValue_SoTurningItOffRestoresIt()
    {
        var catalog = Create();

        _ = Save(catalog, Same(catalog, "pro").With(Limits.MonthlyTransactionsMax, EntitlementSetting.NoLimit(1_000)));
        var unlimited = catalog.Find("pro")!.EffectiveEntitlements()[Limits.MonthlyTransactionsMax];
        _ = Save(catalog, Same(catalog, "pro").With(Limits.MonthlyTransactionsMax, EntitlementSetting.Limited(1_000)));

        Assert.Equal(LimitValue.Unlimited, unlimited);
        Assert.Equal(new LimitValue(1_000), catalog.Find("pro")!.EffectiveEntitlements()[Limits.MonthlyTransactionsMax]);
    }

    [Fact]
    public void LoweringALimit_IsAllowed()
    {
        // Existing data is never deleted; accounts above the new limit simply cannot add more (checked where data is created).
        var catalog = Create();

        var (result, _) = Save(catalog, Same(catalog, "pro").With(Limits.BudgetsMax, EntitlementSetting.Limited(1)));

        Assert.True(result.IsSuccess);
        Assert.False(((LimitValue)catalog.Find("pro")!.EffectiveEntitlements()[Limits.BudgetsMax]).AllowsOneMore(5));
    }

    [Fact]
    public void DefaultPlan_MustStayFreeAndActive()
    {
        var catalog = Create();

        var (priced, _) = Save(catalog, Same(catalog, "free") with { MonthlyPriceMinor = 100 });
        var (inactive, _) = Save(catalog, Same(catalog, "free") with { IsActive = false });

        Assert.Equal(SubscriptionsErrorCodes.DefaultPlanRule, Assert.Single(priced.Errors).Error);
        Assert.Equal(SubscriptionsErrorCodes.DefaultPlanRule, Assert.Single(inactive.Errors).Error);
        Assert.Equal(1, catalog.Version);
    }

    [Fact]
    public void DeactivatingAPaidPlan_IsAllowed()
    {
        var catalog = Create();

        var (result, changes) = Save(catalog, Same(catalog, "plus") with { IsActive = false });

        Assert.True(result.IsSuccess);
        Assert.False(catalog.Find("plus")!.IsActive);
        Assert.Equal("plus: deactivated", Assert.Single(changes));
    }

    public static TheoryData<string, EntitlementSetting> InvalidEntitlements => new()
    {
        { "accounts.max", EntitlementSetting.Limited(5) },
        { Features.ReportsExport, EntitlementSetting.Limited(5) },
        { Limits.MembersMax, EntitlementSetting.Feature(true) },
        { Limits.MembersMax, EntitlementSetting.Limited(-1) },
        { Limits.MembersMax, new EntitlementSetting(EntitlementKind.Limit) },
    };

    [Theory]
    [MemberData(nameof(InvalidEntitlements))]
    public void InvalidEntitlement_IsRejected(string key, EntitlementSetting setting)
    {
        var catalog = Create();

        var (result, _) = Save(catalog, Same(catalog, "pro").With(key, setting));

        Assert.Equal(SubscriptionsErrorCodes.InvalidEntitlement, Assert.Single(result.Errors).Error);
        Assert.Equal(1, catalog.Version);
    }

    [Fact]
    public void OneInvalidPlan_AppliesNothing()
    {
        var catalog = Create();

        var (result, _) = Save(catalog,
            Same(catalog, "pro") with { Name = "Professional" },
            Same(catalog, "plus") with { MonthlyPriceMinor = -1 });

        Assert.True(result.IsFailure);
        Assert.Equal("Pro", catalog.Find("pro")!.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("X")]
    public void InvalidName_IsRejected(string name)
    {
        var catalog = Create();

        var (result, _) = Save(catalog, Same(catalog, "pro") with { Name = name });

        Assert.Equal(SubscriptionsErrorCodes.Validation, Assert.Single(result.Errors).Error);
    }

    [Fact]
    public void UnknownPlan_IsRejected()
    {
        var catalog = Create();

        var (result, _) = Save(catalog, Same(catalog, "pro") with { Code = "premium" });

        Assert.Equal(SubscriptionsErrorCodes.PlanNotFound, Assert.Single(result.Errors).Error);
    }
}
