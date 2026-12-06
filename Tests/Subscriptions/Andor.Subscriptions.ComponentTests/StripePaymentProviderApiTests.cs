using Andor.Subscriptions.Application.Billing;
using Andor.Subscriptions.Domain.Subscriptions;
using Andor.Subscriptions.Infrastructure.Billing;
using Microsoft.Extensions.Options;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>The Stripe adapter's API calls, answered by a loopback stand-in with canned JSON.</summary>
public sealed class StripePaymentProviderApiTests
{
    private static readonly Guid UserId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private static StripePaymentProvider NewProvider(StripeStandIn stripe, bool? managedPayments = null)
    {
        var provider = new StripePaymentProvider(Options.Create(new StripeOptions
        {
            ApiKey = "sk_test_stand_in",
            WebhookSecret = "whsec_stand_in",
            PublicUrl = "https://app.example.test",
            ManagedPaymentsEnabled = managedPayments,
        }));
        _ = stripe.Install(provider, "sk_test_stand_in");
        return provider;
    }

    private static string SubscriptionJson(string extra) =>
        """
        {"id":"sub_1","object":"subscription","customer":"cus_1","status":"active","cancel_at_period_end":true,
         "items":{"object":"list","data":[{"id":"si_1","object":"subscription_item","current_period_end":1800000000,
           "price":{"id":"price_pro","object":"price"}}]}
        """.Trim() + extra + "}";

    [Fact]
    public async Task CreateCheckoutSession_SendsTheSubscriptionSessionAndReturnsItsUrl()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var stripe = new StripeStandIn()
            .Respond("POST", "/v1/checkout/sessions", """{"id":"cs_1","object":"checkout.session","url":"https://checkout.example.test/cs_1"}""");

        var url = await NewProvider(stripe, managedPayments: false)
            .CreateCheckoutSessionAsync(new CheckoutRequest(UserId, "cus_1", "price_pro", "pro"), cancellationToken);

        url.Should().Be("https://checkout.example.test/cs_1");
        var request = stripe.Requests.Should().ContainSingle().Which;
        request.Authorization.Should().Be("Bearer sk_test_stand_in");
        request.Form.Should().Contain("mode", "subscription")
            .And.Contain("customer", "cus_1")
            .And.Contain("client_reference_id", UserId.ToString("D"))
            .And.Contain("line_items[0][price]", "price_pro")
            .And.Contain("line_items[0][quantity]", "1")
            .And.Contain("metadata[user_id]", UserId.ToString("D"))
            .And.Contain("metadata[plan_code]", "pro")
            .And.Contain("subscription_data[metadata][plan_code]", "pro")
            .And.Contain("success_url", "https://app.example.test/assinatura/confirmada?session_id={CHECKOUT_SESSION_ID}")
            .And.Contain("cancel_url", "https://app.example.test/assinatura/escolher")
            .And.Contain("managed_payments[enabled]", "false");
    }

    [Fact]
    public async Task CreateCheckoutSession_WithoutManagedPaymentsSetting_DoesNotSendIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var stripe = new StripeStandIn()
            .Respond("POST", "/v1/checkout/sessions", """{"id":"cs_1","object":"checkout.session","url":"https://checkout.example.test/cs_1"}""");

        _ = await NewProvider(stripe).CreateCheckoutSessionAsync(new CheckoutRequest(UserId, "cus_1", "price_pro", "pro"), cancellationToken);

        stripe.Requests.Single().Form.Keys.Should().NotContain(key => key.StartsWith("managed_payments", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CreateSetupCheckoutSession_SendsASetupSessionTiedToTheSubscription()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var stripe = new StripeStandIn()
            .Respond("POST", "/v1/checkout/sessions", """{"id":"cs_setup","object":"checkout.session","url":"https://checkout.example.test/cs_setup"}""");

        var url = await NewProvider(stripe).CreateSetupCheckoutSessionAsync(
            new SetupCheckoutRequest(UserId, "cus_1", "sub_trial", "plus", "EUR"), cancellationToken);

        url.Should().Be("https://checkout.example.test/cs_setup");
        stripe.Requests.Single().Form.Should().Contain("mode", "setup")
            .And.Contain("customer", "cus_1")
            .And.Contain("currency", "eur")
            .And.Contain("setup_intent_data[metadata][subscription_id]", "sub_trial")
            .And.Contain("setup_intent_data[metadata][plan_code]", "plus")
            .And.Contain("metadata[subscription_id]", "sub_trial");
    }

    [Fact]
    public async Task GetSubscriptionDetails_WithACardAsDefaultPaymentMethod_MapsBrandAndLastDigits()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var stripe = new StripeStandIn()
            .Respond("GET", "/v1/subscriptions/sub_1", SubscriptionJson(
                ""","default_payment_method":{"id":"pm_1","object":"payment_method","type":"card","card":{"brand":"visa","last4":"4242"}}"""));

        var details = await NewProvider(stripe).GetSubscriptionDetailsAsync("sub_1", cancellationToken);

        details.Should().NotBeNull();
        details.Should().BeEquivalentTo(new
        {
            Id = "sub_1",
            ItemId = "si_1",
            PriceId = "price_pro",
            Status = SubscriptionStatus.Active,
            CancelAtPeriodEnd = true,
            PaymentMethod = new ProviderPaymentMethod("visa", "4242"),
            NextInvoice = (ProviderInvoice?)null,
        });
    }

    [Fact]
    public async Task GetSubscriptionDetails_WithAnotherKindOfDefaultPaymentMethod_MapsItsTypeWithoutDigits()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var stripe = new StripeStandIn()
            .Respond("GET", "/v1/subscriptions/sub_1", SubscriptionJson(
                ""","default_payment_method":{"id":"pm_2","object":"payment_method","type":"sepa_debit"}"""));

        var details = await NewProvider(stripe).GetSubscriptionDetailsAsync("sub_1", cancellationToken);

        details?.PaymentMethod.Should().Be(new ProviderPaymentMethod("sepa_debit", ""));
    }

    [Fact]
    public async Task GetSubscriptionDetails_WithoutADefaultPaymentMethod_HasNoPaymentMethod()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var stripe = new StripeStandIn()
            .Respond("GET", "/v1/subscriptions/sub_1", SubscriptionJson(string.Empty));

        var details = await NewProvider(stripe).GetSubscriptionDetailsAsync("sub_1", cancellationToken);

        details.Should().NotBeNull();
        details?.PaymentMethod.Should().BeNull();
    }

    [Fact]
    public async Task GetSubscriptionDetails_ForAnUnknownSubscription_ReturnsNull()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var stripe = new StripeStandIn();

        var details = await NewProvider(stripe).GetSubscriptionDetailsAsync("sub_missing", cancellationToken);

        details.Should().BeNull();
    }

    [Fact]
    public async Task ResumeCollection_UnsetsPauseCollectionWithAnEmptyValue()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var stripe = new StripeStandIn()
            .Respond("POST", "/v1/subscriptions/sub_1", SubscriptionJson(string.Empty));

        await NewProvider(stripe).ResumeCollectionAsync("sub_1", cancellationToken);

        var request = stripe.Requests.Should().ContainSingle().Which;
        request.Method.Should().Be("POST");
        request.Form.Should().Contain("pause_collection", string.Empty);
    }
}
