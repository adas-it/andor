using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Andor.Subscriptions.Application.Billing;
using Andor.Subscriptions.Contracts.Requests;
using Andor.Subscriptions.Contracts.Responses;
using Andor.Subscriptions.Domain.Subscriptions;
using Andor.Subscriptions.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>
/// Onboarding and self-service billing (trial, setup checkout, plan changes, cancellation with retention) through the real
/// HTTP pipeline with the fake provider. The local plan must only ever change through webhooks.
/// </summary>
public sealed class BillingTrialAndManagementTests : IAsyncLifetime
{
    private const string ProPrice = "price_pro_499";
    private const string PlusPrice = "price_plus_999";

    private readonly SubscriptionsApiFactory _factory = new();
    private static readonly Guid Payer = SubscriptionsApiFactory.EndUser.Id;
    private static readonly string TrialSubscription = $"sub_trial_{Payer:N}";

    public async ValueTask InitializeAsync()
    {
        _factory.Payments.Prices[ProPrice] = new ProviderPrice(ProPrice, true, "eur", 499, "month", 1);
        _factory.Payments.Prices[PlusPrice] = new ProviderPrice(PlusPrice, true, "eur", 999, "month", 1);
        using var admin = _factory.CreateAdminClient();
        (await LinkAsync(admin)).EnsureSuccessStatusCode();
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    // ---------- trial ----------

    [Fact]
    public async Task Trial_CreatesAStripeTrial_AndTheLocalPlanOnlyChangesWithTheWebhook()
    {
        using var user = User();

        var response = await user.PostAsJsonAsync("v1/me/billing/trial", new TrialInput("pro"), TestContext.Current.CancellationToken);
        var before = await ReadAsync<EntitlementsOutput>(await user.GetAsync("v1/me/plan", TestContext.Current.CancellationToken));
        (await WebhookAsync("evt_trial_created", "customer.subscription.created", TrialSubscription)).EnsureSuccessStatusCode();
        var after = await ReadAsync<EntitlementsOutput>(await user.GetAsync("v1/me/plan", TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var trial = Assert.Single(_factory.Payments.Trials);
        Assert.Equal(14, trial.TrialDays);
        Assert.Equal(ProPrice, trial.PriceId);
        Assert.Equal("free", before.Plan.Code);
        Assert.Equal("pro", after.Plan.Code);
        Assert.Equal("trialing", after.Subscription!.Status);
        Assert.NotNull(after.Subscription.TrialEndsAt);
        // The plan's entitlements apply during the trial.
        Assert.True(after.Features["reports.export"]);
    }

    [Fact]
    public async Task Trial_IsOfferedOnce()
    {
        using var user = User();
        (await user.PostAsJsonAsync("v1/me/billing/trial", new TrialInput("pro"), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        // Before the webhook (Stripe still creating it) and after the trial ended.
        var beforeWebhook = await user.PostAsJsonAsync("v1/me/billing/trial", new TrialInput("plus"), TestContext.Current.CancellationToken);
        await WebhookAsync("evt_created", "customer.subscription.created", TrialSubscription);
        SetStatus(TrialSubscription, SubscriptionStatus.Canceled);
        await WebhookAsync("evt_deleted", "customer.subscription.deleted", TrialSubscription);
        var afterTrial = await user.PostAsJsonAsync("v1/me/billing/trial", new TrialInput("pro"), TestContext.Current.CancellationToken);

        Assert.Equal(15_113, await ErrorCodeAsync(beforeWebhook));
        Assert.Equal(15_113, await ErrorCodeAsync(afterTrial));
        Assert.Single(_factory.Payments.Trials);
    }

    [Fact]
    public async Task Trial_RejectsPlansThatCannotBeBought()
    {
        using var user = User();

        var free = await user.PostAsJsonAsync("v1/me/billing/trial", new TrialInput("free"), TestContext.Current.CancellationToken);
        var unknown = await user.PostAsJsonAsync("v1/me/billing/trial", new TrialInput("gold"), TestContext.Current.CancellationToken);

        Assert.Equal(15_110, await ErrorCodeAsync(free));
        Assert.Equal(15_102, await ErrorCodeAsync(unknown));
        Assert.Empty(_factory.Payments.Trials);
    }

    [Fact]
    public async Task Trial_IsRefusedWhileASubscriptionRuns()
    {
        using var user = User();
        SetSubscription("sub_paid", ProPrice, SubscriptionStatus.Active);
        await WebhookAsync("evt_paid", "customer.subscription.created", "sub_paid");

        var response = await user.PostAsJsonAsync("v1/me/billing/trial", new TrialInput("plus"), TestContext.Current.CancellationToken);

        Assert.Equal(15_109, await ErrorCodeAsync(response));
    }

    // ---------- checkout ----------

    [Fact]
    public async Task Checkout_DuringATrialWithoutCard_UsesSetupMode()
    {
        using var user = await TrialingUserAsync();

        var redirect = await ReadAsync<BillingRedirectOutput>(
            await user.PostAsJsonAsync("v1/me/billing/checkout", new CheckoutInput("plus"), TestContext.Current.CancellationToken));

        var setup = Assert.Single(_factory.Payments.SetupCheckouts);
        Assert.Equal(TrialSubscription, setup.SubscriptionId);
        Assert.Equal("plus", setup.PlanCode);
        Assert.Equal($"https://checkout.stripe.test/setup/{TrialSubscription}", redirect.Url);
        Assert.Empty(_factory.Payments.Checkouts);
    }

    [Fact]
    public async Task Checkout_WithoutSubscription_UsesSubscriptionModeWithoutTrial()
    {
        using var user = User();

        _ = await ReadAsync<BillingRedirectOutput>(await user.PostAsJsonAsync("v1/me/billing/checkout", new CheckoutInput("pro"), TestContext.Current.CancellationToken));

        Assert.Single(_factory.Payments.Checkouts);
        Assert.Empty(_factory.Payments.SetupCheckouts);
        Assert.Empty(_factory.Payments.Trials);
    }

    // ---------- webhooks ----------

    [Fact]
    public async Task SetupCheckoutCompleted_SetsTheCard_AndSwitchesToTheChosenPlanWithoutProration_Once()
    {
        using var user = await TrialingUserAsync();
        _factory.Payments.SetupSessions["cs_setup_1"] = new ProviderSetupSession("cs_setup_1", TrialSubscription, "plus", "pm_1", Payer);

        var first = await WebhookAsync("evt_setup", "checkout.session.completed", null, objectId: "cs_setup_1", mode: "setup");
        var again = await WebhookAsync("evt_setup", "checkout.session.completed", null, objectId: "cs_setup_1", mode: "setup");
        var subscription = await ReadAsync<MySubscriptionOutput>(await user.GetAsync("v1/me/subscription", TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Contains("Duplicate", await again.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var change = Assert.Single(_factory.Payments.PriceChanges);
        Assert.Equal((TrialSubscription, PlusPrice, false), change);
        Assert.Equal("plus", subscription.PlanCode);
        Assert.Equal("trialing", subscription.Status);
        Assert.Equal(new PaymentMethodOutput("visa", "4242"), subscription.PaymentMethod);
    }

    [Fact]
    public async Task SetupCheckoutCompleted_ForTheSamePlan_DoesNotChangeThePrice()
    {
        using var user = await TrialingUserAsync();
        _factory.Payments.SetupSessions["cs_setup_2"] = new ProviderSetupSession("cs_setup_2", TrialSubscription, "pro", "pm_1", Payer);

        (await WebhookAsync("evt_setup_2", "checkout.session.completed", null, objectId: "cs_setup_2", mode: "setup"))
            .EnsureSuccessStatusCode();

        Assert.Empty(_factory.Payments.PriceChanges);
        Assert.True(_factory.Payments.PaymentMethods.ContainsKey(TrialSubscription));
    }

    [Fact]
    public async Task TrialWillEnd_PublishesTheIntegrationEventThroughTheOutbox_Once()
    {
        using var _ = await TrialingUserAsync();

        await WebhookAsync("evt_will_end", "customer.subscription.trial_will_end", TrialSubscription);
        await WebhookAsync("evt_will_end", "customer.subscription.trial_will_end", TrialSubscription);

        await using var scope = _factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SubscriptionsContext>();
        var events = await context.OutboxMessages.AsNoTracking()
            .Where(m => m.Type.Contains("SubscriptionTrialWillEnd"))
            .ToListAsync(TestContext.Current.CancellationToken);
        var message = Assert.Single(events);
        Assert.Contains(Payer.ToString(), message.Content);
    }

    [Fact]
    public async Task InvoiceEvents_MoveBetweenPastDueAndActive_AndDeletionReturnsToTheDefaultPlan()
    {
        using var user = User();
        SetSubscription("sub_paid", ProPrice, SubscriptionStatus.Active);
        await WebhookAsync("evt_created", "customer.subscription.created", "sub_paid");

        SetStatus("sub_paid", SubscriptionStatus.PastDue);
        await WebhookAsync("evt_failed", "invoice.payment_failed", "sub_paid");
        var pastDue = await ReadAsync<EntitlementsOutput>(await user.GetAsync("v1/me/plan", TestContext.Current.CancellationToken));

        SetStatus("sub_paid", SubscriptionStatus.Active);
        await WebhookAsync("evt_paid", "invoice.paid", "sub_paid");
        var active = await ReadAsync<EntitlementsOutput>(await user.GetAsync("v1/me/plan", TestContext.Current.CancellationToken));

        SetStatus("sub_paid", SubscriptionStatus.Canceled);
        await WebhookAsync("evt_deleted", "customer.subscription.deleted", "sub_paid");
        var canceled = await ReadAsync<EntitlementsOutput>(await user.GetAsync("v1/me/plan", TestContext.Current.CancellationToken));

        Assert.Equal(("pro", "past_due"), (pastDue.Plan.Code, pastDue.Subscription!.Status.Replace("pastdue", "past_due")));
        Assert.Equal(("pro", "active"), (active.Plan.Code, active.Subscription!.Status));
        Assert.Equal("free", canceled.Plan.Code);
    }

    // ---------- my subscription ----------

    [Fact]
    public async Task MySubscription_WithoutSubscription_IsNoContent()
    {
        using var user = User();

        var response = await user.GetAsync("v1/me/subscription", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task MySubscription_ShowsCardNextInvoiceAndOffers()
    {
        using var user = await PayingUserAsync(ProPrice);

        var subscription = await ReadAsync<MySubscriptionOutput>(await user.GetAsync("v1/me/subscription", TestContext.Current.CancellationToken));

        Assert.Equal("pro", subscription.PlanCode);
        Assert.Equal("active", subscription.Status);
        Assert.Equal(4.99m, subscription.NextInvoice!.Amount);
        Assert.Equal("EUR", subscription.NextInvoice.Currency);
        Assert.Equal(["pause"], subscription.RetentionOffers);
    }

    // ---------- change plan ----------

    [Fact]
    public async Task ChangePlan_Upgrade_IsImmediateAndProrated()
    {
        using var user = await PayingUserAsync(ProPrice);

        var preview = await ReadAsync<ChangePlanPreviewOutput>(
            await user.PostAsJsonAsync("v1/me/billing/change-plan/preview", new ChangePlanInput("plus"), TestContext.Current.CancellationToken));
        var changed = await user.PostAsJsonAsync("v1/me/billing/change-plan", new ChangePlanInput("plus"), TestContext.Current.CancellationToken);
        var plan = await ReadAsync<EntitlementsOutput>(await user.GetAsync("v1/me/plan", TestContext.Current.CancellationToken));

        Assert.Equal("upgrade", preview.Kind);
        Assert.Equal(5.00m, preview.AmountDueToday);
        Assert.Equal(9.99m, preview.NextRenewalAmount);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(("sub_paid", PlusPrice, true), Assert.Single(_factory.Payments.PriceChanges));
        // Still "pro" locally until Stripe's webhook confirms the change.
        Assert.Equal("pro", plan.Plan.Code);
    }

    [Fact]
    public async Task ChangePlan_Downgrade_IsScheduledForThePeriodEnd()
    {
        using var user = await PayingUserAsync(PlusPrice);

        var preview = await ReadAsync<ChangePlanPreviewOutput>(
            await user.PostAsJsonAsync("v1/me/billing/change-plan/preview", new ChangePlanInput("pro"), TestContext.Current.CancellationToken));
        var changed = await ReadAsync<MySubscriptionOutput>(
            await user.PostAsJsonAsync("v1/me/billing/change-plan", new ChangePlanInput("pro"), TestContext.Current.CancellationToken));

        Assert.Equal("downgrade", preview.Kind);
        Assert.Equal(0m, preview.AmountDueToday);
        Assert.Empty(_factory.Payments.PriceChanges);
        Assert.Equal(ProPrice, _factory.Payments.ScheduledPrices["sub_paid"]);
        Assert.Equal("pro", changed.ScheduledPlanCode);
    }

    [Fact]
    public async Task ChangePlan_ToFree_CancelsAtThePeriodEnd_AndTheSamePlanUndoesIt()
    {
        using var user = await PayingUserAsync(ProPrice);

        var preview = await ReadAsync<ChangePlanPreviewOutput>(
            await user.PostAsJsonAsync("v1/me/billing/change-plan/preview", new ChangePlanInput("free"), TestContext.Current.CancellationToken));
        var toFree = await ReadAsync<MySubscriptionOutput>(
            await user.PostAsJsonAsync("v1/me/billing/change-plan", new ChangePlanInput("free"), TestContext.Current.CancellationToken));
        var keep = await ReadAsync<MySubscriptionOutput>(
            await user.PostAsJsonAsync("v1/me/billing/change-plan", new ChangePlanInput("pro"), TestContext.Current.CancellationToken));
        var samePlanAgain = await user.PostAsJsonAsync("v1/me/billing/change-plan", new ChangePlanInput("pro"), TestContext.Current.CancellationToken);

        Assert.Equal("cancel", preview.Kind);
        Assert.True(toFree.CancelAtPeriodEnd);
        Assert.Null(toFree.NextInvoice);
        Assert.False(keep.CancelAtPeriodEnd);
        Assert.Equal(15_115, await ErrorCodeAsync(samePlanAgain));
    }

    [Fact]
    public async Task ChangePlan_DuringTheTrial_AppliesNowWithoutProrationOrSchedule()
    {
        using var user = await TrialingUserAsync();

        var preview = await ReadAsync<ChangePlanPreviewOutput>(
            await user.PostAsJsonAsync("v1/me/billing/change-plan/preview", new ChangePlanInput("plus"), TestContext.Current.CancellationToken));
        _ = await ReadAsync<MySubscriptionOutput>(await user.PostAsJsonAsync("v1/me/billing/change-plan", new ChangePlanInput("plus"), TestContext.Current.CancellationToken));

        Assert.Equal(0m, preview.AmountDueToday);
        Assert.Equal((TrialSubscription, PlusPrice, false), Assert.Single(_factory.Payments.PriceChanges));
        Assert.Empty(_factory.Payments.ScheduledPrices);
    }

    [Fact]
    public async Task ChangePlan_WithoutAPaidSubscription_IsRefused()
    {
        using var user = User();

        var response = await user.PostAsJsonAsync("v1/me/billing/change-plan", new ChangePlanInput("plus"), TestContext.Current.CancellationToken);

        Assert.Equal(15_106, await ErrorCodeAsync(response));
    }

    // ---------- cancel, retention, resume ----------

    [Fact]
    public async Task Cancel_NeedsAKnownReason_AndSendsTheFeedbackToStripe()
    {
        using var user = await PayingUserAsync(ProPrice);

        var unknown = await user.PostAsJsonAsync("v1/me/billing/cancel", new CancelSubscriptionInput("bored", null), TestContext.Current.CancellationToken);
        var canceled = await ReadAsync<MySubscriptionOutput>(
            await user.PostAsJsonAsync("v1/me/billing/cancel", new CancelSubscriptionInput("low_usage", " not using it "), TestContext.Current.CancellationToken));
        var plan = await ReadAsync<EntitlementsOutput>(await user.GetAsync("v1/me/plan", TestContext.Current.CancellationToken));

        Assert.Equal(15_116, await ErrorCodeAsync(unknown));
        Assert.True(canceled.CancelAtPeriodEnd);
        Assert.Equal(("sub_paid", true, "unused", "not using it"), Assert.Single(_factory.Payments.CancelRequests));
        Assert.Equal("pro", plan.Plan.Code);
    }

    [Fact]
    public async Task Retention_Discount_IsOnlyOfferedWithAConfiguredCoupon()
    {
        using var user = await PayingUserAsync(ProPrice);

        var withoutCoupon = await user.PostAsJsonAsync("v1/me/billing/retention", new RetentionInput("discount"), TestContext.Current.CancellationToken);
        _factory.Payments.RetentionCouponId = "coupon_keep_50";
        var offers = await ReadAsync<MySubscriptionOutput>(await user.GetAsync("v1/me/subscription", TestContext.Current.CancellationToken));
        var withCoupon = await user.PostAsJsonAsync("v1/me/billing/retention", new RetentionInput("discount"), TestContext.Current.CancellationToken);

        Assert.Equal(15_114, await ErrorCodeAsync(withoutCoupon));
        Assert.Contains("discount", offers.RetentionOffers);
        Assert.Equal(HttpStatusCode.OK, withCoupon.StatusCode);
        Assert.Equal(("sub_paid", "coupon_keep_50"), Assert.Single(_factory.Payments.Coupons));
    }

    [Fact]
    public async Task Retention_Pause_ThenResume_ClearsThePauseAndTheCancellation()
    {
        using var user = await PayingUserAsync(ProPrice);
        _ = await user.PostAsJsonAsync("v1/me/billing/cancel", new CancelSubscriptionInput("too_expensive", null), TestContext.Current.CancellationToken);

        var paused = await ReadAsync<MySubscriptionOutput>(
            await user.PostAsJsonAsync("v1/me/billing/retention", new RetentionInput("pause"), TestContext.Current.CancellationToken));
        var resumed = await ReadAsync<MySubscriptionOutput>(await user.PostAsync("v1/me/billing/resume", null, TestContext.Current.CancellationToken));

        Assert.NotNull(paused.PauseResumesAt);
        Assert.InRange(paused.PauseResumesAt!.Value, DateTime.UtcNow.AddDays(85), DateTime.UtcNow.AddDays(95));
        Assert.False(paused.CancelAtPeriodEnd);
        Assert.Null(resumed.PauseResumesAt);
        Assert.False(resumed.CancelAtPeriodEnd);
    }

    [Fact]
    public async Task Retention_Pause_IsNotOfferedDuringTheTrial()
    {
        using var user = await TrialingUserAsync();

        var response = await user.PostAsJsonAsync("v1/me/billing/retention", new RetentionInput("pause"), TestContext.Current.CancellationToken);

        Assert.Equal(15_114, await ErrorCodeAsync(response));
    }

    // ---------- helpers ----------

    private HttpClient User() => _factory.CreateAuthenticatedClient(SubscriptionsApiFactory.EndUser);

    private async Task<HttpClient> TrialingUserAsync()
    {
        var user = User();
        (await user.PostAsJsonAsync("v1/me/billing/trial", new TrialInput("pro"))).EnsureSuccessStatusCode();
        (await WebhookAsync("evt_trial", "customer.subscription.created", TrialSubscription)).EnsureSuccessStatusCode();
        return user;
    }

    private async Task<HttpClient> PayingUserAsync(string priceId)
    {
        var user = User();
        SetSubscription("sub_paid", priceId, SubscriptionStatus.Active);
        _factory.Payments.PaymentMethods["sub_paid"] = new ProviderPaymentMethod("visa", "4242");
        (await WebhookAsync("evt_paid_created", "customer.subscription.created", "sub_paid")).EnsureSuccessStatusCode();
        return user;
    }

    private void SetSubscription(string id, string priceId, SubscriptionStatus status)
        => _factory.Payments.Subscriptions[id] = new ProviderSubscription(id, FakePaymentProvider.CustomerOf(Payer), priceId,
            status, DateTime.UtcNow.AddDays(30), false, Payer);

    private void SetStatus(string id, SubscriptionStatus status)
        => _factory.Payments.Subscriptions[id] = _factory.Payments.Subscriptions[id] with { Status = status };

    private async Task<HttpResponseMessage> WebhookAsync(string id, string type, string? subscription,
        string? objectId = null, string? mode = null)
    {
        using var client = _factory.CreateClient();
        var body = new Dictionary<string, string?> { ["id"] = id, ["type"] = type, ["subscription"] = subscription };
        if (objectId is not null)
        {
            body["object_id"] = objectId;
            body["mode"] = mode;
            body["client_reference_id"] = Payer.ToString();
            body["customer"] = FakePaymentProvider.CustomerOf(Payer);
        }

        using var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        content.Headers.Add("Stripe-Signature", FakePaymentProvider.ValidSignature);
        return await client.PostAsync("v1/webhooks/stripe", content);
    }

    private static async Task<HttpResponseMessage> LinkAsync(HttpClient admin)
    {
        var catalog = await ReadAsync<PlanCatalogOutput>(await admin.GetAsync("v1/plans"));
        var input = new UpdatePlanCatalogInput(catalog.Version, catalog.Plans.Select(p =>
            new UpdatePlanInput(p.Code, p.Name, p.IsActive, p.Price.Amount, p.Features,
                p.Limits.ToDictionary(l => l.Key, l => new LimitInput(l.Value.Value, l.Value.Unlimited)),
                p.Code switch { "pro" => ProPrice, "plus" => PlusPrice, _ => null })).ToList());
        return await admin.PutAsJsonAsync("v1/plans", input);
    }

    private static async Task<int> ErrorCodeAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{(int)response.StatusCode}: {text}");
        using var document = JsonDocument.Parse(text);
        var code = document.RootElement.GetProperty("errors")[0].GetProperty("code");
        return code.ValueKind == JsonValueKind.Object ? code.GetProperty("value").GetInt32() : code.GetInt32();
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) where T : class
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<DefaultResponse<T>>(body, ComponentTestJson.Options)!.Data!;
    }
}
