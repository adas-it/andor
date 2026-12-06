using Andor.Subscriptions.Application.Billing;
using Andor.Subscriptions.Domain.Subscriptions;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>What the Stripe adapter reads: prices, subscriptions, invoices and setup sessions, answered by the stand-in.</summary>
public sealed class StripePaymentProviderLookupTests
{
    [Fact]
    public async Task GetPrice_MapsTheStripePrice()
    {
        var stripe = new StripeStandIn().Respond("GET", "/v1/prices/price_pro",
            """{"id":"price_pro","object":"price","active":true,"currency":"eur","unit_amount":1250,"recurring":{"interval":"month","interval_count":1}}""");

        var price = await StripeProviderFactory.Create(stripe).GetPriceAsync("price_pro", TestContext.Current.CancellationToken);

        price.Should().Be(new ProviderPrice("price_pro", true, "eur", 1250, "month", 1));
    }

    [Fact]
    public async Task GetPrice_OfAOneTimePrice_HasNoInterval()
    {
        var stripe = new StripeStandIn().Respond("GET", "/v1/prices/price_once",
            """{"id":"price_once","object":"price","active":false,"currency":"usd","unit_amount":500}""");

        var price = await StripeProviderFactory.Create(stripe).GetPriceAsync("price_once", TestContext.Current.CancellationToken);

        price.Should().Be(new ProviderPrice("price_once", false, "usd", 500, null, 0));
    }

    [Fact]
    public async Task GetPrice_OfAnUnknownPrice_ReturnsNull()
    {
        var price = await StripeProviderFactory.Create(new StripeStandIn()).GetPriceAsync("price_missing", TestContext.Current.CancellationToken);

        price.Should().BeNull();
    }

    [Fact]
    public async Task GetSubscription_MapsStatePeriodAndTheUserFromMetadata()
    {
        var stripe = new StripeStandIn().Respond("GET", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson("trialing",
            ""","trial_end":1700000000,"metadata":{"user_id":"bbbbbbbb-0000-0000-0000-000000000002"}"""));

        var subscription = await StripeProviderFactory.Create(stripe).GetSubscriptionAsync("sub_1", TestContext.Current.CancellationToken);

        subscription.Should().NotBeNull();
        subscription.Should().BeEquivalentTo(new
        {
            Id = "sub_1",
            CustomerId = "cus_1",
            PriceId = "price_pro",
            Status = SubscriptionStatus.Trialing,
            CancelAtPeriodEnd = false,
            UserId = (Guid?)StripeProviderFactory.UserId,
        });
        subscription?.CurrentPeriodEnd.Should().Be(new DateTime(2027, 1, 15, 8, 0, 0, DateTimeKind.Utc));
        subscription?.TrialEnd.Should().Be(new DateTime(2023, 11, 14, 22, 13, 20, DateTimeKind.Utc));
    }

    [Fact]
    public async Task GetSubscription_WithoutUserMetadata_HasNoUser()
    {
        var stripe = new StripeStandIn().Respond("GET", "/v1/subscriptions/sub_1",
            StripeProviderFactory.SubscriptionJson(extra: ""","metadata":{"user_id":"not-a-guid"}"""));

        var subscription = await StripeProviderFactory.Create(stripe).GetSubscriptionAsync("sub_1", TestContext.Current.CancellationToken);

        subscription.Should().NotBeNull();
        subscription?.UserId.Should().BeNull();
        subscription?.TrialEnd.Should().BeNull();
    }

    [Fact]
    public async Task GetSubscription_WithoutItems_ReturnsNull()
    {
        var stripe = new StripeStandIn().Respond("GET", "/v1/subscriptions/sub_1",
            """{"id":"sub_1","object":"subscription","customer":"cus_1","status":"active","items":{"object":"list","data":[]}}""");

        var subscription = await StripeProviderFactory.Create(stripe).GetSubscriptionAsync("sub_1", TestContext.Current.CancellationToken);

        subscription.Should().BeNull();
    }

    [Fact]
    public async Task GetSubscription_ForAnUnknownSubscription_ReturnsNull()
    {
        var subscription = await StripeProviderFactory.Create(new StripeStandIn())
            .GetSubscriptionAsync("sub_missing", TestContext.Current.CancellationToken);

        subscription.Should().BeNull();
    }

    [Fact]
    public async Task GetSubscriptionDetails_ShowsTheUpcomingInvoice()
    {
        var stripe = new StripeStandIn()
            .Respond("GET", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson())
            .Respond("POST", "/v1/invoices/create_preview",
                """{"id":"upcoming","object":"invoice","amount_due":1250,"currency":"eur","next_payment_attempt":1800000000}""");

        var details = await StripeProviderFactory.Create(stripe).GetSubscriptionDetailsAsync("sub_1", TestContext.Current.CancellationToken);

        details?.NextInvoice.Should().Be(new ProviderInvoice(1250, "eur", new DateTime(2027, 1, 15, 8, 0, 0, DateTimeKind.Utc)));
        stripe.Requests.Should().Contain(r => r.Path == "/v1/invoices/create_preview" && r.Form["subscription"] == "sub_1");
    }

    [Fact]
    public async Task GetSubscriptionDetails_WhenThePreviewFails_HasNoUpcomingInvoice()
    {
        var stripe = new StripeStandIn().Respond("GET", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson());

        var details = await StripeProviderFactory.Create(stripe).GetSubscriptionDetailsAsync("sub_1", TestContext.Current.CancellationToken);

        details.Should().NotBeNull();
        details?.NextInvoice.Should().BeNull();
    }

    [Fact]
    public async Task GetSubscriptionDetails_OfACanceledSubscription_DoesNotAskForAnInvoicePreview()
    {
        var stripe = new StripeStandIn().Respond("GET", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson("canceled"));

        var details = await StripeProviderFactory.Create(stripe).GetSubscriptionDetailsAsync("sub_1", TestContext.Current.CancellationToken);

        details?.Status.Should().Be(SubscriptionStatus.Canceled);
        details?.NextInvoice.Should().BeNull();
        stripe.Requests.Should().NotContain(r => r.Path == "/v1/invoices/create_preview");
    }

    [Fact]
    public async Task GetSubscriptionDetails_WithACollectionPause_ReportsWhenItResumes()
    {
        var stripe = new StripeStandIn().Respond("GET", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson(
            extra: ""","pause_collection":{"behavior":"void","resumes_at":1800000000}""", status: "active"));

        var details = await StripeProviderFactory.Create(stripe).GetSubscriptionDetailsAsync("sub_1", TestContext.Current.CancellationToken);

        details?.PauseResumesAt.Should().Be(new DateTime(2027, 1, 15, 8, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task GetSubscriptionDetails_WithAnOpenEndedPause_ResumesAtTheEndOfTime()
    {
        var stripe = new StripeStandIn().Respond("GET", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson(
            extra: ""","pause_collection":{"behavior":"void"}"""));

        var details = await StripeProviderFactory.Create(stripe).GetSubscriptionDetailsAsync("sub_1", TestContext.Current.CancellationToken);

        details?.PauseResumesAt.Should().Be(DateTime.MaxValue);
    }

    [Fact]
    public async Task GetSubscriptionDetails_WithAPendingSchedule_ReportsTheScheduledPrice()
    {
        var stripe = new StripeStandIn().Respond("GET", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson(
            extra: """
            ,"schedule":{"id":"sub_sched_1","object":"subscription_schedule","status":"active","phases":[
              {"start_date":1000000000,"end_date":4000000000,"items":[{"price":"price_pro","quantity":1}]},
              {"start_date":4000000000,"end_date":4100000000,"items":[{"price":"price_basic","quantity":1}]}]}
            """));

        var details = await StripeProviderFactory.Create(stripe).GetSubscriptionDetailsAsync("sub_1", TestContext.Current.CancellationToken);

        details?.ScheduleId.Should().Be("sub_sched_1");
        details?.ScheduledPriceId.Should().Be("price_basic");
    }

    [Fact]
    public async Task GetSubscriptionDetails_WithAReleasedSchedule_HasNoScheduledPrice()
    {
        var stripe = new StripeStandIn().Respond("GET", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson(
            extra: """
            ,"schedule":{"id":"sub_sched_1","object":"subscription_schedule","status":"released","phases":[
              {"start_date":4000000000,"end_date":4100000000,"items":[{"price":"price_basic","quantity":1}]}]}
            """));

        var details = await StripeProviderFactory.Create(stripe).GetSubscriptionDetailsAsync("sub_1", TestContext.Current.CancellationToken);

        details?.ScheduledPriceId.Should().BeNull();
    }

    [Fact]
    public async Task GetSubscriptionDetails_WithoutItems_ReturnsNull()
    {
        var stripe = new StripeStandIn().Respond("GET", "/v1/subscriptions/sub_1",
            """{"id":"sub_1","object":"subscription","customer":"cus_1","status":"active","items":{"object":"list","data":[]}}""");

        var details = await StripeProviderFactory.Create(stripe).GetSubscriptionDetailsAsync("sub_1", TestContext.Current.CancellationToken);

        details.Should().BeNull();
    }

    [Fact]
    public async Task ListInvoices_MapsAmountsToMajorUnitsAndTakesTheLineDescription()
    {
        var stripe = new StripeStandIn().Respond("GET", "/v1/invoices", """
            {"object":"list","data":[
              {"id":"in_1","object":"invoice","created":1700000000,"description":"Invoice note","total":1250,"currency":"eur","status":"paid",
               "invoice_pdf":"https://pdf.example.test/in_1","lines":{"object":"list","data":[{"id":"il_1","object":"line_item","description":"Pro plan"}]}},
              {"id":"in_2","object":"invoice","created":1700000000,"description":"Only the invoice note","total":0,"currency":"eur"}]}
            """);

        var invoices = await StripeProviderFactory.Create(stripe).ListInvoicesAsync("cus_1", 2, TestContext.Current.CancellationToken);

        invoices.Should().HaveCount(2);
        invoices[0].Should().Be(new ProviderInvoiceItem("in_1", new DateTime(2023, 11, 14, 22, 13, 20, DateTimeKind.Utc), "Pro plan", 12.5m,
            "EUR", "paid", "https://pdf.example.test/in_1"));
        invoices[1].Description.Should().Be("Only the invoice note");
        invoices[1].Status.Should().BeEmpty();
        invoices[1].PdfUrl.Should().BeNull();
    }

    [Fact]
    public async Task GetSetupSession_ReadsTheIdentifiersFromTheSetupIntentMetadata()
    {
        var stripe = new StripeStandIn().Respond("GET", "/v1/checkout/sessions/cs_setup", """
            {"id":"cs_setup","object":"checkout.session","metadata":{"user_id":"ignored"},
             "setup_intent":{"id":"seti_1","object":"setup_intent","payment_method":"pm_1",
               "metadata":{"user_id":"bbbbbbbb-0000-0000-0000-000000000002","subscription_id":"sub_trial","plan_code":"plus"}}}
            """);

        var session = await StripeProviderFactory.Create(stripe).GetSetupSessionAsync("cs_setup", TestContext.Current.CancellationToken);

        session.Should().Be(new ProviderSetupSession("cs_setup", "sub_trial", "plus", "pm_1", StripeProviderFactory.UserId));
    }

    [Fact]
    public async Task GetSetupSession_WithoutSetupIntentMetadata_FallsBackToTheSessionMetadata()
    {
        var stripe = new StripeStandIn().Respond("GET", "/v1/checkout/sessions/cs_setup", """
            {"id":"cs_setup","object":"checkout.session","metadata":{"subscription_id":"sub_trial","plan_code":"plus"}}
            """);

        var session = await StripeProviderFactory.Create(stripe).GetSetupSessionAsync("cs_setup", TestContext.Current.CancellationToken);

        session.Should().Be(new ProviderSetupSession("cs_setup", "sub_trial", "plus", null, null));
    }

    [Fact]
    public async Task GetSetupSession_ForAnUnknownSession_ReturnsNull()
    {
        var session = await StripeProviderFactory.Create(new StripeStandIn())
            .GetSetupSessionAsync("cs_missing", TestContext.Current.CancellationToken);

        session.Should().BeNull();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("coupon_retain", "coupon_retain")]
    public void RetentionCoupon_IsOnlyOfferedWhenConfigured(string? configured, string? expected)
        => StripeProviderFactory.Create(new StripeStandIn(), configured).RetentionCouponId.Should().Be(expected);
}
