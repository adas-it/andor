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
/// Claude connected to Lemven (docs/docs/domains/mcp.md): it registers itself without a secret, the person allows it once,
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

    private static Dictionary<string, string> AuthorizeParameters(string clientId, bool write = false, bool planning = false) => new()
    {
        ["client_id"] = clientId,
        ["redirect_uri"] = Callback,
        ["response_type"] = "code",
        ["scope"] = McpTokens.Scope + (write ? " " + McpTokens.WriteScope : "")
            + (planning ? " " + McpTokens.PlanningScope : "") + " offline_access",
        ["code_challenge"] = Challenge,
        ["code_challenge_method"] = "S256",
        ["state"] = "mcp-state",
        ["resource"] = Resource,
    };

    private static string Url(Dictionary<string, string> parameters)
        => "/connect/authorize?" + string.Join('&', parameters.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));

    /// <summary>Signs in and answers the consent screen; the redirect to Claude's callback.</summary>
    private async Task<(BrowserSession Browser, Uri Redirect, string ConsentPage)> ConsentAsync(string clientId, string userName, bool allow,
        bool write = false, bool planning = false)
    {
        var browser = new BrowserSession(factory.CreateBrowser());
        var parameters = AuthorizeParameters(clientId, write, planning);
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

    private async Task<JsonElement> TokensAsync(string clientId, string code, string? secret = null)
    {
        var fields = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["client_id"] = clientId,
            ["redirect_uri"] = Callback,
            ["code_verifier"] = Verifier,
            ["resource"] = Resource,
        };
        if (secret is not null)
            fields["client_secret"] = secret;
        var response = await factory.CreateBrowser().PostAsync("/connect/token", new FormUrlEncodedContent(fields), Ct);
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
        oauth.GetProperty("token_endpoint_auth_methods_supported").EnumerateArray().Select(m => m.GetString())
            .Should().Contain(["none", "client_secret_post", "client_secret_basic"]);
        oidc.GetProperty("token_endpoint_auth_methods_supported").EnumerateArray().Select(m => m.GetString())
            .Should().Contain(["none", "client_secret_post", "client_secret_basic"]);
    }

    [Theory]
    [InlineData("https://attacker.example.test/callback", "none", "invalid_redirect_uri")]
    [InlineData(Callback, "private_key_jwt", "invalid_client_metadata")]
    public async Task Only_clients_with_Claudes_callback_and_a_supported_authentication_can_register(string redirect, string method, string error)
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
    public async Task A_confidential_client_gets_a_secret_of_its_own_and_needs_it_for_the_token()
    {
        await factory.CreateUserAsync("mcp-confidential");
        var registered = await factory.CreateBrowser().PostAsJsonAsync("/connect/register", new
        {
            redirect_uris = CallbackList,
            client_name = "Claude",
            grant_types = new[] { "authorization_code", "refresh_token", "client_credentials" },
            response_types = CodeResponse,
            token_endpoint_auth_method = "client_secret_post",
            scope = "lemven.mcp",
        }, Ct);
        registered.StatusCode.Should().Be(HttpStatusCode.Created, await registered.Content.ReadAsStringAsync(Ct));
        var client = await JsonAsync(registered);
        var clientId = client.GetProperty("client_id").GetString()!;
        var secret = client.GetProperty("client_secret").GetString()!;
        var other = await JsonAsync(await factory.CreateBrowser().PostAsJsonAsync("/connect/register", new
        {
            redirect_uris = CallbackList,
            token_endpoint_auth_method = "client_secret_basic",
        }, Ct));

        var (_, redirect, _) = await ConsentAsync(clientId, "mcp-confidential", allow: true);
        var code = QueryHelpers.ParseQuery(redirect.Query)["code"].ToString();
        var withoutSecret = await factory.CreateBrowser().PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["client_id"] = clientId,
            ["redirect_uri"] = Callback, ["code_verifier"] = Verifier,
        }), Ct);
        var tokens = await TokensAsync(clientId, code, secret);

        client.GetProperty("token_endpoint_auth_method").GetString().Should().Be("client_secret_post");
        client.GetProperty("client_secret_expires_at").GetInt64().Should().Be(0);
        client.GetProperty("grant_types").EnumerateArray().Select(g => g.GetString()).Should().BeEquivalentTo("authorization_code", "refresh_token");
        secret.Should().HaveLength(64).And.NotBe(other.GetProperty("client_secret").GetString());
        withoutSecret.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Claims(tokens.GetProperty("access_token").GetString()!).GetProperty("aud").EnumerateArray()
            .Select(a => a.GetString()).Should().Contain(McpTokens.Audience);
    }

    [Fact]
    public async Task Changing_movements_is_only_in_the_token_when_asked_and_allowed_on_the_consent_screen()
    {
        await factory.CreateUserAsync("mcp-writer");
        var clientId = await RegisterAsync();

        var (browser, readRedirect, readPage) = await ConsentAsync(clientId, "mcp-writer", allow: true);
        var read = await TokensAsync(clientId, QueryHelpers.ParseQuery(readRedirect.Query)["code"].ToString());
        // allowing to read is not allowing to change: the person is asked again
        var again = await browser.GetAsync(Url(AuthorizeParameters(clientId, write: true)));
        var (_, writeRedirect, writePage) = await ConsentAsync(clientId, "mcp-writer", allow: true, write: true);
        var write = await TokensAsync(clientId, QueryHelpers.ParseQuery(writeRedirect.Query)["code"].ToString());

        again.StatusCode.Should().Be(HttpStatusCode.OK);
        readPage.Should().NotContain("movimentos: categoria");
        writePage.Should().NotBe(readPage);
        read.GetProperty("scope").GetString().Should().NotContain(McpTokens.WriteScope);
        write.GetProperty("scope").GetString().Should().Contain(McpTokens.WriteScope);
    }

    [Fact]
    public async Task What_is_planned_is_only_in_the_token_when_asked_and_named_on_the_consent_screen()
    {
        await factory.CreateUserAsync("mcp-planner");
        var clientId = await RegisterAsync();

        var (browser, before, beforePage) = await ConsentAsync(clientId, "mcp-planner", allow: true, write: true);
        var old = await TokensAsync(clientId, QueryHelpers.ParseQuery(before.Query)["code"].ToString());
        // the connection that was allowed before does not get it alone: the person is asked again
        var again = await browser.GetAsync(Url(AuthorizeParameters(clientId, write: true, planning: true)));
        var (_, after, page) = await ConsentAsync(clientId, "mcp-planner", allow: true, write: true, planning: true);
        var tokens = await TokensAsync(clientId, QueryHelpers.ParseQuery(after.Query)["code"].ToString());

        again.StatusCode.Should().Be(HttpStatusCode.OK);
        beforePage.Should().NotContain("projetos");
        page.Should().Contain("projetos").And.Contain("investimentos").And.Contain("IRS");
        old.GetProperty("scope").GetString().Should().NotContain(McpTokens.PlanningScope);
        tokens.GetProperty("scope").GetString().Should().Contain(McpTokens.PlanningScope);
    }

    [Fact]
    public async Task Connecting_Claude_signs_in_on_a_Lemven_page_and_the_admin_sign_in_stays_as_it_is()
    {
        await factory.CreateUserAsync("mcp-lemven-page");
        var clientId = await RegisterAsync();
        var authorize = Url(AuthorizeParameters(clientId));
        var login = "/account/login?returnUrl=" + Uri.EscapeDataString(authorize);
        var browser = new BrowserSession(factory.CreateBrowser());

        var page = await BrowserSession.BodyAsync(await browser.GetAsync(login));
        var wrong = await BrowserSession.BodyAsync(await browser.PostFormAsync(login, "/account/login",
            ("username", "mcp-lemven-page"), ("password", "not-the-password"), ("returnUrl", authorize)));
        var admin = await BrowserSession.BodyAsync(await browser.GetAsync("/account/login"));

        page.Should().Contain("LEMVEN").And.Contain("name=\"password\"");
        wrong.Should().Contain("LEMVEN").And.Contain("role=\"alert\"");
        admin.Should().NotContain("LEMVEN");
    }

    [Fact]
    public async Task A_public_registration_gets_no_secret()
    {
        var response = await factory.CreateBrowser().PostAsJsonAsync("/connect/register", new { redirect_uris = CallbackList }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var client = await JsonAsync(response);
        client.GetProperty("token_endpoint_auth_method").GetString().Should().Be("none");
        client.TryGetProperty("client_secret", out _).Should().BeFalse();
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

    [Theory]
    [InlineData("https://chatgpt.com/connector_platform_oauth_redirect", "ChatGPT")]
    [InlineData("https://chatgpt.com/connector/oauth/conn_abc123", "ChatGPT")]
    [InlineData("https://vscode.dev/redirect", "VS Code")]
    [InlineData("https://www.cursor.com/agents/mcp/oauth/callback", "Cursor")]
    [InlineData("cursor://anysphere.cursor-mcp/oauth/callback", "Cursor Desktop")]
    [InlineData("https://antigravity.google/oauth-callback", "Google Antigravity")]
    [InlineData("https://antigravity.google.com/oauth/callback", "Google Antigravity Remote")]
    [InlineData("http://127.0.0.1:43210/callback", "Claude Code")]
    [InlineData("http://localhost:8787/callback", "Cursor Local")]
    public async Task Supported_AI_providers_and_loopback_clients_can_register(string redirectUri, string clientName)
    {
        var response = await factory.CreateBrowser().PostAsJsonAsync("/connect/register", new
        {
            redirect_uris = new[] { redirectUri },
            client_name = clientName,
            grant_types = Grants,
            response_types = CodeResponse,
            token_endpoint_auth_method = "none",
        }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var registered = await JsonAsync(response);
        registered.GetProperty("client_name").GetString().Should().Be(clientName);
        registered.GetProperty("redirect_uris")[0].GetString().Should().Be(redirectUri);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-uri")]
    [InlineData("https://evil.example/callback")]
    [InlineData("http://evil.example:8787/callback")]
    [InlineData("https://claude.ai/api/mcp/auth_callback#frag")]
    [InlineData("https://user:pass@chatgpt.com/connector_platform_oauth_redirect")]
    [InlineData("https://chatgpt.com/connector/oauth/../../evil")]
    public void Untrusted_or_malformed_redirect_uris_are_rejected(string redirectUri)
    {
        var opts = new Andor.Identity.RestApi.Controllers.McpClientOptions();
        Andor.Identity.RestApi.Controllers.McpClientsController.IsAllowedRedirectUri(redirectUri, opts).Should().BeFalse();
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
