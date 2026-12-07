using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.ComponentTests.Common;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Infrastructure.Outbox;
using Andor.Onboarding.Application.Interfaces;
using Andor.Onboarding.Contracts.Requests;
using Andor.Onboarding.Contracts.Responses;
using Andor.Onboarding.Domain;
using Andor.Onboarding.Domain.Repositories;
using Andor.Onboarding.Infrastructure.Context;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Andor.Onboarding.ComponentTests;

/// <summary>Accounts' answers per token, set by the tests.</summary>
public sealed class FakeInviteLinks : IInviteLinkClient
{
    public ConcurrentDictionary<string, InviteLink> Links { get; } = new();

    public ConcurrentBag<string> Asked { get; } = [];

    public Task<InviteLink> CheckAsync(string token, CancellationToken cancellationToken)
    {
        Asked.Add(token);
        return Task.FromResult(Links.GetValueOrDefault(token) ?? InviteLink.Of(InviteLinkStatus.Invalid));
    }
}

/// <summary>
/// The Onboarding host with Accounts replaced by <see cref="FakeInviteLinks"/>. Test support is on (the per-IP window is
/// lifted, as in the e2e runs) unless <see cref="LimitRate"/> is set.
/// </summary>
public sealed class InviteSignupApiFactory : ComponentTestWebApplicationFactory<Program, OnboardingContext>
{
    public FakeInviteLinks Links { get; } = new();

    public bool LimitRate { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting(TestSupportAttribute.SettingKey, LimitRate ? "false" : "true");
    }

    protected override void ConfigureAdditionalTestServices(IServiceCollection services)
    {
        services.RemoveAll<IInviteLinkClient>();
        services.AddSingleton<IInviteLinkClient>(Links);
    }
}

/// <summary>Epic #278: <c>POST v1/onboarding/from-invite</c>.</summary>
public sealed class InviteSignupTests(InviteSignupApiFactory factory) : IClassFixture<InviteSignupApiFactory>
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private (string Token, Guid InviteId, string Email) Invite(InviteLinkStatus status = InviteLinkStatus.Valid, bool withEmail = true)
    {
        var token = $"tok-{Guid.NewGuid():N}";
        var inviteId = Guid.NewGuid();
        var email = $"guest-{Guid.NewGuid():N}@example.com";
        factory.Links.Links[token] = new InviteLink(status, inviteId, Guid.NewGuid(), withEmail ? email : null);
        return (token, inviteId, email);
    }

    private async Task<HttpResponseMessage> SignupAsync(object input)
    {
        using var client = factory.CreateClient();
        return await client.PostAsJsonAsync("v1/Onboarding/from-invite", input, ComponentTestJson.Options, Ct);
    }

    private static async Task<int> ErrorCodeAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var code = body.RootElement.GetProperty("errors").EnumerateArray().First().GetProperty("code");
        return code.ValueKind == JsonValueKind.Number ? code.GetInt32() : code.GetProperty("value").GetInt32();
    }

    [Fact]
    public async Task FromInvite_CreatesAVerifiedSignupOfTheInvitedEmail_AndAnswersThePasswordTicket()
    {
        var (token, inviteId, email) = Invite();

        var response = await SignupAsync(new InviteSignupInput(token, "Bia Souza", "br", new OptIn(false, true, true)));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var output = (await response.Content.ReadFromJsonAsync<DefaultResponse<VerifySignupOutput>>(ComponentTestJson.Options, Ct))!.Data!;
        output.UserId.Should().NotBeEmpty();
        output.PasswordSetupTicket.Should().MatchRegex("^[A-Za-z0-9_-]{43}$");
        output.ExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddMinutes(30), TimeSpan.FromMinutes(1));

        using var scope = factory.Services.CreateScope();
        var stored = await scope.ServiceProvider.GetRequiredService<ICommandsSignupRequestRepository>().GetByEmailAsync(email, Ct);
        stored!.IsVerified.Should().BeTrue();
        stored.Origin.Should().Be(SignupRequest.OriginInvite);
        stored.InviteId.Should().Be(inviteId);
        stored.Name.Value.Should().Be("Bia Souza");

        var outbox = await scope.ServiceProvider.GetRequiredService<OnboardingContext>().Set<OutboxMessage>().AsNoTracking()
            .Where(m => m.Content.Contains(output.UserId.ToString())).ToListAsync(Ct);
        var verified = outbox.Should().ContainSingle().Subject;
        verified.Content.Should().Contain(inviteId.ToString()).And.Contain("\"SkipPersonalAccount\":true")
            .And.NotContain(output.PasswordSetupTicket).And.NotContain(token);
    }

    [Fact]
    public async Task FromInvite_WithoutTheMarketingOptIn_Succeeds()
    {
        var (token, _, _) = Invite();

        var response = await SignupAsync(new { token, name = "Bia", preferredLanguage = "en", optIn = new { termsAndConditions = true, privacyPolicy = true } });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(InviteLinkStatus.Invalid, 13004)]
    [InlineData(InviteLinkStatus.Expired, 13005)]
    [InlineData(InviteLinkStatus.Used, 13006)]
    [InlineData(InviteLinkStatus.Unavailable, 13008)]
    public async Task FromInvite_WhenAccountsRefusesTheToken_AnswersItsCode(InviteLinkStatus status, int code)
    {
        var (token, _, email) = Invite(status);

        var response = await SignupAsync(new InviteSignupInput(token, "Bia", "en", new OptIn(false, true, true)));

        (await ErrorCodeAsync(response)).Should().Be(code);
        using var scope = factory.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ICommandsSignupRequestRepository>().GetByEmailAsync(email, Ct)).Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task FromInvite_WithoutAToken_Answers13004_WithoutAskingAccounts(string? token)
    {
        var asked = factory.Links.Asked.Count;

        var response = await SignupAsync(new InviteSignupInput(token, "Bia", "en", new OptIn(false, true, true)));

        (await ErrorCodeAsync(response)).Should().Be(13004);
        factory.Links.Asked.Count.Should().Be(asked);
    }

    [Fact]
    public async Task FromInvite_OfAnInviteToAnExistingUser_Answers13007()
    {
        var (token, _, _) = Invite(withEmail: false);

        (await ErrorCodeAsync(await SignupAsync(new InviteSignupInput(token, "Bia", "en", new OptIn(false, true, true))))).Should().Be(13007);
    }

    [Fact]
    public async Task FromInvite_ForAnEmailThatAlreadySignedUp_Answers13007()
    {
        var (token, _, email) = Invite();
        using var client = factory.CreateClient();
        await client.PostAsJsonAsync("v1/Onboarding/start", new StartSignupInput("Bia", email, "en"), ComponentTestJson.Options, Ct);
        string code;
        using (var scope = factory.Services.CreateScope())
        {
            code = (await scope.ServiceProvider.GetRequiredService<ICommandsSignupRequestRepository>().GetByEmailAsync(email, Ct))!
                .VerificationCode;
        }

        (await client.PostAsJsonAsync("v1/Onboarding/verify", new VerifySignupInput(email, code, "en", new OptIn(true, true, true)),
            ComponentTestJson.Options, Ct)).EnsureSuccessStatusCode();

        (await ErrorCodeAsync(await SignupAsync(new InviteSignupInput(token, "Bia", "en", new OptIn(false, true, true))))).Should().Be(13007);
    }

    [Fact]
    public async Task FromInvite_Twice_TheSecondIs13007()
    {
        var (token, _, _) = Invite();
        (await SignupAsync(new InviteSignupInput(token, "Bia", "en", new OptIn(false, true, true)))).StatusCode.Should().Be(HttpStatusCode.OK);

        (await ErrorCodeAsync(await SignupAsync(new InviteSignupInput(token, "Bia", "en", new OptIn(false, true, true))))).Should().Be(13007);
    }

    [Fact]
    public async Task FromInvite_CompletesAPendingSignupOfTheSameEmail()
    {
        var (token, inviteId, email) = Invite();
        using var client = factory.CreateClient();
        await client.PostAsJsonAsync("v1/Onboarding/start", new StartSignupInput("Bia", email, "en"), ComponentTestJson.Options, Ct);
        Guid pendingId;
        using (var scope = factory.Services.CreateScope())
        {
            pendingId = (await scope.ServiceProvider.GetRequiredService<ICommandsSignupRequestRepository>().GetByEmailAsync(email, Ct))!.Id;
        }

        var response = await SignupAsync(new InviteSignupInput(token, "Bia Souza", "es", new OptIn(false, true, true)));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var after = factory.Services.CreateScope();
        var stored = await after.ServiceProvider.GetRequiredService<OnboardingContext>().Set<SignupRequest>().AsNoTracking()
            .Where(x => x.Email == email).ToListAsync(Ct);
        var single = stored.Should().ContainSingle().Subject;
        single.Id.Value.Should().Be(pendingId);
        single.IsVerified.Should().BeTrue();
        single.InviteId.Should().Be(inviteId);
        single.PreferredLanguage.Should().Be("es");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("Al")]
    public async Task FromInvite_WithoutAValidName_Answers13009(string? name)
    {
        var (token, _, email) = Invite();

        var response = await SignupAsync(new InviteSignupInput(token, name, "en", new OptIn(false, true, true)));

        (await ErrorCodeAsync(response)).Should().Be(13009);
        using var scope = factory.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ICommandsSignupRequestRepository>().HasVerifiedAsync(email, Ct)).Should().BeFalse();
    }

    public static TheoryData<OptIn?> MissingConsents => new()
    {
        null,
        new OptIn(true, false, true),
        new OptIn(true, true, false),
        new OptIn(false, false, false),
    };

    [Theory]
    [MemberData(nameof(MissingConsents))]
    public async Task FromInvite_WithoutTermsAndPrivacy_Answers13010(OptIn? optIn)
    {
        var (token, _, email) = Invite();

        var response = await SignupAsync(new InviteSignupInput(token, "Bia Souza", "en", optIn));

        (await ErrorCodeAsync(response)).Should().Be(13010);
        using var scope = factory.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ICommandsSignupRequestRepository>().HasVerifiedAsync(email, Ct)).Should().BeFalse();
    }
}

/// <summary>The sign-up from an invite is limited per client IP: its own host, so the other tests keep their window.</summary>
public sealed class InviteSignupRateLimitTests : IDisposable
{
    private readonly InviteSignupApiFactory _factory = new() { LimitRate = true };

    [Fact]
    public async Task FromInvite_BeyondTheLimit_Answers429()
    {
        using var client = _factory.CreateClient();
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i <= Andor.Onboarding.RestApi.SignupRateLimits.PermitLimit; i++)
        {
            var response = await client.PostAsJsonAsync("v1/Onboarding/from-invite", new InviteSignupInput("unknown", "Bia", "en", new OptIn(false, true, true)),
                ComponentTestJson.Options, CancellationToken.None);
            statuses.Add(response.StatusCode);
        }

        statuses.Take(Andor.Onboarding.RestApi.SignupRateLimits.PermitLimit).Should().AllSatisfy(s => s.Should().Be(HttpStatusCode.BadRequest));
        statuses[^1].Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public void TestSupport_LiftsTheLimit()
    {
        using var lease = Andor.Onboarding.RestApi.SignupRateLimits.IpPartition("1.2.3.4", testSupport: true).Factory("x").AttemptAcquire();
        lease.IsAcquired.Should().BeTrue();
    }

    public void Dispose() => _factory.Dispose();
}

/// <summary>The real host wires the Accounts client to the configured base URL (no secret involved).</summary>
public sealed class InviteLinkClientWiringTests(OnboardingApiFactory factory) : IClassFixture<OnboardingApiFactory>
{
    [Fact]
    public void TheInviteLinkClient_CallsTheConfiguredAccounts()
    {
        using var scope = factory.Services.CreateScope();

        var client = scope.ServiceProvider.GetRequiredService<IInviteLinkClient>();

        client.Should().BeOfType<Andor.Onboarding.Infrastructure.AccountsInviteLinkClient>();
        // appsettings.json has Accounts' public address and appsettings.Development.json the Aspire name: either way an
        // absolute URL, never empty.
        var baseUrl = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()["Accounts:BaseUrl"];
        Uri.TryCreate(baseUrl, UriKind.Absolute, out _).Should().BeTrue();
    }
}
