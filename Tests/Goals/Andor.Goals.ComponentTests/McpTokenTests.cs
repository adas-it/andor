using System.Net;
using Andor.Authentication.Jwt;
using Andor.ComponentTests.Common;

namespace Andor.Goals.ComponentTests;

/// <summary>What a token given to Claude opens in this service (docs/docs/domains/mcp.md): only what its tools use.</summary>
public sealed class McpTokenTests : IDisposable
{
    private static readonly string Goals = $"/v1/account/{Guid.NewGuid()}/goals";

    private readonly McpTokenHost<Program> _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public void OnlyWhatTheToolsUse_IsOpen()
        => _host.Opened().Should().BeEquivalentTo(
            "Goals.ListAsync",
            "Goals.GetByIdAsync",
            "Goals.CreateAsync (changes)");

    [Fact]
    public async Task TheToken_Reads_AndIsForwardedToAccounts_WhichDecidesTheAccess()
    {
        var status = await _host.SendAsync(HttpMethod.Get, Goals, McpTokens.Scope, McpTokens.PlanningScope);

        status.Should().Be(HttpStatusCode.Forbidden);
        _host.Forwarded.Should().NotBeEmpty().And.OnlyContain(t => t != null && t.StartsWith("Bearer "));
    }

    [Fact]
    public async Task WithoutTheScopeOfTheEndpoint_OrOnAnyOther_TheTokenIsRefused()
    {
        var olderConnection = await _host.SendAsync(HttpMethod.Get, Goals, McpTokens.Scope, McpTokens.WriteScope);
        var readOnly = await _host.SendAsync(HttpMethod.Post, Goals, McpTokens.Scope, McpTokens.PlanningScope);
        var delete = await _host.SendAsync(HttpMethod.Delete, $"{Goals}/{Guid.NewGuid()}",
            McpTokens.Scope, McpTokens.WriteScope, McpTokens.PlanningScope);

        new[] { olderConnection, readOnly, delete }.Should().AllBeEquivalentTo(HttpStatusCode.Unauthorized);
        _host.Forwarded.Should().BeEmpty();
    }
}
