using Andor.Subscriptions.Domain.Errors;
using Andor.Subscriptions.Domain.Subscriptions;
using static Andor.Subscriptions.Domain.Tests.PlanCatalogFixture;

namespace Andor.Subscriptions.Domain.Tests;

/// <summary>Subscription rules around billing owners, restarts after an ended subscription and provider syncs.</summary>
public class SubscriptionProviderLifecycleTests
{
    private static readonly Guid Payer = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private static ProviderSubscriptionState Stripe(string id, SubscriptionStatus status, DateTime? periodEnd)
        => new(id, "cus_1", "price_pro", status, periodEnd, false);

    [Fact]
    public void ManualGrant_NeedsABillingOwner()
    {
        var (result, subscription) = Subscription.GrantManually(Guid.Empty, Create().Find("pro")!, null, Admin, Now);

        Assert.True(result.IsFailure);
        Assert.Equal(SubscriptionsErrorCodes.Validation, Assert.Single(result.Errors).Error);
        Assert.Null(subscription);
    }

    [Fact]
    public void StartFromProvider_NeedsABillingOwner()
    {
        var (result, subscription) = Subscription.StartFromProvider(Guid.Empty,
            Stripe("sub_1", SubscriptionStatus.Active, Now.AddDays(30)), "pro", Now);

        Assert.True(result.IsFailure);
        Assert.Equal(SubscriptionsErrorCodes.Validation, Assert.Single(result.Errors).Error);
        Assert.Null(subscription);
    }

    [Fact]
    public void StartFromProvider_CreatesAPaidSubscriptionOfThePayer()
    {
        var (result, subscription) = Subscription.StartFromProvider(Payer,
            Stripe("sub_1", SubscriptionStatus.Active, Now.AddDays(30)), "pro", Now);

        Assert.True(result.IsSuccess);
        Assert.Equal(BillingProvider.Stripe, subscription!.Provider);
        Assert.Equal("sub_1", subscription.ProviderSubscriptionId);
        Assert.Equal("pro", subscription.PlanCode);
        Assert.Equal(Now, subscription.StartedAt);
    }

    [Fact]
    public void RegrantingAfterTheSubscriptionEnded_StartsItAgain()
    {
        var catalog = Create();
        var (_, subscription) = Subscription.GrantManually(Payer, catalog.Find("pro")!, null, Admin, Now);
        _ = subscription!.Cancel(Admin, Now.AddDays(1));
        var later = Now.AddDays(10);

        var result = subscription.ChangeManually(catalog.Find("plus")!, null, Admin, later);

        Assert.True(result.IsSuccess);
        Assert.Equal(later, subscription.StartedAt);
        Assert.Equal(SubscriptionStatus.Active, subscription.Status);
        Assert.Equal("plus", subscription.PlanCode);
    }

    [Fact]
    public void RegrantingARunningSubscription_KeepsItsStart()
    {
        var catalog = Create();
        var (_, subscription) = Subscription.GrantManually(Payer, catalog.Find("pro")!, null, Admin, Now);

        _ = subscription!.ChangeManually(catalog.Find("plus")!, null, Admin, Now.AddDays(1));

        Assert.Equal(Now, subscription.StartedAt);
    }

    [Fact]
    public void ARunningPaidSubscription_ReplacesAnEndedManualGrant_AndRestartsTheSubscription()
    {
        var catalog = Create();
        var (_, subscription) = Subscription.GrantManually(Payer, catalog.Find("pro")!, null, Admin, Now);
        _ = subscription!.Cancel(Admin, Now.AddDays(1));
        var later = Now.AddDays(10);

        var applied = subscription.SyncFromProvider(Stripe("sub_new", SubscriptionStatus.Active, later.AddDays(30)), "plus", later);

        Assert.True(applied);
        Assert.Equal(BillingProvider.Stripe, subscription.Provider);
        Assert.Equal("plus", subscription.PlanCode);
        Assert.Equal(later, subscription.StartedAt);
    }

    [Fact]
    public void AnEventAboutAnOldEndedSubscription_DoesNotEndTheOneThePayerUsesNow()
    {
        var (_, subscription) = Subscription.StartFromProvider(Payer,
            Stripe("sub_current", SubscriptionStatus.Active, Now.AddDays(30)), "pro", Now);

        var applied = subscription!.SyncFromProvider(Stripe("sub_old", SubscriptionStatus.Canceled, Now.AddDays(-5)), "plus", Now);

        Assert.False(applied);
        Assert.Equal("sub_current", subscription.ProviderSubscriptionId);
        Assert.Equal(SubscriptionStatus.Active, subscription.Status);
    }

    [Fact]
    public void CancelingAnEndedSubscription_ChangesNothing()
    {
        var catalog = Create();
        var (_, subscription) = Subscription.GrantManually(Payer, catalog.Find("pro")!, null, Admin, Now);
        _ = subscription!.Cancel(Admin, Now.AddDays(1));
        subscription.ClearEvents();

        var result = subscription.Cancel(Admin, Now.AddDays(2));

        Assert.True(result.IsSuccess);
        Assert.Empty(subscription.Events);
        Assert.Equal(Now.AddDays(1), subscription.UpdatedAt);
    }

    [Fact]
    public void CancelingAPaidSubscriptionThatRuns_MustHappenAtTheProvider()
    {
        var (_, subscription) = Subscription.StartFromProvider(Payer,
            Stripe("sub_1", SubscriptionStatus.Active, Now.AddDays(30)), "pro", Now);

        var result = subscription!.Cancel(Admin, Now);

        Assert.True(result.IsFailure);
        Assert.Equal(SubscriptionStatus.Active, subscription.Status);
    }
}
