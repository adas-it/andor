using Andor.Authorizations.Domain.Entitlements;
using Andor.Subscriptions.Domain.Errors;
using Andor.Subscriptions.Domain.Plans;
using static Andor.Subscriptions.Domain.Tests.PlanCatalogFixture;
using Features = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Features;

namespace Andor.Subscriptions.Domain.Tests;

/// <summary>Plan catalog saves that must be refused as a whole, and entitlements a plan did not have yet.</summary>
public class PlanCatalogValidationTests
{
    [Fact]
    public void Update_WithNoPlans_HasNothingToSave()
    {
        var catalog = Create();

        var (result, _) = catalog.Update(catalog.Version, [], Admin, "Rita", Now);

        Assert.True(result.IsFailure);
        Assert.Equal(SubscriptionsErrorCodes.Validation, Assert.Single(result.Errors).Error);
        Assert.Equal(1, catalog.Version);
    }

    [Fact]
    public void Update_WithAPlanTwice_IsRejectedAndAppliesNothing()
    {
        var catalog = Create();
        var renamed = Same(catalog, "pro") with { Name = "Pro 2" };

        var (result, _) = catalog.Update(catalog.Version, [renamed, renamed], Admin, "Rita", Now);

        Assert.True(result.IsFailure);
        Assert.Equal(SubscriptionsErrorCodes.Validation, Assert.Single(result.Errors).Error);
        Assert.Equal("Pro", catalog.Find("pro")!.Name);
        Assert.Equal(1, catalog.Version);
    }

    [Fact]
    public void Update_WithATooLongStripePriceId_IsRejected()
    {
        var catalog = Create();
        var update = Same(catalog, "pro") with { ProviderPriceId = new string('p', PlanPrice.ProviderPriceIdMaxLength + 1) };

        var (result, _) = catalog.Update(catalog.Version, [update], Admin, "Rita", Now);

        Assert.True(result.IsFailure);
        Assert.Equal(SubscriptionsErrorCodes.Validation, Assert.Single(result.Errors).Error);
        Assert.Null(catalog.Find("pro")!.CurrentPrice.ProviderPriceId);
    }

    private static PlanCatalog CatalogWhereProLacksAnEntitlement()
    {
        var id = PlanCatalog.DefaultId;
        var proSettings = Settings(true, true, 10, 3, 20, 1_000);
        _ = proSettings.Remove(Features.SupportPriority);
        return PlanCatalog.Create(id,
        [
            Plan.Create(Guid.NewGuid(), id, "free", "Free", 1, true, "EUR", 0, Settings(false, false, 3, 1, 5, 100), Now.AddDays(-1)),
            Plan.Create(Guid.NewGuid(), id, "pro", "Pro", 2, false, "EUR", 499, proSettings, Now.AddDays(-1)),
        ], Now.AddDays(-1));
    }

    [Fact]
    public void Update_LeavingOutAnEntitlementThePlanDoesNotHave_IsRejected()
    {
        var catalog = CatalogWhereProLacksAnEntitlement();
        var pro = catalog.Find("pro")!;
        var update = new PlanUpdate("pro", pro.Name, pro.IsActive, pro.CurrentPrice.AmountMinor,
            pro.Entitlements.ToDictionary(e => e.Key, e => e.Setting));

        var (result, _) = catalog.Update(catalog.Version, [update], Admin, "Rita", Now);

        Assert.True(result.IsFailure);
        Assert.Equal(SubscriptionsErrorCodes.InvalidEntitlement, Assert.Single(result.Errors).Error);
        Assert.Contains(Features.SupportPriority, Assert.Single(result.Errors).Message);
    }

    [Fact]
    public void Update_ProvidingAnEntitlementThePlanDidNotHave_AddsItAndLogsIt()
    {
        var catalog = CatalogWhereProLacksAnEntitlement();
        var pro = catalog.Find("pro")!;
        var update = new PlanUpdate("pro", pro.Name, pro.IsActive, pro.CurrentPrice.AmountMinor,
            pro.Entitlements.ToDictionary(e => e.Key, e => e.Setting))
            .With(Features.SupportPriority, EntitlementSetting.Feature(true));

        var (result, changes) = catalog.Update(catalog.Version, [update], Admin, "Rita", Now);

        Assert.True(result.IsSuccess);
        Assert.Contains(changes, c => c.StartsWith($"pro: {Features.SupportPriority} = ", StringComparison.Ordinal));
        Assert.Equal(EntitlementSetting.Feature(true), pro.Setting(Features.SupportPriority));
        Assert.Equal(2, catalog.Version);
    }
}
