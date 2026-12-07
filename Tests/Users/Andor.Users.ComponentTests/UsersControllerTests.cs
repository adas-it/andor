using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Shared.Lookups;
using Andor.Users.Contracts.Requests;
using Andor.Users.Contracts.Responses;
using Andor.Users.Domain.Users;
using Andor.Users.Domain.Users.Repositories;
using Andor.Users.Domain.Users.ValueObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Users.ComponentTests;

/// <summary>The users endpoints, through the real host with an in-memory database and the test authentication.</summary>
public sealed class UsersControllerTests : IClassFixture<UsersApiFactory>
{
    private readonly UsersApiFactory _factory;

    public UsersControllerTests(UsersApiFactory factory) => _factory = factory;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<Guid> SeedUserAsync(string firstName = "Ana", string lastName = "Silva")
    {
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<ICommandsUserRepository>();
        var validator = scope.ServiceProvider.GetRequiredService<IUserValidator>();
        var id = UserId.New();

        var (result, user) = await User.NewAsync(
            id,
            new Email($"{id.Value:N}@familybudget.test"),
            firstName,
            lastName,
            Currency.GetAll()[0].Id,
            Language.GetAll()[0].Id,
            false,
            true,
            true,
            validator,
            Ct);

        result.IsSuccess.Should().BeTrue();
        await repository.PersistAsync(user!, Ct);
        return id.Value;
    }

    private static HttpClient As(HttpClient client, Guid userId)
    {
        client.SetTestUser(new TestUser(userId, "User"));
        return client;
    }

    [Fact]
    public async Task GetById_ReturnsThePreferencesOfTheUser()
    {
        var id = await SeedUserAsync();
        var client = As(_factory.CreateClient(), id);

        var response = await client.GetAsync($"/v1/users/{id}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<DefaultResponse<UserPreferencesOutput>>(ComponentTestJson.Options, Ct);
        body!.Data!.Id.Should().Be(id);
        body.Data.FirstName.Should().Be("Ana");
        body.Data.LastName.Should().Be("Silva");
        body.Data.PreferredCurrencyId.Should().Be(Currency.GetAll()[0].Id);
    }

    [Fact]
    public async Task GetById_WithoutAnyCredentials_IsUnauthorized()
    {
        var client = _factory.CreateClient();
        client.SetAnonymous();

        var response = await client.GetAsync($"/v1/users/{Guid.NewGuid()}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetById_ForAnUnknownUser_HasNoContent()
    {
        var client = _factory.CreateAuthenticatedClient();

        var response = await client.GetAsync($"/v1/users/{Guid.NewGuid()}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task GetById_OfSomeoneElse_ReturnsNothing()
    {
        var id = await SeedUserAsync();
        var client = As(_factory.CreateClient(), await SeedUserAsync("Bruno", "Costa"));

        var response = await client.GetAsync($"/v1/users/{id}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Update_SavesThePhoneAndTheBirthday_AndClearsThem()
    {
        var id = await SeedUserAsync();
        var client = As(_factory.CreateClient(), id);
        var birthday = new DateOnly(1990, 5, 17);

        await client.PutAsJsonAsync("/v1/users",
            new UpdateUserInput("Carla", "Dias", null, null, " +351 912 345 678 ", birthday), Ct);
        var saved = await client.GetFromJsonAsync<DefaultResponse<UserPreferencesOutput>>($"/v1/users/{id}",
            ComponentTestJson.Options, Ct);
        await client.PutAsJsonAsync("/v1/users", new UpdateUserInput("Carla", "Dias", null, null, "", null), Ct);
        var cleared = await client.GetFromJsonAsync<DefaultResponse<UserPreferencesOutput>>($"/v1/users/{id}",
            ComponentTestJson.Options, Ct);

        saved!.Data!.Phone.Should().Be("+351 912 345 678");
        saved.Data.Birthday.Should().Be(birthday);
        cleared!.Data!.Phone.Should().BeNull();
        cleared.Data.Birthday.Should().BeNull();
    }

    [Theory]
    [InlineData("call me", "1990-05-17")]
    [InlineData("912345678", "1850-01-01")]
    [InlineData("912345678", "2999-01-01")]
    public async Task Update_WithAnInvalidPhoneOrBirthday_IsABadRequest(string phone, string birthday)
    {
        var client = As(_factory.CreateClient(), await SeedUserAsync());

        var response = await client.PutAsJsonAsync("/v1/users",
            new UpdateUserInput("Carla", "Dias", null, null, phone, DateOnly.Parse(birthday, CultureInfo.InvariantCulture)), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetPublicData_ReturnsOnlyTheNameAndAvatar()
    {
        var id = await SeedUserAsync("Bruno", "Costa");
        var client = _factory.CreateAuthenticatedClient();

        var response = await client.GetAsync($"/v1/users/{id}/public-data", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<DefaultResponse<UserPublicData>>(ComponentTestJson.Options, Ct);
        body!.Data!.Id.Should().Be(id);
        body.Data.FirstName.Should().Be("Bruno");
    }

    [Fact]
    public async Task GetCurrency_ListsTheSupportedCurrencies()
    {
        var client = _factory.CreateAuthenticatedClient();

        var response = await client.GetAsync("/v1/users/currency", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<DefaultResponse<List<CurrencyOutput>>>(ComponentTestJson.Options, Ct);
        body!.Data!.Select(c => c.Id).Should().BeEquivalentTo(Currency.GetAll().Select(c => c.Id.ToString()));
        body.Data!.Select(c => c.Iso).Should().BeEquivalentTo("USD", "BRL", "EUR");
    }

    [Fact]
    public async Task GetLanguage_ListsTheSupportedLanguages()
    {
        var client = _factory.CreateAuthenticatedClient();

        var response = await client.GetAsync("/v1/users/language", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<DefaultResponse<List<LanguageOutput>>>(ComponentTestJson.Options, Ct);
        body!.Data!.Select(l => l.Id).Should().BeEquivalentTo(Language.GetAll().Select(l => l.Id.ToString()));
    }

    [Fact]
    public async Task Update_ChangesTheProfileOfTheSignedInUser()
    {
        var id = await SeedUserAsync();
        var client = As(_factory.CreateClient(), id);
        var currency = Currency.GetAll()[1].Id;

        var response = await client.PutAsJsonAsync("/v1/users", new UpdateUserInput("Carla", "Dias", currency, null), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<DefaultResponse<UserPreferencesOutput>>(ComponentTestJson.Options, Ct);
        body!.Data!.FirstName.Should().Be("Carla");
        body.Data.PreferredCurrencyId.Should().Be(currency);

        var reread = await client.GetFromJsonAsync<DefaultResponse<UserPreferencesOutput>>($"/v1/users/{id}", ComponentTestJson.Options, Ct);
        reread!.Data!.LastName.Should().Be("Dias");
    }

    [Fact]
    public async Task Update_WithABlankName_IsABadRequest()
    {
        var id = await SeedUserAsync();
        var client = As(_factory.CreateClient(), id);

        var response = await client.PutAsJsonAsync("/v1/users", new UpdateUserInput("", "Dias", null, null), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Update_ForAUserThatDoesNotExist_HasNoContent()
    {
        var client = As(_factory.CreateClient(), Guid.NewGuid());

        var response = await client.PutAsJsonAsync("/v1/users", new UpdateUserInput("Carla", "Dias", null, null), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }
}
