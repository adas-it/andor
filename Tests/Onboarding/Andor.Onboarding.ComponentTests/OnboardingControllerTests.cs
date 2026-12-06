using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Infrastructure.Outbox;
using Andor.Onboarding.Contracts.Responses;
using Andor.Onboarding.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Andor.ComponentTests.Common;
using Andor.Onboarding.Contracts.Requests;
using Andor.Onboarding.Domain.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Onboarding.ComponentTests;

/// <summary>
/// Component tests for <see cref="Andor.Onboarding.RestApi.OnboardingController"/>: the one
/// public, unauthenticated controller in the system (pre-login signup flow).
/// </summary>
public sealed class OnboardingControllerTests : IClassFixture<OnboardingApiFactory>
{
    private readonly OnboardingApiFactory _factory;

    public OnboardingControllerTests(OnboardingApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task StartAsync_WithNewEmail_Succeeds()
    {
        using var client = _factory.CreateClient();

        var input = new StartSignupInput("Ada Lovelace", $"ada-{Guid.NewGuid():N}@example.com", "en");
        var response = await client.PostAsJsonAsync("v1/Onboarding/start", input, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task VerifyAsync_WithCorrectCode_Succeeds()
    {
        using var client = _factory.CreateClient();
        var email = $"grace-{Guid.NewGuid():N}@example.com";

        var startResponse = await client.PostAsJsonAsync("v1/Onboarding/start",
            new StartSignupInput("Grace Hopper", email, "en"), ComponentTestJson.Options, TestContext.Current.CancellationToken);
        startResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var code = await GetVerificationCodeAsync(email);

        var response = await client.PostAsJsonAsync("v1/Onboarding/verify",
            new VerifySignupInput(email, code, "en", new OptIn(true, true, true)),
            ComponentTestJson.Options, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<DefaultResponse<VerifySignupOutput>>(ComponentTestJson.Options, TestContext.Current.CancellationToken);
        var output = body!.Data!;
        output.UserId.Should().NotBeEmpty();
        output.PasswordSetupTicket.Should().MatchRegex("^[A-Za-z0-9_-]{43}$");
        output.ExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddMinutes(30), TimeSpan.FromMinutes(1));
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
    }

    [Fact]
    public async Task VerifyAsync_publishes_only_the_ticket_hash()
    {
        using var client = _factory.CreateClient();
        var email = $"mary-{Guid.NewGuid():N}@example.com";
        await client.PostAsJsonAsync("v1/Onboarding/start",
            new StartSignupInput("Mary Jackson", email, "en"), ComponentTestJson.Options, TestContext.Current.CancellationToken);
        var code = await GetVerificationCodeAsync(email);

        var response = await client.PostAsJsonAsync("v1/Onboarding/verify",
            new VerifySignupInput(email, code, "en", new OptIn(true, true, true)), ComponentTestJson.Options, TestContext.Current.CancellationToken);
        var output = (await response.Content.ReadFromJsonAsync<DefaultResponse<VerifySignupOutput>>(ComponentTestJson.Options, TestContext.Current.CancellationToken))!.Data!;

        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<OnboardingContext>();
        var outbox = await context.Set<OutboxMessage>().AsNoTracking()
            .Where(message => message.Content.Contains(output.UserId.ToString()))
            .ToListAsync(TestContext.Current.CancellationToken);
        var expectedHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(output.PasswordSetupTicket)));

        outbox.Should().ContainSingle();
        outbox[0].Content.Should().Contain(expectedHash);
        outbox[0].Content.Should().NotContain(output.PasswordSetupTicket);
        outbox[0].Content.Should().NotContain("\"PasswordHash\"");
    }

    [Fact]
    public async Task VerifyAsync_from_an_old_client_that_still_sends_a_password_is_rejected()
    {
        using var client = _factory.CreateClient();
        var email = $"dorothy-{Guid.NewGuid():N}@example.com";
        await client.PostAsJsonAsync("v1/Onboarding/start",
            new StartSignupInput("Dorothy Vaughan", email, "en"), ComponentTestJson.Options, TestContext.Current.CancellationToken);
        var code = await GetVerificationCodeAsync(email);

        var response = await client.PostAsJsonAsync("v1/Onboarding/verify", new
        {
            email,
            code,
            password = "S3curePassword!",
            preferredLanguage = "en",
            optIn = new { marketing = true, termsAndConditions = true, privacyPolicy = true },
        }, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task VerifyAsync_WithWrongCode_ReturnsBadRequest()
    {
        using var client = _factory.CreateClient();
        var email = $"katherine-{Guid.NewGuid():N}@example.com";

        await client.PostAsJsonAsync("v1/Onboarding/start",
            new StartSignupInput("Katherine Johnson", email, "en"), ComponentTestJson.Options, TestContext.Current.CancellationToken);

        var response = await client.PostAsJsonAsync("v1/Onboarding/verify",
            new VerifySignupInput(email, "0000000000", "en", new OptIn(true, true, true)),
            ComponentTestJson.Options, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task VerifyAsync_ForUnknownEmail_ReturnsBadRequest()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync("v1/Onboarding/verify",
            new VerifySignupInput($"missing-{Guid.NewGuid():N}@example.com", "0000000000",
                "en", new OptIn(true, true, true)),
            ComponentTestJson.Options, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task StartAsync_ForAPendingEmail_RestartsItWithAFreshCode()
    {
        using var client = _factory.CreateClient();
        var email = $"hedy-{Guid.NewGuid():N}@example.com";
        await client.PostAsJsonAsync("v1/Onboarding/start",
            new StartSignupInput("Hedy Lamarr", email, "en"), ComponentTestJson.Options, TestContext.Current.CancellationToken);

        var restart = await client.PostAsJsonAsync("v1/Onboarding/start",
            new StartSignupInput("Hedy K. Lamarr", email, "br"), ComponentTestJson.Options, TestContext.Current.CancellationToken);

        restart.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<ICommandsSignupRequestRepository>();
        var stored = await repository.GetByEmailAsync(email, TestContext.Current.CancellationToken);
        stored!.PreferredLanguage.Should().Be("br");
        stored.Name.Value.Should().Be("Hedy K. Lamarr");
    }

    [Fact]
    public async Task StartAsync_ForAVerifiedEmail_StartsANewSignup()
    {
        using var client = _factory.CreateClient();
        var email = $"radia-{Guid.NewGuid():N}@example.com";
        await client.PostAsJsonAsync("v1/Onboarding/start",
            new StartSignupInput("Radia Perlman", email, "en"), ComponentTestJson.Options, TestContext.Current.CancellationToken);
        var code = await GetVerificationCodeAsync(email);
        (await client.PostAsJsonAsync("v1/Onboarding/verify",
            new VerifySignupInput(email, code, "en", new OptIn(true, true, true)),
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var again = await client.PostAsJsonAsync("v1/Onboarding/start",
            new StartSignupInput("Radia Perlman", email, "en"), ComponentTestJson.Options, TestContext.Current.CancellationToken);

        again.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task VerifyAsync_ForAnAlreadyVerifiedSignup_ReturnsBadRequest()
    {
        using var client = _factory.CreateClient();
        var email = $"anita-{Guid.NewGuid():N}@example.com";
        await client.PostAsJsonAsync("v1/Onboarding/start",
            new StartSignupInput("Anita Borg", email, "en"), ComponentTestJson.Options, TestContext.Current.CancellationToken);
        var code = await GetVerificationCodeAsync(email);
        var input = new VerifySignupInput(email, code, "en", new OptIn(true, true, true));
        (await client.PostAsJsonAsync("v1/Onboarding/verify", input, ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .EnsureSuccessStatusCode();

        var second = await client.PostAsJsonAsync("v1/Onboarding/verify", input, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        second.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetCurrenciesAsync_ListsTheSupportedCurrencies()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("v1/Onboarding/currency", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("BRL");
    }

    private async Task<string> GetVerificationCodeAsync(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<ICommandsSignupRequestRepository>();
        var signupRequest = await repository.GetByEmailAsync(email, CancellationToken.None);
        return signupRequest!.VerificationCode;
    }
}
