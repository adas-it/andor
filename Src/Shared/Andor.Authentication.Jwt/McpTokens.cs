using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using OpenIddict.Validation;
using static OpenIddict.Validation.OpenIddictValidationEvents;

namespace Andor.Authentication.Jwt;

/// <summary>
/// Tokens issued to an MCP client (Claude connected to Lareo, docs/docs/domains/mcp.md). They carry the
/// <see cref="Audience"/> and are read-only: every service refuses them outside <see cref="Path"/>, so a token handed
/// to a connector can never call the rest of the API.
/// </summary>
public static class McpTokens
{
    /// <summary>The resource (audience) of the MCP tokens.</summary>
    public const string Audience = "lareo-mcp";

    /// <summary>The only scope an MCP client can ask for: reading the accounts the user is a member of.</summary>
    public const string Scope = "lareo.mcp";

    /// <summary>The MCP endpoint of the Accounts service, the only place these tokens are accepted.</summary>
    public const string Path = "/mcp";

    /// <summary>Prefix of the client ids registered by MCP clients (dynamic client registration).</summary>
    public const string ClientIdPrefix = "mcp-";

    public static bool IsMcpClient(string? clientId) => clientId?.StartsWith(ClientIdPrefix, StringComparison.Ordinal) == true;

    /// <summary>Whether a request may be authenticated with an MCP token.</summary>
    public static bool IsMcpRequest(HttpRequest? request) => request?.Path.StartsWithSegments(Path) == true;

    /// <summary>Registers the guard on an OpenIddict validation builder (all services, Identity included).</summary>
    public static OpenIddictValidationBuilder RejectMcpTokensOutsideMcp(this OpenIddictValidationBuilder builder)
        => builder.AddEventHandler(RejectOutsideMcp.Descriptor);

    /// <summary>Fails the authentication of an MCP token anywhere but the MCP endpoint.</summary>
    public sealed class RejectOutsideMcp : IOpenIddictValidationHandler<ProcessAuthenticationContext>
    {
        public static OpenIddictValidationHandlerDescriptor Descriptor { get; }
            = OpenIddictValidationHandlerDescriptor.CreateBuilder<ProcessAuthenticationContext>()
                .UseSingletonHandler<RejectOutsideMcp>()
                .SetOrder(int.MaxValue - 100_000)
                .SetType(OpenIddictValidationHandlerType.Custom)
                .Build();

        public ValueTask HandleAsync(ProcessAuthenticationContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            if (context.AccessTokenPrincipal is { } principal && principal.HasAudience(Audience)
                && !IsMcpRequest(context.Transaction.GetHttpRequest()))
            {
                context.Reject(
                    error: OpenIddictConstants.Errors.InvalidToken,
                    description: "This token is only valid for the MCP endpoint.");
            }

            return default;
        }
    }
}
