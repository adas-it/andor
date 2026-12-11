using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Andor.Authentication.Jwt;
using Andor.ComponentTests.Common;
using FluentAssertions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>Lareo's MCP server: what Claude reads with the token the person allowed.</summary>
public sealed class LareoMcpTests : IAsyncDisposable
{
    private readonly AccountsApiFactory _factory = new();

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static void AsMcpToken(HttpClient client)
    {
        client.DefaultRequestHeaders.Add(TestAuthHeaders.Audiences, McpTokens.Audience);
        client.DefaultRequestHeaders.Add(TestAuthHeaders.Scopes, McpTokens.Scope);
    }

    private static async Task<HttpResponseMessage> RpcAsync(HttpClient client, string method, object? parameters = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "mcp")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method, @params = parameters ?? new { } }),
                Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        return await client.SendAsync(request);
    }

    /// <summary>The JSON-RPC result, whether it came as JSON or as one server-sent event.</summary>
    private static async Task<JsonNode> ResultAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadAsStringAsync();
        var json = body.TrimStart().StartsWith('{')
            ? body
            : string.Concat(body.Split('\n').Where(l => l.StartsWith("data:", StringComparison.Ordinal)).Select(l => l[5..].Trim()));
        var message = JsonNode.Parse(json)!;
        message["error"].Should().BeNull(json);
        return message["result"]!;
    }

    private static async Task<string> CallAsync(HttpClient client, string tool, object arguments)
    {
        var result = await ResultAsync(await RpcAsync(client, "tools/call", new { name = tool, arguments }));
        return result["content"]![0]!["text"]!.GetValue<string>();
    }

    [Fact]
    public async Task WithTheMcpToken_ClaudeListsTheAccounts_AndReadsOnlyTheOnesOfThePerson()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var (otherId, _, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        AsMcpToken(owner);
        var now = DateTime.UtcNow;

        var tools = await ResultAsync(await RpcAsync(owner, "tools/list"));
        var accounts = await CallAsync(owner, "list_accounts", new { });
        var mine = await CallAsync(owner, "get_month_overview", new { account_id = accountId.ToString(), year = now.Year, month = now.Month });
        var theirs = await CallAsync(owner, "get_month_overview", new { account_id = otherId.ToString(), year = now.Year, month = now.Month });
        var movements = await CallAsync(owner, "list_movements", new { account_id = accountId.ToString(), year = now.Year, month = now.Month });

        tools["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).Should()
            .BeEquivalentTo("list_accounts", "get_month_overview", "list_movements", "get_budget_vs_actual");
        tools["tools"]!.AsArray().Should().OnlyContain(t => t!["annotations"]!["readOnlyHint"]!.GetValue<bool>());
        accounts.Should().Contain(accountId.ToString()).And.NotContain(otherId.ToString());
        mine.Should().Contain("\"balance\"");
        theirs.Should().Be("""{"error":"not_found_or_no_access"}""");
        movements.Should().Contain("\"items\"");
    }

    [Fact]
    public async Task OnlyAnMcpToken_GetsIn_AndWithoutOne_The401SaysWhereToSignIn()
    {
        var (_, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var anonymous = _factory.CreateAuthenticatedClient();
        anonymous.DefaultRequestHeaders.Add(TestAuthHeaders.Anonymous, "1");

        var appToken = await RpcAsync(owner, "tools/list");
        var none = await RpcAsync(anonymous, "tools/list");
        var metadata = JsonNode.Parse(await anonymous.GetStringAsync(".well-known/oauth-protected-resource/accounts/mcp"))!;

        appToken.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        none.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        none.Headers.WwwAuthenticate.ToString().Should().Contain("resource_metadata=\"http://localhost/.well-known/oauth-protected-resource/mcp\"");
        metadata["resource"]!.GetValue<string>().Should().Be("http://localhost/mcp");
        metadata["scopes_supported"]![0]!.GetValue<string>().Should().Be(McpTokens.Scope);
        metadata["authorization_servers"]!.AsArray().Should().HaveCount(1);
    }
}
