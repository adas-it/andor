using System.Security.Cryptography;
using System.Text;
using Andor.Subscriptions.Application.Billing;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>Webhook events about invoices and other objects: only identifiers are read from the signed payload.</summary>
public sealed class StripePaymentProviderWebhookObjectsTests
{
    private const string Secret = "whsec_fake";

    private static string Sign(string payload)
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(Secret));
        return $"t={timestamp},v1={Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{timestamp}.{payload}"))).ToLowerInvariant()}";
    }

    private static ProviderWebhookEvent Parse(string payload)
        => StripeProviderFactory.Create(new StripeStandIn()).ParseWebhook(payload, Sign(payload));

    [Fact]
    public void AnInvoiceEvent_CarriesTheSubscriptionOfItsParent()
    {
        const string payload = """
            {"id":"evt_inv","object":"event","api_version":"2020-08-27","created":1700000000,"type":"invoice.payment_failed",
             "data":{"object":{"id":"in_1","object":"invoice","customer":"cus_1",
               "parent":{"type":"subscription_details","subscription_details":{"subscription":"sub_1"}}}}}
            """;

        Parse(payload).Should().Be(new ProviderWebhookEvent("evt_inv", "invoice.payment_failed", "sub_1", "cus_1", null, "in_1"));
    }

    [Fact]
    public void AnInvoiceWithoutASubscription_HasNoSubscriptionId()
    {
        const string payload = """
            {"id":"evt_inv","object":"event","api_version":"2020-08-27","created":1700000000,"type":"invoice.paid",
             "data":{"object":{"id":"in_2","object":"invoice","customer":"cus_1"}}}
            """;

        Parse(payload).SubscriptionId.Should().BeNull();
    }

    [Fact]
    public void AnEventAboutAnotherObject_CarriesOnlyItsTypeAndId()
    {
        const string payload = """
            {"id":"evt_cus","object":"event","api_version":"2020-08-27","created":1700000000,"type":"customer.updated",
             "data":{"object":{"id":"cus_1","object":"customer"}}}
            """;

        Parse(payload).Should().Be(new ProviderWebhookEvent("evt_cus", "customer.updated", null, null, null));
    }
}
