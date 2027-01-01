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
/// Stripe integration through the real HTTP pipeline with a fake provider (ADR-0010, phase 5): linking prices,
/// checkout, billing portal and idempotent webhooks. Each test has its own factory.
/// </summary>
public sealed class BillingApiTests : IAsyncLifetime
{
    private const string ProPrice = "price_pro_499";
    private const string ProYearlyPrice = "price_pro_1299_y";

    private readonly SubscriptionsApiFactory _factory = new();
    private static readonly Guid Payer = SubscriptionsApiFactory.EndUser.Id;

    public ValueTask InitializeAsync()
    {
        _factory.Payments.Prices[ProPrice] = new ProviderPrice(ProPrice, true, "eur", 499, "month", 1);
        _factory.Payments.Prices["price_pro_wrong"] = new ProviderPrice("price_pro_wrong", true, "eur", 599, "month", 1);
        _factory.Payments.Prices[ProYearlyPrice] = new ProviderPrice(ProYearlyPrice, true, "eur", 1299, "year", 1);
        _factory.Payments.Prices["price_pro_yearly_wrong_interval"] = new ProviderPrice("price_pro_yearly_wrong_interval", true, "eur", 1299, "month", 1);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task LinkingAStripePrice_ChecksItAgainstThePlanPrice()
    {
        using var admin = _factory.CreateAdminClient();

        var wrong = await LinkAsync(admin, "price_pro_wrong");
        var missing = await LinkAsync(admin, "price_unknown");
        var right = await LinkAsync(admin, ProPrice);

        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(15_111, await ErrorCodeAsync(wrong));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        var pro = (await ReadAsync<PlanCatalogOutput>(right)).Plans.Single(p => p.Code == "pro");
        Assert.Equal(ProPrice, pro.ProviderPriceId);
        Assert.True(pro.IsPurchasable);
    }

    [Fact]
    public async Task Checkout_NeedsALinkedPlan_AndCreatesOneCustomerPerUser()
    {
        using var admin = _factory.CreateAdminClient();
        using var user = _factory.CreateAuthenticatedClient(SubscriptionsApiFactory.EndUser);

        var notLinked = await user.PostAsJsonAsync("v1/me/billing/checkout", new CheckoutInput("pro"), TestContext.Current.CancellationToken);
        (await LinkAsync(admin, ProPrice)).EnsureSuccessStatusCode();
        var first = await ReadAsync<BillingRedirectOutput>(await user.PostAsJsonAsync("v1/me/billing/checkout", new CheckoutInput("pro"), TestContext.Current.CancellationToken));
        _ = await ReadAsync<BillingRedirectOutput>(await user.PostAsJsonAsync("v1/me/billing/checkout", new CheckoutInput("pro"), TestContext.Current.CancellationToken));
        var free = await user.PostAsJsonAsync("v1/me/billing/checkout", new CheckoutInput("free"), TestContext.Current.CancellationToken);

        Assert.Equal(15_110, await ErrorCodeAsync(notLinked));
        Assert.Equal($"https://checkout.stripe.test/{ProPrice}", first.Url);
        Assert.Single(_factory.Payments.CreatedCustomers);
        Assert.All(_factory.Payments.Checkouts, c => Assert.Equal(Payer, c.UserId));
        Assert.Equal(15_110, await ErrorCodeAsync(free));
    }

    [Fact]
    public async Task Webhook_AppliesThePaidPlan_AndRedeliveriesAreNoOps()
    {
        using var admin = _factory.CreateAdminClient();
        using var user = _factory.CreateAuthenticatedClient(SubscriptionsApiFactory.EndUser);
        (await LinkAsync(admin, ProPrice)).EnsureSuccessStatusCode();
        SetSubscription(SubscriptionStatus.Active);

        var first = await WebhookAsync("evt_1", "customer.subscription.created");
        var again = await WebhookAsync("evt_1", "customer.subscription.created");
        var plan = await ReadAsync<EntitlementsOutput>(await user.GetAsync("v1/me/plan", TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Contains("Duplicate", await again.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, _factory.Payments.SubscriptionReads);
        Assert.Equal("pro", plan.Plan.Code);
        Assert.Equal("stripe", plan.Subscription!.Provider);
    }

    [Fact]
    public async Task Webhook_AlwaysAppliesTheProviderStateNow_NotTheEventOrder()
    {
        using var admin = _factory.CreateAdminClient();
        using var user = _factory.CreateAuthenticatedClient(SubscriptionsApiFactory.EndUser);
        (await LinkAsync(admin, ProPrice)).EnsureSuccessStatusCode();

        // Stripe already canceled the subscription; the late "created" event must not bring the plan back.
        SetSubscription(SubscriptionStatus.Canceled);
        (await WebhookAsync("evt_deleted", "customer.subscription.deleted")).EnsureSuccessStatusCode();
        (await WebhookAsync("evt_created_late", "customer.subscription.created")).EnsureSuccessStatusCode();

        Assert.Equal("free", (await ReadAsync<EntitlementsOutput>(await user.GetAsync("v1/me/plan", TestContext.Current.CancellationToken))).Plan.Code);
    }

    [Fact]
    public async Task Webhook_ForAnUnlinkedPrice_IsRetriedUntilThePriceIsLinked()
    {
        using var admin = _factory.CreateAdminClient();
        SetSubscription(SubscriptionStatus.Active);

        var beforeLink = await WebhookAsync("evt_1", "customer.subscription.updated");
        (await LinkAsync(admin, ProPrice)).EnsureSuccessStatusCode();
        var retried = await WebhookAsync("evt_1", "customer.subscription.updated");

        Assert.Equal(HttpStatusCode.InternalServerError, beforeLink.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        Assert.Contains("Processed", await retried.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Webhook_WithABadSignature_IsRejected()
    {
        using var client = _factory.CreateClient();
        using var content = new StringContent("""{"id":"evt_x","type":"customer.subscription.created"}""", Encoding.UTF8, "application/json");
        content.Headers.Add("Stripe-Signature", "t=1,v1=forged");

        var response = await client.PostAsync("v1/webhooks/stripe", content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task APaidSubscription_IsNotCanceledByAnAdministrator()
    {
        using var admin = _factory.CreateAdminClient();
        (await LinkAsync(admin, ProPrice)).EnsureSuccessStatusCode();
        SetSubscription(SubscriptionStatus.Active);
        (await WebhookAsync("evt_1", "customer.subscription.created")).EnsureSuccessStatusCode();

        var cancel = await admin.DeleteAsync($"v1/subscriptions/users/{Payer}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, cancel.StatusCode);
    }

    [Fact]
    public async Task Portal_NeedsABillingAccount_AndBillingCanBeOff()
    {
        using var user = _factory.CreateAuthenticatedClient(SubscriptionsApiFactory.EndUser);

        var noAccount = await user.PostAsync("v1/me/billing/portal", null, TestContext.Current.CancellationToken);
        _factory.Payments.IsConfigured = false;
        var off = await user.PostAsJsonAsync("v1/me/billing/checkout", new CheckoutInput("pro"), TestContext.Current.CancellationToken);
        var webhookWhenOff = await WebhookAsync("evt_off", "customer.subscription.created");

        Assert.Equal(15_112, await ErrorCodeAsync(noAccount));
        Assert.Equal(15_108, await ErrorCodeAsync(off));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, webhookWhenOff.StatusCode);
    }

    [Fact]
    public async Task YearlyPrice_ValidatesIntervalAndSupportsPublicOutputAndCheckout()
    {
        using var admin = _factory.CreateAdminClient();
        using var anon = _factory.CreateClient();
        using var user = _factory.CreateAuthenticatedClient(SubscriptionsApiFactory.EndUser);

        var badDecimals = await LinkYearlyAsync(admin, 12.999m, ProYearlyPrice);
        var wrongInterval = await LinkYearlyAsync(admin, 12.99m, "price_pro_yearly_wrong_interval");
        var ok = await LinkYearlyAsync(admin, 12.99m, ProYearlyPrice, "lemven_pro_yearly", "lemven_pro:yearly");

        Assert.Equal(HttpStatusCode.BadRequest, badDecimals.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, wrongInterval.StatusCode);
        var updated = await ReadAsync<PlanCatalogOutput>(ok);
        var pro = updated.Plans.Single(p => p.Code == "pro");
        Assert.Equal(12.99m, pro.YearlyPrice!.Amount);
        Assert.Equal("year", pro.YearlyPrice.Interval);
        Assert.Equal(ProYearlyPrice, pro.YearlyProviderPriceId);
        Assert.Equal("lemven_pro_yearly", pro.AppleYearlyProductId);
        Assert.Equal("lemven_pro:yearly", pro.GoogleYearlyProductId);

        var publicPlans = await ReadAsync<IReadOnlyList<PublicPlanOutput>>(await anon.GetAsync("v1/plans/public", TestContext.Current.CancellationToken));
        var publicPro = publicPlans.Single(p => p.Code == "pro");
        Assert.Equal(12.99m, publicPro.YearlyPrice!.Amount);
        Assert.True(publicPro.IsYearlyPurchasable);

        var checkout = await ReadAsync<BillingRedirectOutput>(
            await user.PostAsJsonAsync("v1/me/billing/checkout", new CheckoutInput("pro", "year"), TestContext.Current.CancellationToken));
        Assert.Equal($"https://checkout.stripe.test/{ProYearlyPrice}", checkout.Url);
    }

    private static async Task<HttpResponseMessage> LinkYearlyAsync(HttpClient admin, decimal yearlyPrice, string yearlyPriceId,
        string? appleYearlyId = null, string? googleYearlyId = null)
    {
        var catalog = await ReadAsync<PlanCatalogOutput>(await admin.GetAsync("v1/plans"));
        var input = new UpdatePlanCatalogInput(catalog.Version, catalog.Plans.Select(p =>
            new UpdatePlanInput(p.Code, p.Name, p.IsActive, p.Price.Amount, p.Features,
                p.Limits.ToDictionary(l => l.Key, l => new LimitInput(l.Value.Value, l.Value.Unlimited)),
                p.ProviderPriceId,
                p.Code == "pro" ? yearlyPrice : null,
                p.Code == "pro" ? yearlyPriceId : null,
                p.AppleProductId,
                p.Code == "pro" ? appleYearlyId : null,
                p.GoogleProductId,
                p.Code == "pro" ? googleYearlyId : null)).ToList());
        return await admin.PutAsJsonAsync("v1/plans", input);
    }

    private void SetSubscription(SubscriptionStatus status)
        => _factory.Payments.Subscriptions["sub_1"] = new ProviderSubscription("sub_1", "cus_1", ProPrice, status,
            DateTime.UtcNow.AddDays(30), false, Payer);

    private async Task<HttpResponseMessage> WebhookAsync(string id, string type)
    {
        using var client = _factory.CreateClient();
        var payload = JsonSerializer.Serialize(new Dictionary<string, string> { ["id"] = id, ["type"] = type, ["subscription"] = "sub_1" });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        content.Headers.Add("Stripe-Signature", FakePaymentProvider.ValidSignature);
        return await client.PostAsync("v1/webhooks/stripe", content);
    }

    private static async Task<HttpResponseMessage> LinkAsync(HttpClient admin, string priceId)
    {
        var catalog = await ReadAsync<PlanCatalogOutput>(await admin.GetAsync("v1/plans"));
        var input = new UpdatePlanCatalogInput(catalog.Version, catalog.Plans.Select(p =>
            new UpdatePlanInput(p.Code, p.Name, p.IsActive, p.Price.Amount, p.Features,
                p.Limits.ToDictionary(l => l.Key, l => new LimitInput(l.Value.Value, l.Value.Unlimited)),
                p.Code == "pro" ? priceId : null)).ToList());
        return await admin.PutAsJsonAsync("v1/plans", input);
    }

    private static async Task<int> ErrorCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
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
