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

    [Fact]
    public void YearlyPriceAndStoreProductIds_CanBeLinkedUpdatedAndCleared()
    {
        var catalog = Create();
        var (first, _) = catalog.Update(1, [
            Same(catalog, "pro") with
            {
                ProviderPriceId = "price_pro_m",
                YearlyPriceMinor = 1299,
                YearlyProviderPriceId = "price_pro_y",
                AppleProductId = "lemven_pro_monthly",
                AppleYearlyProductId = "lemven_pro_yearly",
                GoogleProductId = "lemven_pro:monthly",
                GoogleYearlyProductId = "lemven_pro:yearly"
            }
        ], Admin, "admin", Now);

        Assert.True(first.IsSuccess);
        var pro = catalog.Find("pro")!;
        Assert.True(pro.IsPurchasable);
        Assert.True(pro.IsYearlyPurchasable);
        Assert.Equal(1299, pro.CurrentYearlyPrice!.AmountMinor);
        Assert.Equal("price_pro_y", pro.CurrentPriceFor("year")!.ProviderPriceId);
        Assert.Equal("price_pro_m", pro.CurrentPriceFor("month")!.ProviderPriceId);
        Assert.Equal("lemven_pro_monthly", pro.CurrentPrice.AppleProductId);
        Assert.Equal("lemven_pro_yearly", pro.CurrentYearlyPrice.AppleProductId);
        Assert.Equal("lemven_pro:monthly", pro.CurrentPrice.GoogleProductId);
        Assert.Equal("lemven_pro:yearly", pro.CurrentYearlyPrice.GoogleProductId);

        // Updating yearly price & store ids closes the previous yearly price and logs changes.
        var (second, changes) = catalog.Update(2, [
            Same(catalog, "pro") with
            {
                ProviderPriceId = "price_pro_m",
                YearlyPriceMinor = 1499,
                YearlyProviderPriceId = "price_pro_y2",
                AppleProductId = "",
                AppleYearlyProductId = "lemven_pro_yearly_v2",
                GoogleProductId = "",
                GoogleYearlyProductId = "lemven_pro:yearly_v2"
            }
        ], Admin, "admin", Now.AddMinutes(5));

        Assert.True(second.IsSuccess);
        Assert.Equal(1499, pro.CurrentYearlyPrice!.AmountMinor);
        Assert.Equal("price_pro_y2", pro.CurrentYearlyPrice.ProviderPriceId);
        Assert.Null(pro.CurrentPrice.AppleProductId);
        Assert.Null(pro.CurrentPrice.GoogleProductId);
        Assert.Equal("lemven_pro_yearly_v2", pro.CurrentYearlyPrice.AppleProductId);
        Assert.Equal("lemven_pro:yearly_v2", pro.CurrentYearlyPrice.GoogleProductId);
        Assert.Contains(changes, c => c.Contains("yearly price"));
        Assert.Contains(changes, c => c.Contains("Apple yearly product"));
        Assert.Contains(changes, c => c.Contains("Google yearly product"));
    }

    [Fact]
    public void YearlyPriceValidation_RejectsOutOfRangeDefaultAndDuplicateStripePrice()
    {
        var catalog = Create();
        var (linked, _) = catalog.Update(1, [
            Same(catalog, "pro") with { YearlyPriceMinor = 1299, YearlyProviderPriceId = "price_pro_y" }
        ], Admin, "admin", Now);
        Assert.True(linked.IsSuccess);

        var (negative, _) = catalog.Update(2, [Same(catalog, "pro") with { YearlyPriceMinor = -1 }], Admin, "admin", Now);
        var (freeYearly, _) = catalog.Update(2, [Same(catalog, "free") with { YearlyPriceMinor = 999, YearlyProviderPriceId = "price_free_y" }], Admin, "admin", Now);
        var (dup, _) = catalog.Update(2, [Same(catalog, "plus") with { YearlyPriceMinor = 1999, YearlyProviderPriceId = "price_pro_y" }], Admin, "admin", Now);

        Assert.True(negative.IsFailure);
        Assert.Contains(freeYearly.Errors, e => e.Error == SubscriptionsErrorCodes.DefaultPlanRule);
        Assert.Contains(dup.Errors, e => e.Message.Contains("already linked"));
    }
}
