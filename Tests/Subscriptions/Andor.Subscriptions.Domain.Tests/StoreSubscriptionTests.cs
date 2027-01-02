using Andor.Subscriptions.Domain.Errors;
using Andor.Subscriptions.Domain.Subscriptions;
using static Andor.Subscriptions.Domain.Tests.PlanCatalogFixture;

namespace Andor.Subscriptions.Domain.Tests;

/// <summary>Plans bought at the App Store or Google Play: store products of a plan and who wins between two providers.</summary>
public class StoreSubscriptionTests
{
    private static readonly Guid Payer = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private static ProviderSubscriptionState State(BillingProvider provider, string id,
        SubscriptionStatus status = SubscriptionStatus.Active)
        => new(id, null, "product", status, Now.AddDays(30), false, null, provider);

    private static Subscription Start(BillingProvider provider, SubscriptionStatus status = SubscriptionStatus.Active)
        => Subscription.StartFromProvider(Payer, State(provider, "first", status), "pro", Now).Item2!;

    [Theory]
    [InlineData(BillingProvider.Stripe, SubscriptionStatus.Active, BillingProvider.Apple, false)]
    [InlineData(BillingProvider.Stripe, SubscriptionStatus.PastDue, BillingProvider.Google, false)]
    [InlineData(BillingProvider.Stripe, SubscriptionStatus.Trialing, BillingProvider.Apple, true)]
    [InlineData(BillingProvider.Apple, SubscriptionStatus.Active, BillingProvider.Stripe, false)]
    [InlineData(BillingProvider.Apple, SubscriptionStatus.Trialing, BillingProvider.Google, false)]
    [InlineData(BillingProvider.Google, SubscriptionStatus.Active, BillingProvider.Google, true)]
    [InlineData(BillingProvider.Stripe, SubscriptionStatus.Canceled, BillingProvider.Apple, true)]
    public void ARunningPaidSubscription_IsNotReplacedByAnotherProvider(
        BillingProvider current, SubscriptionStatus status, BillingProvider incoming, bool replaced)
    {
        var subscription = Start(current, status);

        var changed = subscription.SyncFromProvider(State(incoming, "second"), "plus", Now);

        Assert.Equal(replaced, changed);
        Assert.Equal(replaced ? incoming : current, subscription.Provider);
        Assert.Equal(replaced ? "plus" : "pro", subscription.PlanCode);
    }

    [Fact]
    public void TheStoreId_IsReleasedOnlyAfterTheSubscriptionEnds()
    {
        var subscription = Start(BillingProvider.Apple);

        Assert.True(subscription.ReleaseProviderSubscription(Now).IsFailure);
        _ = subscription.SyncFromProvider(State(BillingProvider.Apple, "first", SubscriptionStatus.Expired), "pro", Now);

        Assert.True(subscription.ReleaseProviderSubscription(Now).IsSuccess);
        Assert.Null(subscription.ProviderSubscriptionId);
    }

    [Fact]
    public void AStoreProduct_IsFoundAlsoAfterThePriceChanged()
    {
        var catalog = Create();
        var linked = catalog.Update(1, [Same(catalog, "pro") with { AppleProductId = "pro_old", GoogleProductId = "lemven_pro" }], Admin, null, Now);
        var changed = catalog.Update(2, [Same(catalog, "pro") with { AppleProductId = "pro_new" }], Admin, null, Now);

        Assert.True(linked.Result.IsSuccess && changed.Result.IsSuccess);
        Assert.Equal("pro", catalog.FindByStoreProduct(BillingProvider.Apple, "pro_old")?.Code);
        Assert.Equal("pro", catalog.FindByStoreProduct(BillingProvider.Apple, "pro_new")?.Code);
        Assert.Equal("pro", catalog.FindByStoreProduct(BillingProvider.Google, "lemven_pro:monthly")?.Code);
        Assert.Null(catalog.FindByStoreProduct(BillingProvider.Google, "pro_new"));
        Assert.Null(catalog.FindByStoreProduct(BillingProvider.Apple, null));
    }

    [Fact]
    public void AStoreProduct_SellsOnePlanAndIntervalOnly()
    {
        var catalog = Create();
        var twice = catalog.Update(1,
            [Same(catalog, "pro") with { AppleProductId = "same", AppleYearlyProductId = "same", YearlyPriceMinor = 1299 }], Admin, null, Now);
        _ = catalog.Update(1, [Same(catalog, "pro") with { AppleProductId = "pro_month" }], Admin, null, Now);
        var otherPlan = catalog.Update(2, [Same(catalog, "plus") with { AppleProductId = "pro_month" }], Admin, null, Now);
        var free = catalog.Update(2, [Same(catalog, "free") with { GoogleProductId = "free" }], Admin, null, Now);
        var tooLong = catalog.Update(2, [Same(catalog, "plus") with { GoogleProductId = new string('x', 129) }], Admin, null, Now);

        Assert.All([twice, otherPlan, free, tooLong], r =>
            Assert.Equal(SubscriptionsErrorCodes.Validation, Assert.Single(r.Result.Errors).Error));
        Assert.Null(catalog.Find("plus")!.CurrentPrice.AppleProductId);
    }
}
