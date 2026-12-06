using Andor.Subscriptions.Application.Billing;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>What the Stripe adapter asks Stripe to do: customers, trials, portal, price changes, cancellation, coupons and pauses.</summary>
public sealed class StripePaymentProviderChangesTests
{
    private static readonly string User = StripeProviderFactory.UserId.ToString("D");

    [Fact]
    public async Task CreateCustomer_TiesTheCustomerToTheUser()
    {
        var stripe = new StripeStandIn().Respond("POST", "/v1/customers", """{"id":"cus_new","object":"customer"}""");

        var id = await StripeProviderFactory.Create(stripe)
            .CreateCustomerAsync(StripeProviderFactory.UserId, "ana@example.test", TestContext.Current.CancellationToken);

        id.Should().Be("cus_new");
        stripe.Requests.Single().Form.Should().Contain("email", "ana@example.test").And.Contain("metadata[user_id]", User);
    }

    [Fact]
    public async Task CreateCustomer_WithABlankEmail_SendsNoEmail()
    {
        var stripe = new StripeStandIn().Respond("POST", "/v1/customers", """{"id":"cus_new","object":"customer"}""");

        _ = await StripeProviderFactory.Create(stripe).CreateCustomerAsync(StripeProviderFactory.UserId, " ", TestContext.Current.CancellationToken);

        stripe.Requests.Single().Form.Keys.Should().NotContain("email");
    }

    [Fact]
    public async Task CreateTrialSubscription_StartsATrialThatCancelsWithoutAPaymentMethod()
    {
        var stripe = new StripeStandIn().Respond("POST", "/v1/subscriptions", """{"id":"sub_trial","object":"subscription"}""");

        var id = await StripeProviderFactory.Create(stripe).CreateTrialSubscriptionAsync(
            new TrialRequest(StripeProviderFactory.UserId, "cus_1", "price_plus", "plus", 14), TestContext.Current.CancellationToken);

        id.Should().Be("sub_trial");
        stripe.Requests.Single().Form.Should().Contain("customer", "cus_1")
            .And.Contain("items[0][price]", "price_plus")
            .And.Contain("trial_period_days", "14")
            .And.Contain("trial_settings[end_behavior][missing_payment_method]", "cancel")
            .And.Contain("payment_settings[save_default_payment_method]", "on_subscription")
            .And.Contain("metadata[user_id]", User)
            .And.Contain("metadata[plan_code]", "plus");
    }

    [Fact]
    public async Task CreatePortalSession_ReturnsTheUrlAndComesBackToTheManagementPage()
    {
        var stripe = new StripeStandIn().Respond("POST", "/v1/billing_portal/sessions",
            """{"id":"bps_1","object":"billing_portal.session","url":"https://portal.example.test/bps_1"}""");

        var url = await StripeProviderFactory.Create(stripe).CreatePortalSessionAsync("cus_1", TestContext.Current.CancellationToken);

        url.Should().Be("https://portal.example.test/bps_1");
        stripe.Requests.Single().Form.Should().Contain("customer", "cus_1")
            .And.Contain("return_url", "https://app.example.test/assinatura/gerenciar");
    }

    [Fact]
    public async Task SetDefaultPaymentMethod_UpdatesTheSubscription()
    {
        var stripe = new StripeStandIn().Respond("POST", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson());

        await StripeProviderFactory.Create(stripe).SetDefaultPaymentMethodAsync("sub_1", "pm_1", TestContext.Current.CancellationToken);

        stripe.Requests.Single().Form.Should().Contain("default_payment_method", "pm_1");
    }

    [Theory]
    [InlineData(true, "always_invoice")]
    [InlineData(false, "none")]
    public async Task ChangePrice_SwapsTheItemPrice_InvoicingTheDifferenceOnlyWhenProrating(bool prorate, string behavior)
    {
        var stripe = new StripeStandIn()
            .Respond("GET", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson())
            .Respond("POST", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson());

        await StripeProviderFactory.Create(stripe).ChangePriceAsync("sub_1", "price_max", prorate, TestContext.Current.CancellationToken);

        stripe.Requests.Last().Form.Should().Contain("items[0][id]", "si_1")
            .And.Contain("items[0][price]", "price_max")
            .And.Contain("items[0][quantity]", "1")
            .And.Contain("proration_behavior", behavior);
    }

    private const string ScheduleJson = """
        {"id":"sub_sched_1","object":"subscription_schedule","status":"active","phases":[
          {"start_date":1000000000,"end_date":4000000000,"trial_end":4000000000,"items":[{"price":"price_pro","quantity":2}]}]}
        """;

    [Fact]
    public async Task SchedulePriceChange_CreatesAScheduleAndAddsAPhaseAtThePeriodEnd()
    {
        var stripe = new StripeStandIn()
            .Respond("GET", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson())
            .Respond("POST", "/v1/subscription_schedules", ScheduleJson)
            .Respond("POST", "/v1/subscription_schedules/sub_sched_1", ScheduleJson);

        await StripeProviderFactory.Create(stripe).SchedulePriceChangeAsync("sub_1", "price_basic", TestContext.Current.CancellationToken);

        stripe.Requests.Should().Contain(r => r.Path == "/v1/subscription_schedules" && r.Form["from_subscription"] == "sub_1");
        stripe.Requests.Last().Form.Should().Contain("end_behavior", "release")
            .And.Contain("proration_behavior", "none")
            .And.Contain("phases[0][items][0][price]", "price_pro")
            .And.Contain("phases[0][items][0][quantity]", "2")
            .And.Contain("phases[0][start_date]", "1000000000")
            .And.Contain("phases[0][end_date]", "4000000000")
            .And.Contain("phases[0][trial_end]", "4000000000")
            .And.Contain("phases[1][items][0][price]", "price_basic")
            .And.Contain("phases[1][start_date]", "4000000000")
            .And.Contain("phases[1][duration][interval]", "month");
    }

    [Fact]
    public async Task SchedulePriceChange_ReusesTheExistingScheduleAndDropsAnEndedTrial()
    {
        var endedTrial = ScheduleJson.Replace("\"trial_end\":4000000000", "\"trial_end\":1100000000");
        var stripe = new StripeStandIn()
            .Respond("GET", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson(extra: ""","schedule":"sub_sched_1" """))
            .Respond("GET", "/v1/subscription_schedules/sub_sched_1", endedTrial)
            .Respond("POST", "/v1/subscription_schedules/sub_sched_1", endedTrial);

        await StripeProviderFactory.Create(stripe).SchedulePriceChangeAsync("sub_1", "price_basic", TestContext.Current.CancellationToken);

        stripe.Requests.Should().NotContain(r => r.Method == "POST" && r.Path == "/v1/subscription_schedules");
        stripe.Requests.Last().Form.Keys.Should().NotContain("phases[0][trial_end]");
    }

    [Fact]
    public async Task ReleaseSchedule_DropsThePendingChange()
    {
        var stripe = new StripeStandIn().Respond("POST", "/v1/subscription_schedules/sub_sched_1/release", ScheduleJson);

        await StripeProviderFactory.Create(stripe).ReleaseScheduleAsync("sub_sched_1", TestContext.Current.CancellationToken);

        stripe.Requests.Should().ContainSingle(r => r.Method == "POST" && r.Path == "/v1/subscription_schedules/sub_sched_1/release");
    }

    [Fact]
    public async Task PreviewPriceChange_ReturnsWhatWouldBeChargedToday()
    {
        var stripe = new StripeStandIn().Respond("POST", "/v1/invoices/create_preview",
            """{"id":"upcoming","object":"invoice","amount_due":730,"currency":"eur"}""");

        var preview = await StripeProviderFactory.Create(stripe)
            .PreviewPriceChangeAsync("sub_1", "si_1", "price_max", TestContext.Current.CancellationToken);

        preview.Should().Be(new ProviderChangePreview(730, "eur"));
        stripe.Requests.Single().Form.Should().Contain("subscription", "sub_1")
            .And.Contain("subscription_details[items][0][id]", "si_1")
            .And.Contain("subscription_details[items][0][price]", "price_max")
            .And.Contain("subscription_details[proration_behavior]", "always_invoice");
    }

    [Fact]
    public async Task SetCancelAtPeriodEnd_RecordsTheReasonOfTheCancellation()
    {
        var stripe = new StripeStandIn().Respond("POST", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson());

        await StripeProviderFactory.Create(stripe)
            .SetCancelAtPeriodEndAsync("sub_1", true, "too_expensive", "pricey", TestContext.Current.CancellationToken);

        stripe.Requests.Single().Form.Should().Contain("cancel_at_period_end", "true")
            .And.Contain("cancellation_details[feedback]", "too_expensive")
            .And.Contain("cancellation_details[comment]", "pricey");
    }

    [Fact]
    public async Task SetCancelAtPeriodEnd_WithoutReason_SendsNoCancellationDetails()
    {
        var stripe = new StripeStandIn().Respond("POST", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson());

        await StripeProviderFactory.Create(stripe).SetCancelAtPeriodEndAsync("sub_1", true, null, null, TestContext.Current.CancellationToken);

        var form = stripe.Requests.Single().Form;
        form.Should().Contain("cancel_at_period_end", "true");
        form.Keys.Should().NotContain(key => key.StartsWith("cancellation_details", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SetCancelAtPeriodEnd_WhenKeepingTheSubscription_IgnoresTheReason()
    {
        var stripe = new StripeStandIn().Respond("POST", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson());

        await StripeProviderFactory.Create(stripe).SetCancelAtPeriodEndAsync("sub_1", false, "other", "x", TestContext.Current.CancellationToken);

        var form = stripe.Requests.Single().Form;
        form.Should().Contain("cancel_at_period_end", "false");
        form.Keys.Should().NotContain(key => key.StartsWith("cancellation_details", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ApplyCoupon_AddsTheDiscountToTheSubscription()
    {
        var stripe = new StripeStandIn().Respond("POST", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson());

        await StripeProviderFactory.Create(stripe).ApplyCouponAsync("sub_1", "coupon_retain", TestContext.Current.CancellationToken);

        stripe.Requests.Single().Form.Should().Contain("discounts[0][coupon]", "coupon_retain");
    }

    [Fact]
    public async Task PauseCollection_VoidsInvoicesUntilTheResumeDate()
    {
        var stripe = new StripeStandIn().Respond("POST", "/v1/subscriptions/sub_1", StripeProviderFactory.SubscriptionJson());

        await StripeProviderFactory.Create(stripe).PauseCollectionAsync("sub_1",
            new DateTime(2027, 1, 15, 8, 0, 0, DateTimeKind.Utc), TestContext.Current.CancellationToken);

        stripe.Requests.Single().Form.Should().Contain("pause_collection[behavior]", "void")
            .And.Contain("pause_collection[resumes_at]", "1800000000");
    }
}
