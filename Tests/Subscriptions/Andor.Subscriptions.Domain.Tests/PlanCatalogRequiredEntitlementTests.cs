using Andor.Subscriptions.Domain.Errors;
using Andor.Subscriptions.Domain.Plans;
using static Andor.Subscriptions.Domain.Tests.PlanCatalogFixture;
using Limits = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits;

namespace Andor.Subscriptions.Domain.Tests;

public class PlanCatalogRequiredEntitlementTests
{
    private static PlanCatalog CatalogWhereProLacks(string key)
    {
        var id = PlanCatalog.DefaultId;
        var proSettings = Settings(true, true, 10, 3, 20, 1_000);
        proSettings.Remove(key);
        return PlanCatalog.Create(id,
        [
            Plan.Create(Guid.NewGuid(), id, "free", "Free", 1, true, "EUR", 0, Settings(false, false, 3, 1, 5, 100), Now.AddDays(-1)),
            Plan.Create(Guid.NewGuid(), id, "pro", "Pro", 2, false, "EUR", 499, proSettings, Now.AddDays(-1)),
        ], Now.AddDays(-1));
    }

    private static PlanUpdate UpdateWithout(PlanCatalog catalog, string key)
    {
        var same = Same(catalog, "pro");
        var entitlements = same.Entitlements.Where(e => e.Key != key).ToDictionary(e => e.Key, e => e.Value);
        return same with { Entitlements = entitlements };
    }

    [Fact]
    public void Update_LeavingARequiredKeyUnconfigured_IsRejectedNamingTheKey()
    {
        var catalog = CatalogWhereProLacks(Limits.MembersMax);

        var (result, changes) = catalog.Update(catalog.Version, [UpdateWithout(catalog, Limits.MembersMax)], Admin, "Rita", Now);

        Assert.True(result.IsFailure);
        var error = Assert.Single(result.Errors);
        Assert.Equal(SubscriptionsErrorCodes.InvalidEntitlement, error.Error);
        Assert.Equal(Limits.MembersMax, error.FieldName);
        Assert.Equal($"pro: '{Limits.MembersMax}' must be configured.", error.Message);
        Assert.Empty(changes);
        Assert.Equal(1, catalog.Version);
    }

    [Fact]
    public void Update_ConfiguringTheMissingKey_IsAccepted()
    {
        var catalog = CatalogWhereProLacks(Limits.MembersMax);
        var update = UpdateWithout(catalog, Limits.MembersMax).With(Limits.MembersMax, EntitlementSetting.Limited(3));

        var (result, _) = catalog.Update(catalog.Version, [update], Admin, "Rita", Now);

        Assert.True(result.IsSuccess);
        Assert.Equal(3, catalog.Find("pro")!.Setting(Limits.MembersMax)!.Limit);
    }
}
