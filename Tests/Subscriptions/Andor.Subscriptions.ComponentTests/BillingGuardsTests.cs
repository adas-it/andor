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

namespace Andor.Subscriptions.ComponentTests;

/// <summary>
/// The refusals of self-service billing: provider not configured, no running subscription, plans that cannot be chosen,
/// and offers that keep a subscription. Only "pro" is linked to a Stripe price, so "plus" is not purchasable.
/// </summary>
public sealed class BillingGuardsTests : IAsyncLifetime
{
    private const string ProPrice = "price_pro_499";
    private const int BillingNotConfigured = 15_108;
    private const int SubscriptionNotFound = 15_106;

    private readonly SubscriptionsApiFactory _factory = new();
    private static readonly Guid Payer = SubscriptionsApiFactory.EndUser.Id;

    public async ValueTask InitializeAsync()
    {
        _factory.Payments.Prices[ProPrice] = new ProviderPrice(ProPrice, true, "eur", 499, "month", 1);
        using var admin = _factory.CreateAdminClient();
        var catalog = await ReadAsync<PlanCatalogOutput>(await admin.GetAsync("v1/plans", TestContext.Current.CancellationToken));
        var input = new UpdatePlanCatalogInput(catalog.Version, catalog.Plans.Select(p =>
            new UpdatePlanInput(p.Code, p.Name, p.IsActive, p.Price.Amount, p.Features,
                p.Limits.ToDictionary(l => l.Key, l => new LimitInput(l.Value.Value, l.Value.Unlimited)),
                p.Code == "pro" ? ProPrice : null)).ToList());
        (await admin.PutAsJsonAsync("v1/plans", input, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Theory]
    [InlineData("v1/me/billing/portal", "")]
    [InlineData("v1/me/billing/trial", """{"planCode":"pro"}""")]
    [InlineData("v1/me/billing/change-plan", """{"planCode":"pro"}""")]
    [InlineData("v1/me/billing/change-plan/preview", """{"planCode":"pro"}""")]
    [InlineData("v1/me/billing/cancel", """{"reason":"other"}""")]
    [InlineData("v1/me/billing/retention", """{"offer":"pause"}""")]
    [InlineData("v1/me/billing/resume", "")]
    public async Task WithoutProviderCredentials_EveryBillingActionIsRefused(string path, string body)
    {
        _factory.Payments.IsConfigured = false;
        using var user = User();

        var response = await user.PostAsync(path, Json(body), TestContext.Current.CancellationToken);

        Assert.Equal(BillingNotConfigured, await ErrorCodeAsync(response));
    }

    [Theory]
    [InlineData("v1/me/billing/change-plan/preview", """{"planCode":"pro"}""")]
    [InlineData("v1/me/billing/change-plan", """{"planCode":"pro"}""")]
    [InlineData("v1/me/billing/cancel", """{"reason":"other"}""")]
    [InlineData("v1/me/billing/retention", """{"offer":"pause"}""")]
    [InlineData("v1/me/billing/resume", "")]
    public async Task WithoutARunningSubscription_ChangesAreRefused(string path, string body)
    {
        using var user = User();

        var response = await user.PostAsync(path, Json(body), TestContext.Current.CancellationToken);

        Assert.Equal(SubscriptionNotFound, await ErrorCodeAsync(response));
    }

    [Fact]
    public async Task Portal_NeedsABillingAccount_ThatCheckoutCreates()
    {
        using var user = User();

        var before = await user.PostAsync("v1/me/billing/portal", null, TestContext.Current.CancellationToken);
        (await user.PostAsJsonAsync("v1/me/billing/checkout", new CheckoutInput("pro"), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        var after = await ReadAsync<BillingRedirectOutput>(await user.PostAsync("v1/me/billing/portal", null, TestContext.Current.CancellationToken));

        Assert.Equal(15_112, await ErrorCodeAsync(before));
        Assert.Equal($"https://billing.stripe.test/{FakePaymentProvider.CustomerOf(Payer)}", after.Url);
    }

    [Fact]
    public async Task Checkout_IsRefusedWhileThePlanIsAlreadyPaid()
    {
        using var user = await PayingUserAsync();

        var response = await user.PostAsJsonAsync("v1/me/billing/checkout", new CheckoutInput("pro"), TestContext.Current.CancellationToken);

        Assert.Equal(15_109, await ErrorCodeAsync(response));
        Assert.Empty(_factory.Payments.Checkouts);
        Assert.Empty(_factory.Payments.SetupCheckouts);
    }

    [Fact]
    public async Task Checkout_IsRefusedWhileAManualGrantRuns()
    {
        using var admin = _factory.CreateAdminClient();
        using var user = User();
        (await admin.PutAsJsonAsync($"v1/subscriptions/users/{Payer}", new GrantSubscriptionInput("plus", null), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var response = await user.PostAsJsonAsync("v1/me/billing/checkout", new CheckoutInput("pro"), TestContext.Current.CancellationToken);

        Assert.Equal(15_109, await ErrorCodeAsync(response));
        Assert.Empty(_factory.Payments.Checkouts);
    }

    [Fact]
    public async Task PlanChanges_RejectUnknownUnlinkedAndCurrentPlans()
    {
        using var user = await PayingUserAsync();

        foreach (var path in new[] { "v1/me/billing/change-plan/preview", "v1/me/billing/change-plan" })
        {
            var unknown = await user.PostAsJsonAsync(path, new ChangePlanInput("gold"), TestContext.Current.CancellationToken);
            var notLinked = await user.PostAsJsonAsync(path, new ChangePlanInput("plus"), TestContext.Current.CancellationToken);
            var current = await user.PostAsJsonAsync(path, new ChangePlanInput("pro"), TestContext.Current.CancellationToken);

            Assert.Equal(15_102, await ErrorCodeAsync(unknown));
            Assert.Equal(15_110, await ErrorCodeAsync(notLinked));
            Assert.Equal(15_115, await ErrorCodeAsync(current));
        }

        Assert.Empty(_factory.Payments.PriceChanges);
    }

    [Fact]
    public async Task Cancel_KeepsAtMost500CharactersOfTheComment()
    {
        using var user = await PayingUserAsync();

        (await user.PostAsJsonAsync("v1/me/billing/cancel", new CancelSubscriptionInput("other", new string('x', 800)), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var request = Assert.Single(_factory.Payments.CancelRequests);
        Assert.True(request.Cancel);
        Assert.Equal(new string('x', 500), request.Comment);
    }

    [Fact]
    public async Task AcceptingTheDiscount_KeepsTheCancelledSubscription()
    {
        _factory.Payments.RetentionCouponId = "coupon_retain";
        using var user = await PayingUserAsync();
        (await user.PostAsJsonAsync("v1/me/billing/cancel", new CancelSubscriptionInput("too_expensive", null), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var subscription = await ReadAsync<MySubscriptionOutput>(
            await user.PostAsJsonAsync("v1/me/billing/retention", new RetentionInput("discount"), TestContext.Current.CancellationToken));

        Assert.False(subscription.CancelAtPeriodEnd);
        Assert.Equal(("sub_paid", "coupon_retain"), Assert.Single(_factory.Payments.Coupons));
        Assert.Equal(("sub_paid", false), _factory.Payments.CancelRequests.Select(r => (r.SubscriptionId, r.Cancel)).Last());
    }

    [Fact]
    public async Task Resume_AfterACancellation_UndoesIt()
    {
        using var user = await PayingUserAsync();
        (await user.PostAsJsonAsync("v1/me/billing/cancel", new CancelSubscriptionInput("low_usage", null), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var subscription = await ReadAsync<MySubscriptionOutput>(await user.PostAsync("v1/me/billing/resume", null, TestContext.Current.CancellationToken));

        Assert.False(subscription.CancelAtPeriodEnd);
        Assert.Equal(("sub_paid", false), _factory.Payments.CancelRequests.Select(r => (r.SubscriptionId, r.Cancel)).Last());
    }

    // ---------- webhooks that change nothing ----------

    [Fact]
    public async Task Webhook_WithoutProviderCredentials_AsksStripeToRetryLater()
    {
        _factory.Payments.IsConfigured = false;

        var response = await WebhookAsync("evt_off", "customer.subscription.updated", "sub_paid");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Webhook_WithAnInvalidSignature_IsRejected()
    {
        using var client = _factory.CreateClient();
        using var content = new StringContent("""{"id":"evt_bad","type":"x"}""", Encoding.UTF8, "application/json");
        content.Headers.Add("Stripe-Signature", "t=1,v1=forged");

        var response = await client.PostAsync("v1/webhooks/stripe", content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Webhook_AboutNoSubscription_IsIgnored()
        => Assert.Equal("Ignored", await OutcomeAsync(await WebhookAsync("evt_customer", "customer.updated", null)));

    [Fact]
    public async Task Webhook_AboutAnUnknownSubscription_IsIgnored()
        => Assert.Equal("Ignored", await OutcomeAsync(await WebhookAsync("evt_ghost", "customer.subscription.updated", "sub_ghost")));

    [Fact]
    public async Task Webhook_OfASetupCheckoutWithoutACard_IsIgnoredAndLeavesTheSubscriptionAlone()
    {
        _factory.Payments.SetupSessions["cs_nocard"] = new ProviderSetupSession("cs_nocard", "sub_paid", "pro", null, Payer);

        var response = await WebhookAsync("evt_setup", "checkout.session.completed", null, "cs_nocard", "setup");

        Assert.Equal("Ignored", await OutcomeAsync(response));
        Assert.Empty(_factory.Payments.PaymentMethods);
    }

    [Fact]
    public async Task Webhook_OfASubscriptionWithoutAKnownUser_IsIgnoredAndGrantsNothing()
    {
        _factory.Payments.Subscriptions["sub_orphan"] = new ProviderSubscription("sub_orphan", "cus_stranger", ProPrice,
            SubscriptionStatus.Active, DateTime.UtcNow.AddDays(30), false, null);

        var response = await WebhookAsync("evt_orphan", "customer.subscription.created", "sub_orphan");
        using var user = User();
        var plan = await ReadAsync<EntitlementsOutput>(await user.GetAsync("v1/me/plan", TestContext.Current.CancellationToken));

        Assert.Equal("Ignored", await OutcomeAsync(response));
        Assert.Equal("free", plan.Plan.Code);
    }

    [Fact]
    public async Task Webhook_OfAPriceLinkedToNoPlan_IsRetriedNotMarkedProcessed()
    {
        _factory.Payments.Subscriptions["sub_other"] = new ProviderSubscription("sub_other", FakePaymentProvider.CustomerOf(Payer),
            "price_unlinked", SubscriptionStatus.Active, DateTime.UtcNow.AddDays(30), false, Payer);

        var first = await WebhookAsync("evt_unlinked", "customer.subscription.created", "sub_other");
        var again = await WebhookAsync("evt_unlinked", "customer.subscription.created", "sub_other");

        Assert.Equal(HttpStatusCode.InternalServerError, first.StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, again.StatusCode);
    }

    // ---------- helpers ----------

    private HttpClient User() => _factory.CreateAuthenticatedClient(SubscriptionsApiFactory.EndUser);

    private async Task<HttpClient> PayingUserAsync()
    {
        var user = User();
        _factory.Payments.Subscriptions["sub_paid"] = new ProviderSubscription("sub_paid", FakePaymentProvider.CustomerOf(Payer),
            ProPrice, SubscriptionStatus.Active, DateTime.UtcNow.AddDays(30), false, Payer);
        _factory.Payments.PaymentMethods["sub_paid"] = new ProviderPaymentMethod("visa", "4242");
        (await WebhookAsync("evt_paid_created", "customer.subscription.created", "sub_paid")).EnsureSuccessStatusCode();
        return user;
    }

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
        return await client.PostAsync("v1/webhooks/stripe", content, TestContext.Current.CancellationToken);
    }

    private static StringContent Json(string body) => new(body.Length == 0 ? "{}" : body, Encoding.UTF8, "application/json");

    private static async Task<string?> OutcomeAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        using var document = JsonDocument.Parse(text);
        return document.RootElement.GetProperty("outcome").GetString();
    }

    private static async Task<int> ErrorCodeAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{(int)response.StatusCode}: {text}");
        using var document = JsonDocument.Parse(text);
        var code = document.RootElement.GetProperty("errors")[0].GetProperty("code");
        return code.ValueKind == JsonValueKind.Object ? code.GetProperty("value").GetInt32() : code.GetInt32();
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) where T : class
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<DefaultResponse<T>>(body, ComponentTestJson.Options)?.Data
               ?? throw new InvalidOperationException("The response has no data.");
    }
}
