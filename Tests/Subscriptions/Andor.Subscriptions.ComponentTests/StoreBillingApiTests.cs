using System.Net;
using System.Net.Http.Headers;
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

/// <summary>Plans bought in the mobile app, through the real HTTP pipeline with stand-in stores.</summary>
public sealed class StoreBillingApiTests : IAsyncLifetime
{
    private const string ApplePro = "lemven_pro_monthly";
    private const string GooglePro = "lemven_pro:monthly";
    private const string StripePro = "price_pro_499";

    private static readonly Guid Payer = SubscriptionsApiFactory.EndUser.Id;
    private static readonly TestUser OtherUser = new(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000003"), "Users");

    private readonly SubscriptionsApiFactory _factory = new();
    private HttpClient _user = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _factory.Payments.Prices[StripePro] = new ProviderPrice(StripePro, true, "eur", 499, "month", 1);
        _user = _factory.CreateAuthenticatedClient(SubscriptionsApiFactory.EndUser);

        using var admin = _factory.CreateAdminClient();
        var catalog = await ReadAsync<PlanCatalogOutput>(await admin.GetAsync("v1/plans", Token));
        var input = new UpdatePlanCatalogInput(catalog.Version, catalog.Plans.Select(p =>
            new UpdatePlanInput(p.Code, p.Name, p.IsActive, p.Price.Amount, p.Features,
                p.Limits.ToDictionary(l => l.Key, l => new LimitInput(l.Value.Value, l.Value.Unlimited)),
                p.Code == "pro" ? StripePro : null,
                AppleProductId: p.Code == "pro" ? ApplePro : null,
                GoogleProductId: p.Code == "pro" ? GooglePro : null)).ToList());
        (await admin.PutAsJsonAsync("v1/plans", input, Token)).EnsureSuccessStatusCode();
    }

    public async ValueTask DisposeAsync()
    {
        _user.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Products_AreTheLinkedPlans_AndEmptyUntilTheStoreIsConfigured()
    {
        var apple = await ProductsAsync("apple");
        _factory.Google.IsConfigured = false;
        var google = await ProductsAsync("google");
        var unknown = await _user.GetAsync("v1/me/billing/store/other/products", Token);
        using var anonymous = _factory.CreateClient();
        anonymous.SetAnonymous();

        Assert.Equal(Payer, apple.AccountToken);
        Assert.Null(apple.BlockedBy);
        Assert.Equal(new StoreProductOutput("pro", apple.Products[0].PlanName, "month", ApplePro), Assert.Single(apple.Products));
        Assert.Empty(google.Products);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("v1/me/billing/store/apple/products", Token)).StatusCode);
    }

    [Fact]
    public async Task APurchase_GivesThePlan_AndIsAcknowledged()
    {
        _factory.Google.Subscriptions["token"] = Bought("token", GooglePro) with { NeedsAcknowledgement = true };

        var subscription = await ReadAsync<MySubscriptionOutput>(await SubmitAsync(_user, "google", "token"));

        Assert.Equal(("pro", "active", "google"), (subscription.PlanCode, subscription.Status, subscription.Provider));
        Assert.Equal("pro", await PlanAsync(_user));
        Assert.Equal(["token"], _factory.Google.Acknowledged);
    }

    [Fact]
    public async Task APurchase_IsRefused_WhenUnknownEndedOrNotConfigured()
    {
        _factory.Apple.Subscriptions["2"] = Bought("2", ApplePro) with { Status = SubscriptionStatus.Expired };
        _factory.Google.IsConfigured = false;

        Assert.Equal(15_117, await ErrorCodeAsync(await SubmitAsync(_user, "apple", "1")));
        Assert.Equal(15_117, await ErrorCodeAsync(await SubmitAsync(_user, "apple", "2")));
        Assert.Equal(15_117, await ErrorCodeAsync(await SubmitAsync(_user, "apple", " ")));
        Assert.Equal(15_108, await ErrorCodeAsync(await SubmitAsync(_user, "google", "token")));
        Assert.Equal("free", await PlanAsync(_user));
    }

    [Fact]
    public async Task APurchase_OfAProductWithoutAPlan_IsNotAcknowledged()
    {
        _factory.Google.Subscriptions["token"] = Bought("token", "unknown") with { NeedsAcknowledgement = true };

        Assert.Equal(15_110, await ErrorCodeAsync(await SubmitAsync(_user, "google", "token")));
        Assert.Empty(_factory.Google.Acknowledged);
    }

    [Fact]
    public async Task APurchase_BelongsToTheUserWhoMadeIt()
    {
        using var other = _factory.CreateAuthenticatedClient(OtherUser);
        _factory.Apple.Subscriptions["1"] = Bought("1", ApplePro);
        _factory.Apple.Subscriptions["2"] = Bought("2", ApplePro) with { AccountToken = null };
        (await SubmitAsync(_user, "apple", "2")).EnsureSuccessStatusCode();

        Assert.Equal(15_118, await ErrorCodeAsync(await SubmitAsync(other, "apple", "1")));
        Assert.Equal(15_118, await ErrorCodeAsync(await SubmitAsync(other, "apple", "2")));
        Assert.Equal("free", await PlanAsync(other));
    }

    [Fact]
    public async Task TheSameStoreAccount_CanSubscribeForAnotherUser_OnlyAfterTheFirstOneEnded()
    {
        using var other = _factory.CreateAuthenticatedClient(OtherUser);
        _factory.Apple.Subscriptions["1"] = Bought("1", ApplePro);
        (await SubmitAsync(_user, "apple", "1")).EnsureSuccessStatusCode();

        _factory.Apple.Subscriptions["1"] = Bought("1", ApplePro) with { AccountToken = OtherUser.Id };
        var whileRunning = await SubmitAsync(other, "apple", "1");

        _factory.Apple.Subscriptions["1"] = Bought("1", ApplePro) with { Status = SubscriptionStatus.Expired };
        (await NotifyAsync("apple", "n1", "1")).EnsureSuccessStatusCode();
        _factory.Apple.Subscriptions["1"] = Bought("1", ApplePro) with { AccountToken = OtherUser.Id };
        var afterEnd = await SubmitAsync(other, "apple", "1");

        Assert.Equal(15_118, await ErrorCodeAsync(whileRunning));
        Assert.Equal(HttpStatusCode.OK, afterEnd.StatusCode);
        Assert.Equal("pro", await PlanAsync(other));
        Assert.Equal("free", await PlanAsync(_user));
    }

    [Fact]
    public async Task AStripePayer_IsNotSoldASecondSubscription()
    {
        await StripeAsync(SubscriptionStatus.Active, "evt_1");
        _factory.Google.Subscriptions["token"] = Bought("token", GooglePro) with { NeedsAcknowledgement = true };

        Assert.Equal("stripe", (await ProductsAsync("google")).BlockedBy);
        Assert.Equal(15_109, await ErrorCodeAsync(await SubmitAsync(_user, "google", "token")));
        Assert.Contains("Ignored", await (await NotifyAsync("google", "n1", "token", FakeAppStore.ValidAuthorization)).Content.ReadAsStringAsync(Token));
        Assert.Empty(_factory.Google.Acknowledged);
    }

    [Fact]
    public async Task AStripeTrial_GivesWayToThePurchase_AndNeverCharges()
    {
        await StripeAsync(SubscriptionStatus.Trialing, "evt_1");
        _factory.Apple.Subscriptions["1"] = Bought("1", ApplePro);

        Assert.Null((await ProductsAsync("apple")).BlockedBy);
        var bought = await ReadAsync<MySubscriptionOutput>(await SubmitAsync(_user, "apple", "1"));
        var canceledAtStripe = _factory.Payments.Subscriptions["sub_1"].CancelAtPeriodEnd;
        await StripeAsync(SubscriptionStatus.Trialing, "evt_2");
        await StripeAsync(SubscriptionStatus.Canceled, "evt_3");
        var checkout = await _user.PostAsJsonAsync("v1/me/billing/checkout", new CheckoutInput("pro"), Token);

        Assert.Equal("apple", bought.Provider);
        Assert.True(canceledAtStripe);
        Assert.Equal("apple", (await ReadAsync<MySubscriptionOutput>(await _user.GetAsync("v1/me/subscription", Token))).Provider);
        Assert.Equal(15_109, await ErrorCodeAsync(checkout));
    }

    [Fact]
    public async Task Notifications_FollowTheStoreState_OncePerId()
    {
        _factory.Apple.Subscriptions["1"] = Bought("1", ApplePro);
        var before = await NotifyAsync("apple", "n0", "1");
        (await SubmitAsync(_user, "apple", "1")).EnsureSuccessStatusCode();

        _factory.Apple.Subscriptions["1"] = Bought("1", ApplePro) with { CancelAtPeriodEnd = true };
        var canceled = await NotifyAsync("apple", "n1", "1");
        var repeated = await NotifyAsync("apple", "n1", "1");
        var mine = await ReadAsync<MySubscriptionOutput>(await _user.GetAsync("v1/me/subscription", Token));
        _factory.Apple.Subscriptions["1"] = Bought("1", ApplePro) with { Status = SubscriptionStatus.Canceled };
        (await NotifyAsync("apple", "n2", "1")).EnsureSuccessStatusCode();

        // An unauthenticated notification about a purchase not seen before does not even reach the store.
        Assert.Contains("Ignored", await before.Content.ReadAsStringAsync(Token));
        Assert.Contains("Processed", await canceled.Content.ReadAsStringAsync(Token));
        Assert.Contains("Duplicate", await repeated.Content.ReadAsStringAsync(Token));
        Assert.True(mine is { CancelAtPeriodEnd: true, Status: "active" });
        Assert.Equal("free", await PlanAsync(_user));
    }

    [Fact]
    public async Task AGooglePlanChange_FollowsTheLinkedPurchase_AndTheOldOneEndsNothing()
    {
        _factory.Google.Subscriptions["old"] = Bought("old", GooglePro);
        (await SubmitAsync(_user, "google", "old")).EnsureSuccessStatusCode();

        _factory.Google.Subscriptions["new"] = Bought("new", GooglePro) with { AccountToken = null, LinkedSubscriptionId = "old" };
        _factory.Google.Subscriptions["old"] = Bought("old", GooglePro) with { Status = SubscriptionStatus.Expired };
        var changed = await NotifyAsync("google", "n1", "new", FakeAppStore.ValidAuthorization);
        (await NotifyAsync("google", "n2", "old", FakeAppStore.ValidAuthorization)).EnsureSuccessStatusCode();

        Assert.Contains("Processed", await changed.Content.ReadAsStringAsync(Token));
        Assert.Equal("pro", await PlanAsync(_user));
    }

    [Fact]
    public async Task Notifications_AnswerWhatTheStoreMustDoNext()
    {
        _factory.Google.Subscriptions["token"] = Bought("token", "unknown");
        _factory.Google.Subscriptions["nobody"] = Bought("nobody", GooglePro) with { AccountToken = null };
        _factory.Apple.IsConfigured = false;
        const string Valid = FakeAppStore.ValidAuthorization;

        Assert.Equal(HttpStatusCode.InternalServerError, (await NotifyAsync("google", "n1", "token", Valid)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await NotifyAsync("google", "n2", "nobody", Valid)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await NotifyAsync("google", "n3", "missing", Valid)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await NotifyAsync("google", "n4", null, Valid)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await NotifyAsync("apple", "n5", "1")).StatusCode);
        using var client = _factory.CreateClient();
        using var text = new StringContent("text");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("v1/webhooks/google", text, Token)).StatusCode);
    }

    private static StoreSubscription Bought(string id, string product)
        => new(id, product, SubscriptionStatus.Active, DateTime.UtcNow.AddDays(30), false, Payer);

    private async Task StripeAsync(SubscriptionStatus status, string eventId)
    {
        _factory.Payments.Subscriptions["sub_1"] = new ProviderSubscription("sub_1", "cus_1", StripePro, status,
            DateTime.UtcNow.AddDays(10), false, Payer);
        using var client = _factory.CreateClient();
        using var content = new StringContent($$"""{"id":"{{eventId}}","type":"customer.subscription.updated","subscription":"sub_1"}""",
            Encoding.UTF8, "application/json");
        content.Headers.Add("Stripe-Signature", FakePaymentProvider.ValidSignature);
        (await client.PostAsync("v1/webhooks/stripe", content, Token)).EnsureSuccessStatusCode();
    }

    private async Task<HttpResponseMessage> NotifyAsync(string store, string id, string? token, string? authorization = null)
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"v1/webhooks/{store}");
        request.Content = JsonContent.Create(new { id, token });
        request.Headers.Authorization = authorization is null ? null : AuthenticationHeaderValue.Parse(authorization);
        return await client.SendAsync(request, Token);
    }

    private static Task<HttpResponseMessage> SubmitAsync(HttpClient client, string store, string token)
        => client.PostAsJsonAsync($"v1/me/billing/store/{store}/purchases", new StorePurchaseInput(token), Token);

    private async Task<StoreCatalogOutput> ProductsAsync(string store)
        => await ReadAsync<StoreCatalogOutput>(await _user.GetAsync($"v1/me/billing/store/{store}/products", Token));

    private static async Task<string> PlanAsync(HttpClient client)
        => (await ReadAsync<EntitlementsOutput>(await client.GetAsync("v1/me/plan", Token))).Plan.Code;

    private static async Task<int> ErrorCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        var code = document.RootElement.GetProperty("errors")[0].GetProperty("code");
        return code.ValueKind == JsonValueKind.Object ? code.GetProperty("value").GetInt32() : code.GetInt32();
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) where T : class
    {
        var body = await response.Content.ReadAsStringAsync(Token);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<DefaultResponse<T>>(body, ComponentTestJson.Options)!.Data!;
    }
}
