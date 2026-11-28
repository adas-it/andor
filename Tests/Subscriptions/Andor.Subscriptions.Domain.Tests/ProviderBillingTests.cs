using Andor.Subscriptions.Domain.Errors;
using Andor.Subscriptions.Domain.Events;
using Andor.Subscriptions.Domain.Subscriptions;
using static Andor.Subscriptions.Domain.Tests.PlanCatalogFixture;

namespace Andor.Subscriptions.Domain.Tests;

/// <summary>Stripe prices linked to plans and subscriptions synchronized from the billing provider (ADR-0010, phase 5).</summary>
public class ProviderBillingTests
{
    private static readonly Guid Payer = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private static ProviderSubscriptionState State(string id = "sub_1", string price = "price_pro",
        SubscriptionStatus status = SubscriptionStatus.Active, bool cancelAtPeriodEnd = false)
        => new(id, "cus_1", price, status, Now.AddDays(30), cancelAtPeriodEnd);

    private static Plans.PlanCatalog LinkedCatalog()
    {
        var catalog = Create();
        var (result, _) = catalog.Update(1, [Same(catalog, "pro") with { ProviderPriceId = "price_pro" }], Admin, "admin", Now);
        Assert.True(result.IsSuccess);
        return catalog;
    }

    [Fact]
    public void LinkingAStripePrice_OpensANewPriceAndMakesThePlanPurchasable()
    {
        var catalog = LinkedCatalog();
        var pro = catalog.Find("pro")!;

        Assert.Equal("price_pro", pro.CurrentPrice.ProviderPriceId);
        Assert.Equal(499, pro.CurrentPrice.AmountMinor);
        Assert.Equal(2, pro.Prices.Count);
        Assert.True(pro.IsPurchasable);
        Assert.False(catalog.Find("plus")!.IsPurchasable, "no Stripe price yet");
        Assert.Contains("pro: Stripe price none → price_pro", Assert.Single(catalog.ChangeLog).Summary);
    }

    [Fact]
    public void ChangingTheAmount_WithTheOldStripePrice_IsRejected()
    {
        var catalog = LinkedCatalog();

        var (result, _) = catalog.Update(2, [Same(catalog, "pro") with { MonthlyPriceMinor = 599, ProviderPriceId = "price_pro" }],
            Admin, "admin", Now);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Message.Contains("create a new price in Stripe"));
    }

    [Fact]
    public void ChangingTheAmount_WithoutAStripePrice_UnlinksThePlanUntilANewOneIsLinked()
    {
        var catalog = LinkedCatalog();

        var (result, _) = catalog.Update(2, [Same(catalog, "pro") with { MonthlyPriceMinor = 599 }], Admin, "admin", Now);

        Assert.True(result.IsSuccess);
        Assert.Null(catalog.Find("pro")!.CurrentPrice.ProviderPriceId);
        Assert.False(catalog.Find("pro")!.IsPurchasable);
        Assert.Same(catalog.Find("pro"), catalog.FindByProviderPrice("price_pro"));
    }

    [Fact]
    public void AStripePrice_SellsOnePriceOnly()
    {
        var catalog = LinkedCatalog();

        var (result, _) = catalog.Update(2, [Same(catalog, "plus") with { ProviderPriceId = "price_pro" }], Admin, "admin", Now);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Message.Contains("already linked"));
    }

    [Fact]
    public void TheDefaultPlan_HasNoStripePrice()
    {
        var catalog = Create();

        var (result, _) = catalog.Update(1, [Same(catalog, "free") with { ProviderPriceId = "price_free" }], Admin, "admin", Now);

        Assert.Contains(result.Errors, e => e.Error == SubscriptionsErrorCodes.DefaultPlanRule);
    }

    [Fact]
    public void ProviderSubscription_AppliesThePlan()
    {
        var (result, subscription) = Subscription.StartFromProvider(Payer, State(), "pro", Now);

        Assert.True(result.IsSuccess);
        Assert.Equal(BillingProvider.Stripe, subscription!.Provider);
        Assert.Equal("pro", EffectivePlan.Resolve(Payer, subscription, LinkedCatalog(), Now).Plan.Code);
        Assert.IsType<SubscriptionChanged>(Assert.Single(subscription.Events));
    }

    [Fact]
    public void TheSameState_TwiceIsANoOp()
    {
        var (_, subscription) = Subscription.StartFromProvider(Payer, State(), "pro", Now);

        Assert.False(subscription!.SyncFromProvider(State(), "pro", Now.AddMinutes(1)));
        Assert.Single(subscription.Events);
    }

    [Fact]
    public void PastDue_KeepsThePlan_CanceledFallsBackToTheDefault()
    {
        var catalog = LinkedCatalog();
        var (_, subscription) = Subscription.StartFromProvider(Payer, State(), "pro", Now);

        Assert.True(subscription!.SyncFromProvider(State(status: SubscriptionStatus.PastDue), "pro", Now));
        Assert.Equal("pro", EffectivePlan.Resolve(Payer, subscription, catalog, Now).Plan.Code);

        Assert.True(subscription.SyncFromProvider(State(status: SubscriptionStatus.Canceled), "pro", Now));
        Assert.Equal("free", EffectivePlan.Resolve(Payer, subscription, catalog, Now).Plan.Code);
    }

    [Fact]
    public void AnOldCanceledSubscription_DoesNotEndTheRunningOne()
    {
        var (_, subscription) = Subscription.StartFromProvider(Payer, State(id: "sub_new"), "pro", Now);

        var changed = subscription!.SyncFromProvider(State(id: "sub_old", status: SubscriptionStatus.Canceled), "pro", Now);

        Assert.False(changed);
        Assert.Equal("sub_new", subscription.ProviderSubscriptionId);
        Assert.True(subscription.IsRunning(Now));
    }

    [Fact]
    public void APaidSubscription_ReplacesAManualGrant()
    {
        var catalog = LinkedCatalog();
        var (_, subscription) = Subscription.GrantManually(Payer, catalog.Find("plus")!, null, Admin, Now);

        Assert.True(subscription!.SyncFromProvider(State(), "pro", Now));

        Assert.Equal(BillingProvider.Stripe, subscription.Provider);
        Assert.Equal("pro", subscription.PlanCode);
    }

    [Fact]
    public void ARunningPaidSubscription_CannotBeCanceledOrChangedByAnAdministrator()
    {
        var catalog = LinkedCatalog();
        var (_, subscription) = Subscription.StartFromProvider(Payer, State(), "pro", Now);

        Assert.True(subscription!.Cancel(Admin, Now).IsFailure);
        Assert.True(subscription.ChangeManually(catalog.Find("plus")!, null, Admin, Now).IsFailure);
        Assert.Equal(SubscriptionStatus.Active, subscription.Status);
    }
}
