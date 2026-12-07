using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Contracts.Accounts.Requests;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.ComponentTests.Common;
using FluentAssertions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>#293: the account chooses the order of its categories and subcategories.</summary>
public sealed class ClassificationOrderTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<List<Guid>> IdsAsync(HttpClient client, Guid accountId, string route)
    {
        var body = await client.GetStringAsync($"v1/account/{accountId}/{route}?per_page=100", Ct);
        return JsonDocument.Parse(body).RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
            .Select(x => x.GetProperty("id").GetGuid()).ToList();
    }

    private static Task<HttpResponseMessage> OrderAsync(HttpClient client, Guid accountId, string route, params Guid[] ids)
        => client.PutAsJsonAsync($"v1/account/{accountId}/{route}/order", new ClassificationOrderInput(ids),
            ComponentTestJson.Options, Ct);

    [Theory]
    [InlineData("category")]
    [InlineData("sub-category")]
    public async Task TheListedOnesSwapPlaces(string route)
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var (viewer, _) = await new AccountsTestApi(_factory).AddMemberAsync(owner, accountId, PermissionType.Viewer);
        var parent = await CreateCategoryAsync(owner, accountId, "Home");
        await CreateCategoryAsync(owner, accountId, "Car");
        await CreateCategoryAsync(owner, accountId, "Food");
        foreach (var name in new[] { "Rent", "Water", "Power" })
        {
            await CreateSubCategoryAsync(owner, accountId, parent.Id, name);
        }

        var before = await IdsAsync(owner, accountId, route);
        before.Count.Should().BeGreaterThan(2);

        (await OrderAsync(owner, accountId, route, before[2], before[0])).StatusCode.Should().Be(HttpStatusCode.OK);

        var expected = before.ToList();
        (expected[0], expected[2]) = (before[2], before[0]);
        (await IdsAsync(owner, accountId, route)).Should().Equal(expected);
        (await OrderAsync(viewer, accountId, route, before[0])).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await OrderAsync(owner, accountId, route, Guid.NewGuid())).StatusCode.Should().NotBe(HttpStatusCode.OK);
    }
}
