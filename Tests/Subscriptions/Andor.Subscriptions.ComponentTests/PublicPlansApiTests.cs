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

/// <summary>Plans of the public pricing page: anonymous, cacheable, active plans only, no administrator data.</summary>
public sealed class PublicPlansApiTests : IAsyncLifetime
{
    private const string Path = "v1/plans/public";

    private readonly SubscriptionsApiFactory _factory = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task PublicPlans_AreAvailableAnonymously_InDisplayOrder()
    {
        using var client = AnonymousClient();

        var plans = await ReadAsync<List<PublicPlanOutput>>(await client.GetAsync(Path, TestContext.Current.CancellationToken));

        Assert.Equal(["free", "pro", "plus"], plans.Select(p => p.Code));
        var free = plans.Single(p => p.Code == "free");
        Assert.True(free.IsDefault);
        Assert.False(free.IsPurchasable);
        Assert.Equal(0m, free.Price.Amount);
        Assert.Equal("EUR", free.Price.Currency);
        Assert.Equal("month", free.Price.Interval);

        var pro = plans.Single(p => p.Code == "pro");
        Assert.Equal(4.99m, pro.Price.Amount);
        Assert.Equal(3, pro.Limits[Limits.MembersMax]);
        Assert.True(pro.Features[Features.ReportsExport]);
    }

    [Fact]
    public async Task PublicPlans_UnlimitedLimitsAreNull()
    {
        using var client = AnonymousClient();

        var plans = await ReadAsync<List<PublicPlanOutput>>(await client.GetAsync(Path, TestContext.Current.CancellationToken));

        Assert.Null(plans.Single(p => p.Code == "plus").Limits[Limits.MonthlyTransactionsMax]);
    }

    [Fact]
    public async Task PublicPlans_DoNotExposeAdministratorData()
    {
        using var client = AnonymousClient();

        var body = await (await client.GetAsync(Path, TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.DoesNotContain("providerPriceId", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("runningSubscriptions", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("isActive", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PublicPlans_AreCacheable()
    {
        using var client = AnonymousClient();

        var response = await client.GetAsync(Path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(PublicPlansController.CacheControl, response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task PublicPlans_HideInactivePlans()
    {
        using var admin = _factory.CreateAdminClient();
        var catalog = await ReadAsync<PlanCatalogOutput>(await admin.GetAsync("v1/plans", TestContext.Current.CancellationToken));
        var input = new UpdatePlanCatalogInput(catalog.Version, catalog.Plans.Select(p =>
            new UpdatePlanInput(p.Code, p.Name, p.Code != "plus" && p.IsActive, p.Price.Amount, p.Features,
                p.Limits.ToDictionary(l => l.Key, l => new LimitInput(l.Value.Value, l.Value.Unlimited)))).ToList());
        _ = await ReadAsync<PlanCatalogOutput>(await admin.PutAsJsonAsync("v1/plans", input, TestContext.Current.CancellationToken));

        using var client = AnonymousClient();
        var plans = await ReadAsync<List<PublicPlanOutput>>(await client.GetAsync(Path, TestContext.Current.CancellationToken));

        Assert.Equal(["free", "pro"], plans.Select(p => p.Code));
    }

    private HttpClient AnonymousClient()
    {
        var client = _factory.CreateClient();
        client.SetAnonymous();
        return client;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) where T : class
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<DefaultResponse<T>>(body, ComponentTestJson.Options)!.Data!;
    }
}
