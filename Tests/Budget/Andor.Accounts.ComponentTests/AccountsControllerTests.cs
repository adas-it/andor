using System.Net;
using System.Net.Http.Json;
using Andor.Accounts.Contracts;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Domain.Currencies.Repositories;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// Component tests for <see cref="Andor.Accounts.RestApi.AccountController"/>. The BRL currency
/// used below is seeded for real by the module's own Program.cs (SeedDefaultCurrencyAsync) as
/// part of building the test host, against the same InMemory database the test hits.
/// </summary>
public sealed class AccountsControllerTests : IClassFixture<AccountsApiFactory>
{
    private readonly AccountsApiFactory _factory;

    public AccountsControllerTests(AccountsApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task CreateAsync_ReturnsCreatedAccount()
    {
        var currencyId = await GetSeededBrlCurrencyIdAsync();
        using var client = _factory.CreateAuthenticatedClient();

        var input = new AccountInput("My Account", currencyId.ToString());
        var response = await client.PostAsJsonAsync("v1/Account", input, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        _ = response.StatusCode.Should().Be(HttpStatusCode.OK);

        var body = await response.Content.ReadFromJsonAsync<DefaultResponse<AccountOutput>>(ComponentTestJson.Options, TestContext.Current.CancellationToken);
        _ = body!.Errors.Should().BeEmpty();
        _ = body.Data.Should().NotBeNull();
        _ = body.Data!.Name.Should().Be("My Account");
    }

    [Fact]
    public async Task CreateAsync_WithUnknownCurrency_ReturnsBadRequest()
    {
        using var client = _factory.CreateAuthenticatedClient();

        var input = new AccountInput("My Account", Guid.NewGuid().ToString());
        var response = await client.PostAsJsonAsync("v1/Account", input, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        _ = response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CreateAsync_WithoutAuthentication_ReturnsUnauthorized()
    {
        using var client = _factory.CreateClient();
        client.SetAnonymous();

        var input = new AccountInput("My Account", Guid.NewGuid().ToString());
        var response = await client.PostAsJsonAsync("v1/Account", input, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        _ = response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SetStartMonth_PersistsAndIsReturnedByGetById()
    {
        var currencyId = await GetSeededBrlCurrencyIdAsync();
        using var client = _factory.CreateAuthenticatedClient();
        var created = await (await client.PostAsJsonAsync("v1/Account",
                new AccountInput("Start Month Account", currencyId.ToString()), ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .Content.ReadFromJsonAsync<DefaultResponse<AccountOutput>>(ComponentTestJson.Options, TestContext.Current.CancellationToken);
        var year = DateTime.UtcNow.Year;

        var response = await client.PutAsJsonAsync($"v1/account/{created!.Data!.Id}/start-month",
            new Andor.Accounts.Contracts.Accounts.Requests.AccountStartMonthInput(year, 4), ComponentTestJson.Options, TestContext.Current.CancellationToken);

        _ = response.StatusCode.Should().Be(HttpStatusCode.OK);
        var fetched = await client.GetFromJsonAsync<DefaultResponse<AccountOutput>>(
            $"v1/Account/{created.Data.Id}", ComponentTestJson.Options, TestContext.Current.CancellationToken);
        _ = fetched!.Data!.StartMonth.Should().Be(new AccountStartMonthOutput(year, 4));
    }

    [Fact]
    public async Task SetStartMonth_WithInvalidMonth_ReturnsBadRequest()
    {
        var currencyId = await GetSeededBrlCurrencyIdAsync();
        using var client = _factory.CreateAuthenticatedClient();
        var created = await (await client.PostAsJsonAsync("v1/Account",
                new AccountInput("Bad Start Month", currencyId.ToString()), ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .Content.ReadFromJsonAsync<DefaultResponse<AccountOutput>>(ComponentTestJson.Options, TestContext.Current.CancellationToken);

        var response = await client.PutAsJsonAsync($"v1/account/{created!.Data!.Id}/start-month",
            new Andor.Accounts.Contracts.Accounts.Requests.AccountStartMonthInput(DateTime.UtcNow.Year, 13),
            ComponentTestJson.Options, TestContext.Current.CancellationToken);

        _ = response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsCreatedAccount()
    {
        var currencyId = await GetSeededBrlCurrencyIdAsync();
        using var client = _factory.CreateAuthenticatedClient();

        var createResponse = await client.PostAsJsonAsync("v1/Account",
            new AccountInput("Lookup Account", currencyId.ToString()), ComponentTestJson.Options, TestContext.Current.CancellationToken);
        var created = await createResponse.Content.ReadFromJsonAsync<DefaultResponse<AccountOutput>>(ComponentTestJson.Options, TestContext.Current.CancellationToken);

        var response = await client.GetAsync($"v1/Account/{created!.Data!.Id}", TestContext.Current.CancellationToken);

        _ = response.StatusCode.Should().Be(HttpStatusCode.OK);

        var body = await response.Content.ReadFromJsonAsync<DefaultResponse<AccountOutput>>(ComponentTestJson.Options, TestContext.Current.CancellationToken);
        _ = body!.Data!.Id.Should().Be(created.Data!.Id);
    }

    [Fact]
    public async Task GetByIdAsync_WhenMissing_ReturnsNotFound()
    {
        using var client = _factory.CreateAuthenticatedClient();

        var response = await client.GetAsync($"v1/Account/{Guid.NewGuid()}", TestContext.Current.CancellationToken);

        _ = response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Currencies_AreTheOnesInTheDatabase_SoUpdateDetailsAcceptsThem()
    {
        var currencyId = await GetSeededBrlCurrencyIdAsync();
        using var client = _factory.CreateAuthenticatedClient();
        var created = await (await client.PostAsJsonAsync("v1/Account",
                new AccountInput("Currency Account", currencyId.ToString()), ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .Content.ReadFromJsonAsync<DefaultResponse<AccountOutput>>(ComponentTestJson.Options, TestContext.Current.CancellationToken);

        var currencies = await client.GetFromJsonAsync<DefaultResponse<List<CurrencyOutput>>>(
            "v1/account/currency", ComponentTestJson.Options, TestContext.Current.CancellationToken);
        var brl = currencies!.Data!.Single(c => c.Iso == "BRL");
        var update = await client.PutAsJsonAsync($"v1/account/{created!.Data!.Id}/update-details",
            new Andor.Accounts.Contracts.Accounts.Requests.AccountDetails("Renamed", "Renamed", brl.Id), ComponentTestJson.Options, TestContext.Current.CancellationToken);

        _ = brl.Id.Should().Be(currencyId.ToString());
        _ = brl.Symbol.Should().Be("R$");
        _ = update.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task<Guid> GetSeededBrlCurrencyIdAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<ICommandsCurrencyRepository>();
        var currency = await repository.GetByIsoAsync("BRL", CancellationToken.None);
        return currency!.Id;
    }
}
