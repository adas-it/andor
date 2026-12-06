using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Andor.Subscriptions.Contracts.Requests;
using Andor.Subscriptions.Contracts.Responses;
using Andor.Subscriptions.RestApi;
using Limits = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits;
using Features = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Features;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>
/// Plans administration and effective entitlements through the real HTTP pipeline and authorization policies
/// (ADR-0010). Each test uses its own factory, so the seeded catalog always starts at version 1.
/// </summary>
public sealed class SubscriptionsApiTests : IAsyncLifetime
{
    private readonly SubscriptionsApiFactory _factory = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Plans_AreSeededWithThePrototypeValues()
    {
        using var admin = _factory.CreateAdminClient();

        var catalog = await GetPlansAsync(admin);

        Assert.Equal(1, catalog.Version);
        Assert.Equal(["free", "pro", "plus"], catalog.Plans.Select(p => p.Code));
        var plus = catalog.Plans.Single(p => p.Code == "plus");
        Assert.Equal(9.99m, plus.Price.Amount);
        Assert.Equal(new LimitOutput(5_000, true), plus.Limits[Limits.MonthlyTransactionsMax]);
        Assert.True(catalog.Plans.Single(p => p.Code == "free").IsDefault);
        Assert.Contains(catalog.Entitlements, e => e.Key == Limits.BudgetsMax && e.Scope == "billing_owner");
    }

    [Fact]
    public async Task Plans_RequireAuthentication()
    {
        using var client = _factory.CreateClient();
        client.SetAnonymous();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("v1/plans", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Plans_AdministratorWithoutTheAdminScope_IsForbidden()
    {
        using var client = _factory.CreateAuthenticatedClient(SubscriptionsApiFactory.Administrator);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("v1/plans", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Plans_EndUserCannotChangeThem_EvenWithTheScope()
    {
        using var admin = _factory.CreateAdminClient();
        var catalog = await GetPlansAsync(admin);
        using var user = _factory.CreateAuthenticatedClient(SubscriptionsApiFactory.EndUser);
        user.SetTestScopes(SubscriptionPolicies.AdminScope);

        var response = await user.PutAsJsonAsync("v1/plans", ToInput(catalog, "pro", p => p with { MonthlyPrice = 0.99m }), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(4.99m, (await GetPlansAsync(admin)).Plans.Single(p => p.Code == "pro").Price.Amount);
    }

    [Fact]
    public async Task SavePlans_ChangesPriceAndLimits_AndLogsTheChange()
    {
        using var admin = _factory.CreateAdminClient();
        admin.DefaultRequestHeaders.Add(ApiExtensions.ChangedByHeader, Uri.EscapeDataString("Rita Admin"));
        var catalog = await GetPlansAsync(admin);

        var response = await admin.PutAsJsonAsync("v1/plans", ToInput(catalog, "pro", p => p with
        {
            MonthlyPrice = 5.99m,
            Limits = new Dictionary<string, LimitInput>(p.Limits!) { [Limits.MembersMax] = new(4, false) },
        }), TestContext.Current.CancellationToken);

        var saved = await ReadAsync<PlanCatalogOutput>(response);
        Assert.Equal(2, saved.Version);
        Assert.Equal("Rita Admin", saved.UpdatedBy);
        var pro = saved.Plans.Single(p => p.Code == "pro");
        Assert.Equal(5.99m, pro.Price.Amount);
        Assert.Equal(new LimitOutput(4, false), pro.Limits[Limits.MembersMax]);

        var changes = await ReadAsync<List<PlanChangeOutput>>(await admin.GetAsync("v1/plans/changes", TestContext.Current.CancellationToken));
        var change = Assert.Single(changes);
        Assert.Equal("Rita Admin", change.ActorName);
        Assert.Contains("pro: members.max 3 → 4", change.Changes);
    }

    [Fact]
    public async Task SavePlans_WithAStaleVersion_IsRejected()
    {
        using var admin = _factory.CreateAdminClient();
        var loaded = await GetPlansAsync(admin);
        _ = await ReadAsync<PlanCatalogOutput>(await admin.PutAsJsonAsync("v1/plans",
            ToInput(loaded, "pro", p => p with { Name = "Pro (first)" }), TestContext.Current.CancellationToken));

        var second = await admin.PutAsJsonAsync("v1/plans", ToInput(loaded, "plus", p => p with { Name = "Plus (second)" }), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.Equal("Plus", (await GetPlansAsync(admin)).Plans.Single(p => p.Code == "plus").Name);
    }

    [Fact]
    public async Task SavePlans_ConcurrentSavesOfTheSameVersion_OnlyOneWins()
    {
        using var admin = _factory.CreateAdminClient();
        var loaded = await GetPlansAsync(admin);

        var responses = await Task.WhenAll(Enumerable.Range(1, 5).Select(i =>
            admin.PutAsJsonAsync("v1/plans", ToInput(loaded, "pro", p => p with { Name = $"Pro {i}" }))));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(2, (await GetPlansAsync(admin)).Version);
    }

    [Fact]
    public async Task SavePlans_DefaultPlanCannotBeDeactivatedOrPriced()
    {
        using var admin = _factory.CreateAdminClient();
        var catalog = await GetPlansAsync(admin);

        var response = await admin.PutAsJsonAsync("v1/plans",
            ToInput(catalog, "free", p => p with { IsActive = false, MonthlyPrice = 1m }), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SavePlans_PriceWithMoreThanTwoDecimals_IsRejected()
    {
        using var admin = _factory.CreateAdminClient();
        var catalog = await GetPlansAsync(admin);

        var response = await admin.PutAsJsonAsync("v1/plans", ToInput(catalog, "pro", p => p with { MonthlyPrice = 4.999m }), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task MyPlan_WithoutSubscription_IsTheDefaultPlan_AndUnlimitedIsNull()
    {
        using var admin = _factory.CreateAdminClient();
        using var user = _factory.CreateAuthenticatedClient(SubscriptionsApiFactory.EndUser);

        var free = await MyPlanAsync(user);
        Assert.Equal("free", free.Plan.Code);
        Assert.False(free.Features[Features.ReportsExport]);
        Assert.Equal(3, free.Limits[Limits.BudgetsMax]);

        _ = await ReadAsync<EntitlementsOutput>(await admin.PutAsJsonAsync(
            $"v1/subscriptions/users/{SubscriptionsApiFactory.EndUser.Id}", new GrantSubscriptionInput("plus", null), TestContext.Current.CancellationToken));

        var json = await (await user.GetAsync("v1/me/plan", TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(json);
        Assert.Equal(JsonValueKind.Null,
            document.RootElement.GetProperty("data").GetProperty("limits").GetProperty(Limits.MonthlyTransactionsMax).ValueKind);
    }

    [Fact]
    public async Task PlanChanges_ApplyWithoutANewToken()
    {
        using var admin = _factory.CreateAdminClient();
        using var user = _factory.CreateAuthenticatedClient(SubscriptionsApiFactory.EndUser);
        var path = $"v1/subscriptions/users/{SubscriptionsApiFactory.EndUser.Id}";

        _ = await ReadAsync<EntitlementsOutput>(await admin.PutAsJsonAsync(path, new GrantSubscriptionInput("pro", null), TestContext.Current.CancellationToken));
        var pro = await MyPlanAsync(user);

        _ = await ReadAsync<EntitlementsOutput>(await admin.DeleteAsync(path, TestContext.Current.CancellationToken));
        var afterCancel = await MyPlanAsync(user);

        Assert.Equal("pro", pro.Plan.Code);
        Assert.True(pro.Features[Features.ReportsExport]);
        Assert.Equal("free", afterCancel.Plan.Code);
        Assert.Equal("canceled", afterCancel.Subscription!.Status);
    }

    [Fact]
    public async Task Grant_OfTheDefaultOrAnUnknownPlan_IsRejected()
    {
        using var admin = _factory.CreateAdminClient();
        var path = $"v1/subscriptions/users/{Guid.NewGuid()}";

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(path, new GrantSubscriptionInput("free", null), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(path, new GrantSubscriptionInput("gold", null), TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Grant_ByAnEndUser_IsForbidden()
    {
        using var user = _factory.CreateAuthenticatedClient(SubscriptionsApiFactory.EndUser);
        user.SetTestScopes(SubscriptionPolicies.AdminScope);

        var response = await user.PutAsJsonAsync($"v1/subscriptions/users/{SubscriptionsApiFactory.EndUser.Id}",
            new GrantSubscriptionInput("plus", null), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ServiceEntitlements_RequireTheReadScope()
    {
        using var service = _factory.CreateAuthenticatedClient(SubscriptionsApiFactory.EndUser);
        var path = $"v1/entitlements/users/{Guid.NewGuid()}";

        Assert.Equal(HttpStatusCode.Forbidden, (await service.GetAsync(path, TestContext.Current.CancellationToken)).StatusCode);

        service.SetTestScopes(SubscriptionPolicies.ReadScope);
        Assert.Equal("free", (await ReadAsync<EntitlementsOutput>(await service.GetAsync(path, TestContext.Current.CancellationToken))).Plan.Code);
    }

    private static Task<PlanCatalogOutput> GetPlansAsync(HttpClient client) => GetAsync<PlanCatalogOutput>(client, "v1/plans");

    private static Task<EntitlementsOutput> MyPlanAsync(HttpClient client) => GetAsync<EntitlementsOutput>(client, "v1/me/plan");

    private static async Task<T> GetAsync<T>(HttpClient client, string path) where T : class => await ReadAsync<T>(await client.GetAsync(path));

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) where T : class
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<DefaultResponse<T>>(body, ComponentTestJson.Options)!.Data!;
    }

    /// <summary>The loaded catalog as a save request, with one plan changed.</summary>
    private static UpdatePlanCatalogInput ToInput(PlanCatalogOutput catalog, string code, Func<UpdatePlanInput, UpdatePlanInput> change)
        => new(catalog.Version, catalog.Plans.Select(p =>
        {
            var input = new UpdatePlanInput(p.Code, p.Name, p.IsActive, p.Price.Amount, p.Features,
                p.Limits.ToDictionary(l => l.Key, l => new LimitInput(l.Value.Value, l.Value.Unlimited)));
            return p.Code == code ? change(input) : input;
        }).ToList());
}
