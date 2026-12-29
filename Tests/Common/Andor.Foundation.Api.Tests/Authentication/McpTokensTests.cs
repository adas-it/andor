using System.Security.Claims;
using Andor.Authentication.Jwt;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using OpenIddict.Abstractions;
using OpenIddict.Validation;
using static OpenIddict.Validation.OpenIddictValidationEvents;

namespace Andor.Foundation.Api.Tests.Authentication;

/// <summary>Tokens given to Claude (MCP) open the MCP endpoint and nothing else.</summary>
public class McpTokensTests
{
    [Theory]
    [InlineData("mcp-1234", true)]
    [InlineData("kenobi", false)]
    [InlineData("MCP-1234", false)]
    [InlineData(null, false)]
    public void Only_dynamically_registered_clients_are_MCP_clients(string? clientId, bool expected)
        => McpTokens.IsMcpClient(clientId).Should().Be(expected);

    [Theory]
    [InlineData("/mcp", true)]
    [InlineData("/mcp/anything", true)]
    [InlineData("/mcpx", false)]
    [InlineData("/v1/account", false)]
    public void The_MCP_endpoint_is_the_mcp_path(string path, bool expected)
        => McpTokens.IsMcpRequest(new DefaultHttpContext { Request = { Path = path } }.Request).Should().Be(expected);

    [Fact]
    public void Without_a_request_it_is_not_the_MCP_endpoint() => McpTokens.IsMcpRequest(null).Should().BeFalse();

    private static ProcessAuthenticationContext Authentication(string path, params string[] audiences)
    {
        var transaction = new OpenIddictValidationTransaction
        {
            Logger = NullLogger.Instance,
            Options = new OpenIddictValidationOptions(),
        };
        transaction.Properties[typeof(HttpRequest).FullName!] =
            new WeakReference<HttpRequest>(new DefaultHttpContext { Request = { Path = path } }.Request);
        var identity = new ClaimsIdentity("test");
        identity.SetAudiences(audiences);
        return new ProcessAuthenticationContext(transaction) { AccessTokenPrincipal = new ClaimsPrincipal(identity) };
    }

    [Theory]
    [InlineData("/v1/account", true)]
    [InlineData("/api/account/two-step", true)]
    [InlineData("/mcp", false)]
    public async Task An_MCP_token_is_refused_outside_the_MCP_endpoint(string path, bool refused)
    {
        var context = Authentication(path, McpTokens.Audience, "https://gateway.example.test/accounts/mcp");

        await new McpTokens.RejectOutsideMcp().HandleAsync(context);

        context.IsRejected.Should().Be(refused);
        if (refused)
            context.Error.Should().Be(OpenIddictConstants.Errors.InvalidToken);
    }

    [Theory]
    [InlineData(false, McpTokens.PlanningScope, false)]
    [InlineData(false, McpTokens.WriteScope, true)]
    [InlineData(true, McpTokens.PlanningScope, true)]
    [InlineData(true, McpTokens.PlanningScope + " " + McpTokens.WriteScope, false)]
    public async Task A_marked_endpoint_accepts_an_MCP_token_with_the_scopes_it_asks_for(bool changes, string scopes, bool refused)
    {
        var context = Authentication("/v1/account/x/tasks", McpTokens.Audience);
        context.AccessTokenPrincipal!.SetScopes(scopes.Split(' '));
        var http = context.Transaction.GetHttpRequest()!.HttpContext;
        http.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new AllowMcpTokenAttribute { Changes = changes }), "tasks"));

        await new McpTokens.RejectOutsideMcp().HandleAsync(context);

        context.IsRejected.Should().Be(refused);
        GC.KeepAlive(http);
    }

    [Fact]
    public async Task The_apps_token_is_left_alone()
    {
        var context = Authentication("/v1/account");

        await new McpTokens.RejectOutsideMcp().HandleAsync(context);

        context.IsRejected.Should().BeFalse();
    }

    [Fact]
    public void The_guard_runs_after_OpenIddicts_own_validation()
        => McpTokens.RejectOutsideMcp.Descriptor.Order.Should().BeGreaterThan(100_000);
}
