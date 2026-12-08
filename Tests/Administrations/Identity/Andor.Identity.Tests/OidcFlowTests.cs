using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.WebUtilities;

namespace Andor.Identity.Tests;

/// <summary>Token issuance of the hosted service: authorization code with PKCE, refresh, password and client credentials grants.</summary>
public sealed class OidcFlowTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private const string Verifier = "verifier-value-that-is-long-enough-for-pkce-0123456789";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Challenge => Base64UrlTextEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)));

    private static string AuthorizeUrl(string scope = "openid email profile offline_access")
        => "/connect/authorize?" + string.Join('&', new Dictionary<string, string>
        {
            ["client_id"] = "kenobi",
            ["redirect_uri"] = IdentityApiFactory.KenobiRedirectUri,
            ["response_type"] = "code",
            ["scope"] = scope,
            ["code_challenge"] = Challenge,
            ["code_challenge_method"] = "S256",
            ["state"] = "state-1",
        }.Select(pair => $"{pair.Key}={Uri.EscapeDataString(pair.Value)}"));

    private async Task<(BrowserSession Browser, string Code)> AuthorizeAsync(string userName, string scope = "openid email profile offline_access")
    {
        var browser = new BrowserSession(factory.CreateBrowser());
        var authorize = AuthorizeUrl(scope);
        var unauthenticated = await browser.GetAsync(authorize);
        unauthenticated.StatusCode.Should().Be(HttpStatusCode.Redirect);
        unauthenticated.Headers.Location!.OriginalString.Should().StartWith("/account/login?returnUrl=");

        var login = await browser.PostFormAsync(
            "/account/login", "/account/login", ("username", userName), ("password", AccountFixture.StrongPassword), ("returnUrl", authorize));
        login.StatusCode.Should().Be(HttpStatusCode.Redirect);

        var granted = await browser.GetAsync(authorize);
        granted.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var redirect = new Uri(granted.Headers.Location!.OriginalString);
        redirect.GetLeftPart(UriPartial.Path).Should().Be(IdentityApiFactory.KenobiRedirectUri);
        var query = QueryHelpers.ParseQuery(redirect.Query);
        query["state"].ToString().Should().Be("state-1");
        return (browser, query["code"].ToString());
    }

    private Task<HttpResponseMessage> TokenAsync(HttpClient client, params (string Name, string Value)[] fields)
        => client.PostAsync("/connect/token", new FormUrlEncodedContent(fields.Select(f => KeyValuePair.Create(f.Name, f.Value))), Ct);

    private static JsonElement Claims(string jwt)
        => JsonDocument.Parse(Base64UrlTextEncoder.Decode(jwt.Split('.')[1])).RootElement;

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement;

    [Fact]
    public async Task The_authorization_code_is_exchanged_for_tokens_carrying_the_account_claims()
    {
        var user = await factory.CreateUserAsync("oidc-code");
        var (_, code) = await AuthorizeAsync("oidc-code");

        var response = await TokenAsync(
            factory.CreateBrowser(), ("grant_type", "authorization_code"), ("code", code), ("client_id", "kenobi"),
            ("redirect_uri", IdentityApiFactory.KenobiRedirectUri), ("code_verifier", Verifier));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var tokens = await JsonAsync(response);
        var access = Claims(tokens.GetProperty("access_token").GetString()!);
        access.GetProperty("sub").GetString().Should().Be(user.Id.ToString("D"));
        access.GetProperty("tenant_id").GetString().Should().Be("TenantA");
        access.GetProperty("groups").GetString().Should().Be(IdentityGroups.Users);
        tokens.TryGetProperty("id_token", out _).Should().BeTrue();
        tokens.TryGetProperty("refresh_token", out _).Should().BeTrue();
    }

    [Fact]
    public async Task A_code_with_the_wrong_PKCE_verifier_is_refused()
    {
        await factory.CreateUserAsync("oidc-pkce");
        var (_, code) = await AuthorizeAsync("oidc-pkce");

        var response = await TokenAsync(
            factory.CreateBrowser(), ("grant_type", "authorization_code"), ("code", code), ("client_id", "kenobi"),
            ("redirect_uri", IdentityApiFactory.KenobiRedirectUri), ("code_verifier", "another-verifier-another-verifier-another-verifier-0000"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await JsonAsync(response)).GetProperty("error").GetString().Should().Be("invalid_grant");
    }

    [Fact]
    public async Task Refreshing_re_reads_the_groups_and_stops_when_the_account_is_disabled()
    {
        var user = await factory.CreateUserAsync("oidc-refresh");
        var (_, code) = await AuthorizeAsync("oidc-refresh");
        var first = await JsonAsync(await TokenAsync(
            factory.CreateBrowser(), ("grant_type", "authorization_code"), ("code", code), ("client_id", "kenobi"),
            ("redirect_uri", IdentityApiFactory.KenobiRedirectUri), ("code_verifier", Verifier)));
        await factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            (await db.Users.Include(item => item.Memberships).SingleAsync(item => item.Id == user.Id, Ct))
                .AddMembership(IdentityGroups.Admin, UserGroupSources.Administrator, factory.Clock.Now.UtcDateTime);
            await db.SaveChangesAsync(Ct);
            return 0;
        });

        var refreshed = await TokenAsync(
            factory.CreateBrowser(), ("grant_type", "refresh_token"), ("refresh_token", first.GetProperty("refresh_token").GetString()!), ("client_id", "kenobi"));

        refreshed.StatusCode.Should().Be(HttpStatusCode.OK);
        var tokens = await JsonAsync(refreshed);
        Claims(tokens.GetProperty("access_token").GetString()!).GetProperty("groups").EnumerateArray()
            .Select(item => item.GetString()).Should().Contain(IdentityGroups.Admin);

        await factory.InScopeAsync(async services =>
            await services.GetRequiredService<AccountService>().DisableAsync(user.Id, Guid.NewGuid(), Ct));
        var afterDisable = await TokenAsync(
            factory.CreateBrowser(), ("grant_type", "refresh_token"), ("refresh_token", tokens.GetProperty("refresh_token").GetString()!), ("client_id", "kenobi"));

        afterDisable.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await JsonAsync(afterDisable)).GetProperty("error").GetString().Should().Be("invalid_grant");
    }

    [Fact]
    public async Task The_password_grant_issues_a_token_for_valid_credentials_only()
    {
        var user = await factory.CreateUserAsync("oidc-password");
        await factory.CreateUserAsync("oidc-password-forced", mustChangePassword: true);
        var client = factory.CreateBrowser();

        var ok = await TokenAsync(client, ("grant_type", "password"), ("client_id", "kenobi"), ("username", "oidc-password"),
            ("password", AccountFixture.StrongPassword), ("scope", "openid email profile"));
        var wrong = await TokenAsync(client, ("grant_type", "password"), ("client_id", "kenobi"), ("username", "oidc-password"),
            ("password", "not-the-password"), ("scope", "openid"));
        var forced = await TokenAsync(client, ("grant_type", "password"), ("client_id", "kenobi"), ("username", "oidc-password-forced"),
            ("password", AccountFixture.StrongPassword), ("scope", "openid"));

        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        var claims = Claims((await JsonAsync(ok)).GetProperty("access_token").GetString()!);
        claims.GetProperty("sub").GetString().Should().Be(user.Id.ToString("D"));
        claims.GetProperty("email").GetString().Should().Be("oidc-password@example.test");
        wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await JsonAsync(wrong)).GetProperty("error").GetString().Should().Be("invalid_grant");
        forced.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await JsonAsync(forced)).GetProperty("error_description").GetString().Should().Contain("must be changed");
        (await factory.ReloadUserAsync("oidc-password")).LastSignInAt.Should().Be(factory.Clock.Now.UtcDateTime);
    }

    [Fact]
    public async Task The_password_grant_asks_MFA_users_for_their_code_or_blocks_them_when_configured()
    {
        await factory.CreateUserAsync("oidc-mfa");
        var secret = await factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            var mfa = services.GetRequiredService<TotpMfaService>();
            var tracked = await db.Users.SingleAsync(item => item.UserName == "oidc-mfa", Ct);
            var enrolled = mfa.BeginEnrollment(tracked)!.Secret;
            mfa.CompleteEnrollment(tracked, TotpMfaService.ComputeCode(enrolled, factory.Clock.Now)).Should().NotBeNull();
            await db.SaveChangesAsync(Ct);
            return enrolled;
        });
        // each time step is accepted once, and the enrollment used this one
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        var options = factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<AccountOptions>>().Value;
        var client = factory.CreateBrowser();
        (string, string)[] request =
            [("grant_type", "password"), ("client_id", "kenobi"), ("username", "oidc-mfa"), ("password", AccountFixture.StrongPassword), ("scope", "openid")];

        var asked = await TokenAsync(client, request);
        var wrong = await TokenAsync(client, [.. request, ("mfa_code", "000000")]);
        var failures = (await factory.ReloadUserAsync("oidc-mfa")).AccessFailedCount;
        var allowed = await TokenAsync(client, [.. request, ("mfa_code", TotpMfaService.ComputeCode(secret, factory.Clock.Now))]);
        options.Mfa.BlockPasswordGrantWhenEnabled = true;
        try
        {
            var blocked = await TokenAsync(client, request);

            blocked.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await JsonAsync(blocked)).GetProperty("error_description").GetString().Should().Contain("Multi-factor");
        }
        finally
        {
            options.Mfa.BlockPasswordGrantWhenEnabled = false;
        }

        (await JsonAsync(asked)).GetProperty("error").GetString().Should().Be("mfa_required");
        (await JsonAsync(wrong)).GetProperty("error").GetString().Should().Be("invalid_mfa_code");
        failures.Should().Be(1);
        allowed.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_service_client_gets_only_the_scopes_it_is_registered_for()
    {
        var response = await TokenAsync(
            factory.CreateBrowser(), ("grant_type", "client_credentials"), ("client_id", "onboarding-service"),
            ("client_secret", "dev-only-onboarding-service-secret"), ("scope", "users.write communications.write"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var claims = Claims((await JsonAsync(response)).GetProperty("access_token").GetString()!);
        claims.GetProperty("sub").GetString().Should().Be("onboarding-service");
        claims.GetProperty("scope").GetString().Should().Be("users.write communications.write");

        var denied = await TokenAsync(
            factory.CreateBrowser(), ("grant_type", "client_credentials"), ("client_id", "onboarding-service"),
            ("client_secret", "dev-only-onboarding-service-secret"), ("scope", "users.admin"));
        denied.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await JsonAsync(denied)).GetProperty("error").GetString().Should().Be("invalid_request");
    }

    [Fact]
    public async Task A_wrong_client_secret_is_refused()
    {
        var response = await TokenAsync(
            factory.CreateBrowser(), ("grant_type", "client_credentials"), ("client_id", "onboarding-service"), ("client_secret", "wrong-secret"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await JsonAsync(response)).GetProperty("error").GetString().Should().Be("invalid_client");
    }

    [Fact]
    public async Task Signing_out_ends_the_session_cookie()
    {
        await factory.CreateUserAsync("oidc-logout");
        var (browser, _) = await AuthorizeAsync("oidc-logout");
        (await browser.GetAsync("/account/login?returnUrl=/back")).Headers.Location!.OriginalString.Should().Be("/back");

        var logout = await browser.GetAsync("/connect/logout");

        logout.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Redirect);
        (await browser.GetAsync("/account/login")).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
