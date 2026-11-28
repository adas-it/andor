using Andor.Authorizations.Domain.Entitlements;
using Andor.Subscriptions.Domain.Errors;
using Andor.Subscriptions.Domain.Events;
using Andor.Subscriptions.Domain.Subscriptions;
using static Andor.Subscriptions.Domain.Tests.PlanCatalogFixture;
using Limits = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits;
using Features = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Features;

namespace Andor.Subscriptions.Domain.Tests;

public class SubscriptionTests
{
    private static readonly Guid Payer = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    [Fact]
    public void WithoutSubscription_TheDefaultPlanApplies()
    {
        var effective = EffectivePlan.Resolve(Payer, null, Create(), Now);

        Assert.Equal("free", effective.Plan.Code);
        Assert.Equal(new FeatureValue(false), effective.Entitlements[Features.ReportsExport]);
        Assert.Equal(new LimitValue(3), effective.Entitlements[Limits.BudgetsMax]);
    }

    [Fact]
    public void ManualGrant_AppliesThePlanAndRaisesSubscriptionChanged()
    {
        var catalog = Create();

        var (result, subscription) = Subscription.GrantManually(Payer, catalog.Find("pro")!, null, Admin, Now);

        Assert.True(result.IsSuccess);
        Assert.Equal("pro", EffectivePlan.Resolve(Payer, subscription, catalog, Now).Plan.Code);
        var changed = Assert.IsType<SubscriptionChanged>(Assert.Single(subscription!.Events));
        Assert.Equal(Payer, changed.BillingOwnerId);
        Assert.Equal("pro", changed.PlanCode);
    }

    [Fact]
    public void PlanChange_AppliesAtOnce()
    {
        var catalog = Create();
        var (_, subscription) = Subscription.GrantManually(Payer, catalog.Find("pro")!, null, Admin, Now);

        _ = subscription!.ChangeManually(catalog.Find("plus")!, null, Admin, Now.AddMinutes(1));

        var effective = EffectivePlan.Resolve(Payer, subscription, catalog, Now.AddMinutes(1));
        Assert.Equal("plus", effective.Plan.Code);
        Assert.Equal(LimitValue.Unlimited, effective.Entitlements[Limits.MonthlyTransactionsMax]);
    }

    [Fact]
    public void Cancel_FallsBackToTheDefaultPlan()
    {
        var catalog = Create();
        var (_, subscription) = Subscription.GrantManually(Payer, catalog.Find("pro")!, null, Admin, Now);

        _ = subscription!.Cancel(Admin, Now.AddDays(1));

        Assert.Equal(SubscriptionStatus.Canceled, subscription.Status);
        Assert.Equal("free", EffectivePlan.Resolve(Payer, subscription, catalog, Now.AddDays(1)).Plan.Code);
    }

    [Fact]
    public void DefaultPlan_CannotBeGranted()
    {
        var (result, subscription) = Subscription.GrantManually(Payer, Create().Find("free")!, null, Admin, Now);

        Assert.Null(subscription);
        Assert.Equal(SubscriptionsErrorCodes.DefaultPlanRule, Assert.Single(result.Errors).Error);
    }

    [Fact]
    public void InactivePlan_CannotBeGrantedToNewSubscribers()
    {
        var catalog = Create();
        _ = catalog.Update(1, [Same(catalog, "plus") with { IsActive = false }], Admin, null, Now);

        var (result, _) = Subscription.GrantManually(Payer, catalog.Find("plus")!, null, Admin, Now);

        Assert.Equal(SubscriptionsErrorCodes.PlanInactive, Assert.Single(result.Errors).Error);
    }

    [Fact]
    public void DeactivatingAPlan_DoesNotEndRunningSubscriptions()
    {
        var catalog = Create();
        var (_, subscription) = Subscription.GrantManually(Payer, catalog.Find("plus")!, null, Admin, Now);

        _ = catalog.Update(1, [Same(catalog, "plus") with { IsActive = false }], Admin, null, Now);

        Assert.Equal("plus", EffectivePlan.Resolve(Payer, subscription, catalog, Now.AddDays(1)).Plan.Code);
    }

    [Fact]
    public void ChangingPlanLimits_AppliesToRunningSubscriptions()
    {
        var catalog = Create();
        var (_, subscription) = Subscription.GrantManually(Payer, catalog.Find("pro")!, null, Admin, Now);

        _ = catalog.Update(1, [Same(catalog, "pro").With(Limits.MembersMax, Plans.EntitlementSetting.Limited(2))], Admin, null, Now);

        Assert.Equal(new LimitValue(2), EffectivePlan.Resolve(Payer, subscription, catalog, Now).Entitlements[Limits.MembersMax]);
    }

    [Fact]
    public void PeriodEnd_KeepsThePlanDuringTheRenewalGrace_ThenFallsBack()
    {
        var catalog = Create();
        var end = Now.AddDays(30);
        var (_, subscription) = Subscription.GrantManually(Payer, catalog.Find("pro")!, end, Admin, Now);

        Assert.Equal("pro", EffectivePlan.Resolve(Payer, subscription, catalog, end.AddDays(1)).Plan.Code);
        Assert.Equal("free", EffectivePlan.Resolve(Payer, subscription, catalog, end + Subscription.RenewalGrace).Plan.Code);
    }

    [Fact]
    public void PeriodEndInThePast_IsRejected()
    {
        var (result, _) = Subscription.GrantManually(Payer, Create().Find("pro")!, Now.AddDays(-1), Admin, Now);

        Assert.Equal(SubscriptionsErrorCodes.Validation, Assert.Single(result.Errors).Error);
    }
}
