using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Andor.Authentication.Jwt;
using Microsoft.AspNetCore.WebUtilities;

namespace Andor.Identity.Tests;

/// <summary>
/// Claude connected to Lareo (docs/docs/domains/mcp.md): it registers itself without a secret, the person allows it once,
/// and the token it gets reads accounts through MCP only.
/// </summary>
public sealed class McpConnectorTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private const string Callback = "https://claude.ai/api/mcp/auth_callback";
    private const string Resource = "https://gateway.example.test/accounts/mcp";
    private const string Verifier = "mcp-verifier-value-that-is-long-enough-for-pkce-0123456789";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Challenge => Base64UrlTextEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)));

    private static readonly string[] CallbackList = [Callback];
    private static readonly string[] Grants = ["authorization_code", "refresh_token"];
    private static readonly string[] CodeResponse = ["code"];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement;

    private static JsonElement Claims(string jwt)
        => JsonDocument.Parse(Base64UrlTextEncoder.Decode(jwt.Split('.')[1])).RootElement;

    private async Task<string> RegisterAsync()
    {
        var response = await factory.CreateBrowser().PostAsJsonAsync("/connect/register", new
        {
            redirect_uris = CallbackList,
            client_name = "Claude",
            grant_types = Grants,
            response_types = CodeResponse,
            token_endpoint_auth_method = "none",
        }, Ct);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await JsonAsync(response)).GetProperty("client_id").GetString()!;
    }

    private static Dictionary<string, string> AuthorizeParameters(string clientId) => new()
    {
        ["client_id"] = clientId,
        ["redirect_uri"] = Callback,
        ["response_type"] = "code",
        ["scope"] = McpTokens.Scope + " offline_access",
        ["code_challenge"] = Challenge,
        ["code_challenge_method"] = "S256",
        ["state"] = "mcp-state",
        ["resource"] = Resource,
    };

    private static string Url(Dictionary<string, string> parameters)
        => "/connect/authorize?" + string.Join('&', parameters.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));

    /// <summary>Signs in and answers the consent screen; the redirect to Claude's callback.</summary>
    private async Task<(BrowserSession Browser, Uri Redirect, string ConsentPage)> ConsentAsync(string clientId, string userName, bool allow)
    {
        var browser = new BrowserSession(factory.CreateBrowser());
        var parameters = AuthorizeParameters(clientId);
        var authorize = Url(parameters);
        var login = await browser.PostFormAsync("/account/login", "/account/login", ("username", userName),
            ("password", AccountFixture.StrongPassword), ("returnUrl", authorize));
        login.StatusCode.Should().Be(HttpStatusCode.Redirect);
        login.Headers.Location!.OriginalString.Should().Be(authorize);

        var consent = await browser.GetAsync(authorize);
        consent.StatusCode.Should().Be(HttpStatusCode.OK, consent.Headers.Location?.ToString() + await BrowserSession.BodyAsync(consent));
        var page = await BrowserSession.BodyAsync(consent);
        var answer = await browser.PostFormAsync(authorize, "/connect/authorize",
            [.. parameters.Select(p => (p.Key, p.Value)), (allow ? "submit.Accept" : "submit.Deny", "1")]);
        answer.StatusCode.Should().Be(HttpStatusCode.Redirect);
        return (browser, new Uri(answer.Headers.Location!.OriginalString), page);
    }

    private async Task<JsonElement> TokensAsync(string clientId, string code)
    {
        var response = await factory.CreateBrowser().PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["client_id"] = clientId,
            ["redirect_uri"] = Callback,
            ["code_verifier"] = Verifier,
            ["resource"] = Resource,
        }), Ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await JsonAsync(response);
    }

    private Task<HttpResponseMessage> RefreshAsync(string clientId, string refreshToken)
        => factory.CreateBrowser().PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["client_id"] = clientId,
        }), Ct);

    private HttpClient Bearer(string accessToken)
    {
        var client = factory.CreateBrowser();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    [Fact]
    public async Task The_metadata_offers_the_registration_endpoint()
    {
        var oauth = await JsonAsync(await factory.CreateBrowser().GetAsync("/.well-known/oauth-authorization-server", Ct));
        var oidc = await JsonAsync(await factory.CreateBrowser().GetAsync("/.well-known/openid-configuration", Ct));

        oauth.GetProperty("registration_endpoint").GetString().Should().Be("https://localhost/connect/register");
        oidc.GetProperty("registration_endpoint").GetString().Should().Be("https://localhost/connect/register");
        oauth.GetProperty("code_challenge_methods_supported").EnumerateArray().Select(m => m.GetString()).Should().Contain("S256");
    }

    [Theory]
    [InlineData("https://attacker.example.test/callback", "none", "invalid_redirect_uri")]
    [InlineData(Callback, "client_secret_post", "invalid_client_metadata")]
    public async Task Only_public_clients_with_Claudes_callback_can_register(string redirect, string method, string error)
    {
        var response = await factory.CreateBrowser().PostAsJsonAsync("/connect/register", new
        {
            redirect_uris = new[] { redirect },
            client_name = "Not Claude",
            token_endpoint_auth_method = method,
        }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await JsonAsync(response)).GetProperty("error").GetString().Should().Be(error);
    }

    [Fact]
    public async Task An_allowed_connection_gets_a_read_only_MCP_token_without_groups_that_lasts_until_it_is_ended()
    {
        var user = await factory.CreateUserAsync("mcp-allow");
        var clientId = await RegisterAsync();

        var (browser, redirect, page) = await ConsentAsync(clientId, "mcp-allow", allow: true);
        var query = QueryHelpers.ParseQuery(redirect.Query);
        var tokens = await TokensAsync(clientId, query["code"].ToString());
        var access = Claims(tokens.GetProperty("access_token").GetString()!);

        page.Should().Contain("Claude").And.Contain("submit.Accept").And.Contain("<html lang=\"pt-BR\">");
        clientId.Should().StartWith(McpTokens.ClientIdPrefix);
        redirect.GetLeftPart(UriPartial.Path).Should().Be(Callback);
        query["state"].ToString().Should().Be("mcp-state");
        access.GetProperty("sub").GetString().Should().Be(user.Id.ToString("D"));
        access.GetProperty("aud").EnumerateArray().Select(a => a.GetString()).Should().BeEquivalentTo(McpTokens.Audience, Resource);
        access.GetProperty("scope").GetString()!.Split(' ').Should().BeEquivalentTo(McpTokens.Scope, "offline_access");
        // the app's token of the same person carries the Users group; this one carries none
        access.TryGetProperty("groups", out _).Should().BeFalse();
        access.TryGetProperty("role", out _).Should().BeFalse();

        // the second time the person is not asked again
        var again = await browser.GetAsync(Url(AuthorizeParameters(clientId)));
        again.StatusCode.Should().Be(HttpStatusCode.Redirect);

        // refreshing keeps it without groups
        var refreshed = await RefreshAsync(clientId, tokens.GetProperty("refresh_token").GetString()!);
        refreshed.StatusCode.Should().Be(HttpStatusCode.OK);
        var renewed = await JsonAsync(refreshed);
        Claims(renewed.GetProperty("access_token").GetString()!).TryGetProperty("groups", out _).Should().BeFalse();

        // the token is refused by the APIs (only the MCP endpoint takes it)
        (await Bearer(tokens.GetProperty("access_token").GetString()!).GetAsync("/api/account/two-step", Ct))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // the person sees and ends the connection with their own (app) token; the refresh token stops working
        var app = Bearer(await AppTokenAsync("mcp-allow"));
        var connections = await JsonAsync(await app.GetAsync("/api/account/mcp-connections", Ct));
        connections.GetArrayLength().Should().Be(1);
        connections[0].GetProperty("clientName").GetString().Should().Be("Claude");
        (await app.DeleteAsync($"/api/account/mcp-connections/{connections[0].GetProperty("id").GetString()}", Ct))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await JsonAsync(await app.GetAsync("/api/account/mcp-connections", Ct))).GetArrayLength().Should().Be(0);
        (await RefreshAsync(clientId, renewed.GetProperty("refresh_token").GetString()!)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_refused_connection_goes_back_to_Claude_with_access_denied()
    {
        await factory.CreateUserAsync("mcp-deny");
        var clientId = await RegisterAsync();

        var (_, redirect, _) = await ConsentAsync(clientId, "mcp-deny", allow: false);

        redirect.GetLeftPart(UriPartial.Path).Should().Be(Callback);
        QueryHelpers.ParseQuery(redirect.Query)["error"].ToString().Should().Be("access_denied");
    }

    [Fact]
    public async Task The_app_cannot_ask_for_the_MCP_scope()
    {
        await factory.CreateUserAsync("mcp-app-scope");

        var response = await factory.CreateBrowser().PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = "kenobi",
            ["username"] = "mcp-app-scope",
            ["password"] = AccountFixture.StrongPassword,
            ["scope"] = "openid " + McpTokens.Scope,
        }), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private async Task<string> AppTokenAsync(string userName)
    {
        var response = await factory.CreateBrowser().PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = "kenobi",
            ["username"] = userName,
            ["password"] = AccountFixture.StrongPassword,
            ["scope"] = "openid email profile",
        }), Ct);
        return (await JsonAsync(response)).GetProperty("access_token").GetString()!;
    }
}
