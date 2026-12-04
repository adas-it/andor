using System.Security.Cryptography;
using System.Text;
using Andor.Subscriptions.Application.Billing;
using Andor.Subscriptions.Domain.Subscriptions;
using Andor.Subscriptions.Infrastructure.Billing;
using Microsoft.Extensions.Options;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>The real Stripe adapter, offline: webhook signatures (HMAC-SHA256, replay window) and status mapping.</summary>
public sealed class StripePaymentProviderTests
{
    private const string Secret = "whsec_test_secret";

    private static readonly StripePaymentProvider Provider = new(Options.Create(new StripeOptions
    {
        ApiKey = "sk_test_unused",
        WebhookSecret = Secret,
    }));

    [Fact]
    public void ReturnPages_AreAppendedToTheFrontEndAddress()
    {
        var options = new StripeOptions { PublicUrl = "https://app.example.com/" };

        options.SuccessUrl.Should().Be("https://app.example.com/assinatura/confirmada?session_id={CHECKOUT_SESSION_ID}");
        options.CancelUrl.Should().Be("https://app.example.com/assinatura/escolher");
        options.PortalReturnUrl.Should().Be("https://app.example.com/assinatura/gerenciar");
    }

    private const string SubscriptionEvent = """
        {"id":"evt_1","object":"event","api_version":"2020-08-27","created":1700000000,"type":"customer.subscription.updated",
         "data":{"object":{"id":"sub_1","object":"subscription","customer":"cus_1","status":"active"}}}
        """;

    private const string CheckoutEvent = """
        {"id":"evt_2","object":"event","api_version":"2020-08-27","created":1700000000,"type":"checkout.session.completed",
         "data":{"object":{"id":"cs_1","object":"checkout.session","customer":"cus_1","subscription":"sub_1",
         "client_reference_id":"bbbbbbbb-0000-0000-0000-000000000002"}}}
        """;

    private const string SetupCheckoutEvent = """
        {"id":"evt_3","object":"event","api_version":"2020-08-27","created":1700000000,"type":"checkout.session.completed",
         "data":{"object":{"id":"cs_setup","object":"checkout.session","customer":"cus_1","mode":"setup",
         "metadata":{"subscription_id":"sub_trial","plan_code":"plus"},
         "client_reference_id":"bbbbbbbb-0000-0000-0000-000000000002"}}}
        """;

    private static string Sign(string payload, DateTimeOffset at, string secret = Secret)
    {
        var timestamp = at.ToUnixTimeSeconds();
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var signature = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{timestamp}.{payload}"))).ToLowerInvariant();
        return $"t={timestamp},v1={signature}";
    }

    [Fact]
    public void ASignedEvent_IsRead()
    {
        var webhook = Provider.ParseWebhook(SubscriptionEvent, Sign(SubscriptionEvent, DateTimeOffset.UtcNow));

        Assert.Equal(new ProviderWebhookEvent("evt_1", "customer.subscription.updated", "sub_1", "cus_1", null, "sub_1"), webhook);
    }

    [Fact]
    public void ASetupCheckoutSession_CarriesTheSubscriptionFromItsMetadata()
    {
        var webhook = Provider.ParseWebhook(SetupCheckoutEvent, Sign(SetupCheckoutEvent, DateTimeOffset.UtcNow));

        Assert.Equal("setup", webhook.Mode);
        Assert.Equal("cs_setup", webhook.ObjectId);
        Assert.Equal("sub_trial", webhook.SubscriptionId);
    }

    [Fact]
    public void ACheckoutSession_CarriesTheUserAndTheSubscription()
    {
        var webhook = Provider.ParseWebhook(CheckoutEvent, Sign(CheckoutEvent, DateTimeOffset.UtcNow));

        Assert.Equal("sub_1", webhook.SubscriptionId);
        Assert.Equal("bbbbbbbb-0000-0000-0000-000000000002", webhook.ClientReferenceId);
    }

    [Fact]
    public void ATamperedPayload_IsRejected()
    {
        var signature = Sign(SubscriptionEvent, DateTimeOffset.UtcNow);

        Assert.Throws<InvalidWebhookException>(() => Provider.ParseWebhook(SubscriptionEvent.Replace("cus_1", "cus_2"), signature));
    }

    [Fact]
    public void AnotherSecret_IsRejected()
        => Assert.Throws<InvalidWebhookException>(() =>
            Provider.ParseWebhook(SubscriptionEvent, Sign(SubscriptionEvent, DateTimeOffset.UtcNow, "whsec_other")));

    [Fact]
    public void AnOldSignature_IsRejected_ReplayProtection()
        => Assert.Throws<InvalidWebhookException>(() =>
            Provider.ParseWebhook(SubscriptionEvent, Sign(SubscriptionEvent, DateTimeOffset.UtcNow.AddMinutes(-10))));

    [Fact]
    public void AMissingSignature_IsRejected()
        => Assert.Throws<InvalidWebhookException>(() => Provider.ParseWebhook(SubscriptionEvent, null));

    [Theory]
    [InlineData("active", SubscriptionStatus.Active)]
    [InlineData("trialing", SubscriptionStatus.Trialing)]
    [InlineData("past_due", SubscriptionStatus.PastDue)]
    [InlineData("canceled", SubscriptionStatus.Canceled)]
    [InlineData("incomplete", SubscriptionStatus.Incomplete)]
    [InlineData("incomplete_expired", SubscriptionStatus.Expired)]
    [InlineData("unpaid", SubscriptionStatus.Expired)]
    [InlineData("paused", SubscriptionStatus.Expired)]
    [InlineData("something_new", SubscriptionStatus.Expired)]
    public void StripeStatuses_AreMapped_UnknownOnesDoNotGrantThePlan(string stripe, SubscriptionStatus expected)
        => Assert.Equal(expected, StripePaymentProvider.MapStatus(stripe));

    [Fact]
    public void WithoutSecrets_BillingIsOff()
        => Assert.False(new StripePaymentProvider(Options.Create(new StripeOptions())).IsConfigured);
}
