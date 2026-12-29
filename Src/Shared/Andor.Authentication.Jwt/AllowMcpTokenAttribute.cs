namespace Andor.Authentication.Jwt;

/// <summary>
/// An endpoint that the MCP server (Accounts) calls with the person's MCP token, or that one of those calls in turn. The
/// token needs <see cref="McpTokens.PlanningScope"/> and, when <see cref="Changes"/>, <see cref="McpTokens.WriteScope"/>
/// too. The endpoint still checks what the person may do in the account. Mark only what a tool needs: whoever holds the
/// token can call the endpoint directly.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AllowMcpTokenAttribute : Attribute
{
    /// <summary>The endpoint changes something. A POST that only reads leaves it false.</summary>
    public bool Changes { get; init; }
}
