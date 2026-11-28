using Andor.Subscriptions.Domain.Events;
using Andor.Subscriptions.Domain.Subscriptions;
using static Andor.Subscriptions.Domain.Tests.PlanCatalogFixture;

namespace Andor.Subscriptions.Domain.Tests;

/// <summary>The 14-day free trial started at the billing provider without a card.</summary>
public class SubscriptionTrialTests
{
    private static readonly Guid Payer = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private static ProviderSubscriptionState Trialing(DateTime trialEnd)
        => new("sub_trial", "cus_1", "price_pro", SubscriptionStatus.Trialing, trialEnd, false, trialEnd);

    [Fact]
    public void ATrialingSubscription_RunsAndKeepsItsTrialEnd()
    {
        var trialEnd = Now.AddDays(14);

        var (result, subscription) = Subscription.StartFromProvider(Payer, Trialing(trialEnd), "pro", Now);

        Assert.True(result.IsSuccess);
        Assert.True(subscription!.IsRunning(Now));
        Assert.Equal(trialEnd, subscription.TrialEndsAt);
    }

    [Fact]
    public void TheTrialEnd_IsKeptAfterConversion_SoASecondTrialCanBeRefused()
    {
        var trialEnd = Now.AddDays(14);
        var (_, subscription) = Subscription.StartFromProvider(Payer, Trialing(trialEnd), "pro", Now);

        var changed = subscription!.SyncFromProvider(
            new ProviderSubscriptionState("sub_trial", "cus_1", "price_pro", SubscriptionStatus.Active, Now.AddDays(44), false),
            "pro", Now.AddDays(15));

        Assert.True(changed);
        Assert.Equal(SubscriptionStatus.Active, subscription.Status);
        Assert.Equal(trialEnd, subscription.TrialEndsAt);
    }

    [Fact]
    public void TrialWillEnd_RaisesTheIntegrationEvent()
    {
        var (_, subscription) = Subscription.StartFromProvider(Payer, Trialing(Now.AddDays(3)), "pro", Now);

        var result = subscription!.NotifyTrialWillEnd(Now);

        Assert.True(result.IsSuccess);
        var raised = Assert.Single(subscription.Events.OfType<SubscriptionTrialWillEnd>());
        Assert.Equal(Payer, raised.BillingOwnerId);
        Assert.Equal("pro", raised.PlanCode);
        Assert.Equal(Now.AddDays(3), raised.TrialEndsAt);
    }

    [Fact]
    public void TrialWillEnd_OutsideATrial_IsRejected()
    {
        var (_, subscription) = Subscription.StartFromProvider(Payer,
            new ProviderSubscriptionState("sub_1", "cus_1", "price_pro", SubscriptionStatus.Active, Now.AddDays(30), false), "pro", Now);

        var result = subscription!.NotifyTrialWillEnd(Now);

        Assert.True(result.IsFailure);
        Assert.Empty(subscription.Events.OfType<SubscriptionTrialWillEnd>());
    }
}
