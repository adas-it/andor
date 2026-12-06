using Andor.Subscriptions.Infrastructure.Billing;
using Microsoft.Extensions.Options;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>Builds the Stripe adapter wired to a <see cref="StripeStandIn"/>, with fake credentials.</summary>
internal static class StripeProviderFactory
{
    public const string ApiKey = "sk_test_fake";

    public static readonly Guid UserId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    public static StripePaymentProvider Create(StripeStandIn stripe, string? retentionCoupon = null)
    {
        var provider = new StripePaymentProvider(Options.Create(new StripeOptions
        {
            ApiKey = ApiKey,
            WebhookSecret = "whsec_fake",
            PublicUrl = "https://app.example.test",
            RetentionCouponId = retentionCoupon,
        }));
        _ = stripe.Install(provider, ApiKey);
        return provider;
    }

    /// <summary>A subscription with one item (<c>si_1</c>, price <c>price_pro</c>) and the given extra JSON members.</summary>
    public static string SubscriptionJson(string status = "active", string extra = "") =>
        "{\"id\":\"sub_1\",\"object\":\"subscription\",\"customer\":\"cus_1\",\"status\":\"" + status + "\"," +
        "\"cancel_at_period_end\":false,\"items\":{\"object\":\"list\",\"data\":[{\"id\":\"si_1\",\"object\":\"subscription_item\"," +
        "\"current_period_end\":1800000000,\"price\":{\"id\":\"price_pro\",\"object\":\"price\"}}]}" + extra + "}";
}
