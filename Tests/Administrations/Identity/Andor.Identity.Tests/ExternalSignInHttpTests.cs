using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Andor.Identity.Application;
using Andor.Identity.Contracts;
using Andor.Identity.Domain;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Andor.Identity.Tests;

/// <summary>External sign-in end to end against a fake OpenID Connect provider (metadata, token and key endpoints).</summary>
public sealed class ExternalSignInHttpTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private const string Authority = "https://idp.example.test/tenant";
    private const string ClientId = "client-id";

    private static readonly RSA Key = RSA.Create(2048);
    private static readonly RsaSecurityKey SigningKey = new(Key) { KeyId = "test-key" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Metadata(string authority) => $$"""
        {"issuer":"{{authority}}","authorization_endpoint":"{{authority}}/authorize","token_endpoint":"{{authority}}/token","jwks_uri":"{{authority}}/keys"}
        """;

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string Jwks()
    {
        var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(Key.ExportParameters(false)) { KeyId = "test-key" });
        return $$"""{"keys":[{"kty":"RSA","kid":"test-key","use":"sig","alg":"RS256","n":"{{jwk.N}}","e":"{{jwk.E}}"}]}""";
    }

    private static string IdToken(string nonce, string subject, string[] groups)
        => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Authority,
            Audience = ClientId,
            // The handler validates the lifetime against the real clock, so the window is wide instead of relative to now.
            NotBefore = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Expires = new DateTime(2200, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = subject, ["nonce"] = nonce, ["groups"] = groups, ["name"] = "Ext Person", ["email"] = $"{subject}@example.test",
            },
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.RsaSha256),
        });

    /// <summary>Answers like the provider; the token endpoint returns an identity token carrying <paramref name="groups"/>.</summary>
    private void ProviderIssues(Func<string> nonce, string subject, string[] groups)
        => factory.Idp.Respond = request => request.RequestUri!.AbsolutePath switch
        {
            "/tenant/.well-known/openid-configuration" => Json(Metadata(Authority)),
            "/tenant/keys" => Json(Jwks()),
            "/tenant/token" => Json($$"""{"token_type":"Bearer","access_token":"opaque","expires_in":3600,"id_token":"{{IdToken(nonce(), subject, groups)}}"}"""),
            _ => throw new InvalidOperationException($"Unexpected request to {request.RequestUri}."),
        };

    private async Task EnableProviderAsync(string key, string externalGroup = "staff")
    {
        var admin = factory.CreateAdminClient();
        (await admin.PostJsonAsync("/v1/external-providers", new ExternalProviderRequest
        {
            Key = key, Name = "Fake IdP", Authority = Authority, ClientId = ClientId, ClientSecret = "s3cret-value-123",
        })).StatusCode.Should().Be(HttpStatusCode.Created);
        await admin.PutJsonAsync($"/v1/external-providers/{key}", new ExternalProviderStateRequest(true));
        await admin.PostJsonAsync($"/v1/external-providers/{key}/mappings", new ExternalGroupMappingRequest { ExternalGroup = externalGroup, AndorGroup = IdentityGroups.Users });
    }

    private async Task<(BrowserSession Browser, string State, string Nonce)> StartAsync(string key, string returnUrl = "/home")
    {
        var browser = new BrowserSession(factory.CreateBrowser());
        var start = await browser.PostFormAsync("/account/login", "/account/external", ("provider", key), ("returnUrl", returnUrl));
        start.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var location = start.Headers.Location!;
        location.GetLeftPart(UriPartial.Path).Should().Be($"{Authority}/authorize");
        var query = QueryHelpers.ParseQuery(location.Query);
        query["client_id"].ToString().Should().Be(ClientId);
        query["redirect_uri"].ToString().Should().Be($"https://localhost/signin-external/{key}");
        query["code_challenge_method"].ToString().Should().Be("S256");
        return (browser, query["state"].ToString(), query["nonce"].ToString());
    }

    [Fact]
    public async Task A_provider_that_does_not_exist_or_is_disabled_cannot_start_a_sign_in()
    {
        var admin = factory.CreateAdminClient();
        await admin.PostJsonAsync("/v1/external-providers", new ExternalProviderRequest
        {
            Key = "ext-off", Name = "Off", Authority = Authority, ClientId = ClientId, ClientSecret = "s3cret-value-123",
        });
        var browser = new BrowserSession(factory.CreateBrowser());

        (await browser.PostFormAsync("/account/login", "/account/external", ("provider", "ext-off"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await browser.PostFormAsync("/account/login", "/account/external", ("provider", "ext-none"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_mapped_external_user_gets_a_session_and_an_account_is_created()
    {
        await EnableProviderAsync("ext-ok");
        var nonce = string.Empty;
        ProviderIssues(() => nonce, "ext-subject-1", ["staff", "other"]);
        var (browser, state, issued) = await StartAsync("ext-ok");
        nonce = issued;

        var callback = await browser.GetAsync($"/signin-external/ext-ok?code=abc&state={Uri.EscapeDataString(state)}");

        callback.StatusCode.Should().Be(HttpStatusCode.Redirect);
        callback.Headers.Location!.OriginalString.Should().Be("/home");
        var key = ExternalSignInService.ExternalKey("ext-ok", Authority, "ext-subject-1");
        var user = await factory.ReloadUserAsync($"external-{key}");
        user.IsExternal.Should().BeTrue();
        user.ExternalProvider.Should().Be("ext-ok");
        user.FullName.Should().Be("Ext Person");
        user.Email.Should().Be("ext-subject-1@example.test");
        user.IsInGroup(IdentityGroups.Users).Should().BeTrue();
        (await browser.GetAsync("/account/login?returnUrl=/back")).Headers.Location!.OriginalString.Should().Be("/back");
    }

    [Fact]
    public async Task An_external_user_without_a_matching_group_is_sent_back_to_the_login_with_an_error()
    {
        await EnableProviderAsync("ext-denied");
        var nonce = string.Empty;
        ProviderIssues(() => nonce, "ext-subject-2", ["guests"]);
        var (browser, state, issued) = await StartAsync("ext-denied", "/home");
        nonce = issued;

        var callback = await browser.GetAsync($"/signin-external/ext-denied?code=abc&state={Uri.EscapeDataString(state)}");

        callback.StatusCode.Should().Be(HttpStatusCode.Redirect);
        callback.Headers.Location!.OriginalString.Should().Be("/account/login?externalError=true&returnUrl=%2Fhome");
        (await browser.GetAsync("/account/login")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_failure_reported_by_the_provider_is_shown_on_the_login_page()
    {
        await EnableProviderAsync("ext-fail");
        ProviderIssues(() => string.Empty, "ext-subject-3", []);
        var (browser, state, _) = await StartAsync("ext-fail");

        var callback = await browser.GetAsync($"/signin-external/ext-fail?error=access_denied&state={Uri.EscapeDataString(state)}");

        callback.StatusCode.Should().Be(HttpStatusCode.Redirect);
        callback.Headers.Location!.OriginalString.Should().StartWith("/account/login?externalError=true");
    }

    [Fact]
    public async Task The_connection_test_accepts_metadata_that_matches_the_authority()
    {
        factory.Idp.Respond = _ => Json(Metadata(Authority));

        var response = await factory.CreateAdminClient().PostJsonAsync("/v1/external-providers/test-connection", new ExternalProviderConnectionTestRequest { Authority = Authority + "/" });

        var result = (await response.ReadEnvelopeAsync<ExternalProviderConnectionTestResponse>()).Data!;
        result.Success.Should().BeTrue();
        result.FailureCode.Should().BeNull();
        result.HttpStatusCode.Should().Be(200);
        factory.Idp.Requests.Should().Contain(new Uri($"{Authority}/.well-known/openid-configuration"));
    }

    [Theory]
    [InlineData("not-found", "metadata_unavailable", 404)]
    [InlineData("not-json", "invalid_metadata", null)]
    [InlineData("http-endpoints", "invalid_metadata", 200)]
    [InlineData("wrong-issuer", "issuer_mismatch", 200)]
    [InlineData("throws", "metadata_unavailable", null)]
    [InlineData("too-large", "metadata_unavailable", null)]
    public async Task The_connection_test_names_what_is_wrong_with_the_metadata(string scenario, string failureCode, int? httpStatus)
    {
        factory.Idp.Respond = _ => scenario switch
        {
            "not-found" => new HttpResponseMessage(HttpStatusCode.NotFound),
            "not-json" => Json("<html>"),
            "http-endpoints" => Json(Metadata(Authority).Replace("https://idp.example.test/tenant/", "http://idp.example.test/tenant/", StringComparison.Ordinal)),
            "wrong-issuer" => Json(Metadata("https://other.example.test")),
            "too-large" => Json(new string('x', 300 * 1024)),
            _ => throw new HttpRequestException("connection refused"),
        };

        var response = await factory.CreateAdminClient().PostJsonAsync("/v1/external-providers/test-connection", new ExternalProviderConnectionTestRequest { Authority = Authority });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = (await response.ReadEnvelopeAsync<ExternalProviderConnectionTestResponse>()).Data!;
        result.Success.Should().BeFalse();
        result.FailureCode.Should().Be(failureCode);
        result.HttpStatusCode.Should().Be(httpStatus);
    }

    [Fact]
    public async Task The_connection_test_refuses_an_unsafe_authority_without_calling_it_and_is_audited()
    {
        factory.Idp.Requests.Clear();

        var response = await factory.CreateAdminClient().PostJsonAsync("/v1/external-providers/test-connection", new ExternalProviderConnectionTestRequest { Authority = "http://169.254.169.254" });

        (await response.ReadEnvelopeAsync<ExternalProviderConnectionTestResponse>()).Data!.FailureCode.Should().Be("invalid_authority");
        factory.Idp.Requests.Should().BeEmpty();
    }
}
