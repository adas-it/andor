using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Andor.Subscriptions.Contracts.Requests;
using Andor.Subscriptions.Contracts.Responses;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>Linking a Stripe price to a plan is checked against Stripe, so it cannot be done without provider credentials.</summary>
public sealed class BillingPriceLinkingTests : IAsyncLifetime
{
    private readonly SubscriptionsApiFactory _factory = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task LinkingAPrice_WithoutProviderCredentials_IsRefusedAndLinksNothing()
    {
        _factory.Payments.IsConfigured = false;
        using var admin = _factory.CreateAdminClient();
        var catalog = await ReadAsync<PlanCatalogOutput>(await admin.GetAsync("v1/plans", TestContext.Current.CancellationToken));
        var input = new UpdatePlanCatalogInput(catalog.Version, catalog.Plans.Where(p => p.Code == "pro").Select(p =>
            new UpdatePlanInput(p.Code, p.Name, p.IsActive, p.Price.Amount, p.Features,
                p.Limits.ToDictionary(l => l.Key, l => new LimitInput(l.Value.Value, l.Value.Unlimited)), "price_pro_499")).ToList());

        var response = await admin.PutAsJsonAsync("v1/plans", input, TestContext.Current.CancellationToken);
        var after = await ReadAsync<PlanCatalogOutput>(await admin.GetAsync("v1/plans", TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("15111", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(catalog.Version, after.Version);
        Assert.Null(after.Plans.Single(p => p.Code == "pro").ProviderPriceId);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) where T : class
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<DefaultResponse<T>>(body, ComponentTestJson.Options)?.Data
               ?? throw new InvalidOperationException("The response has no data.");
    }
}
