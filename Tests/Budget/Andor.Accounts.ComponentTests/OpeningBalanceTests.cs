using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Contracts.Accounts.Requests;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.ComponentTests.Common;
using FluentAssertions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>#88: the dashboard balance starts from the account's opening balance.</summary>
public sealed class OpeningBalanceTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> SetAsync(HttpClient client, Guid accountId, decimal value)
        => client.PutAsJsonAsync($"v1/account/{accountId}/opening-balance", new AccountOpeningBalanceInput(value),
            ComponentTestJson.Options, Ct);

    [Fact]
    public async Task TheOwnerSetsIt_AndTheAccountShowsIt()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var (viewer, _) = await new AccountsTestApi(_factory).AddMemberAsync(owner, accountId, PermissionType.Viewer);

        (await SetAsync(owner, accountId, -150.255m)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SetAsync(viewer, accountId, 10)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SetAsync(owner, accountId, 10_000_000_000_000m)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var body = await owner.GetStringAsync($"v1/account/{accountId}", Ct);
        JsonDocument.Parse(body).RootElement.GetProperty("data").GetProperty("openingBalance").GetDecimal().Should().Be(-150.26m);
    }
}
