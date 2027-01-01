using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using OpenIddict.Validation;
using static OpenIddict.Validation.OpenIddictValidationEvents;

namespace Andor.Authentication.Jwt;

/// <summary>
/// Tokens issued to an MCP client (Claude connected to Lemven, docs/docs/domains/mcp.md). They carry the
/// <see cref="Audience"/>: every service refuses them outside <see cref="Path"/> and the few endpoints marked with
/// <see cref="AllowMcpTokenAttribute"/>, so a token handed to a connector can never call the rest of the API. They read;
/// changing something also needs <see cref="WriteScope"/>.
/// </summary>
public static class McpTokens
{
    /// <summary>The resource (audience) of the MCP tokens.</summary>
    public const string Audience = "lemven-mcp";

    /// <summary>Reading the accounts the user is a member of: every MCP token has it.</summary>
    public const string Scope = "lemven.mcp";

    /// <summary>Changing movements (category, date, value, name); only when the person allowed it on the consent screen.</summary>
    public const string WriteScope = "lemven.mcp.write";

    /// <summary>
    /// Tasks, investments, assets, projects, repetition and budget: asked for apart, since the consent screen of the first
    /// connections did not name them. With <see cref="WriteScope"/> it also changes them.
    /// </summary>
    public const string PlanningScope = "lemven.mcp.planning";

    /// <summary>The MCP endpoint of the Accounts service.</summary>
    public const string Path = "/mcp";

    /// <summary>Prefix of the client ids registered by MCP clients (dynamic client registration).</summary>
    public const string ClientIdPrefix = "mcp-";

    public static bool IsMcpClient(string? clientId) => clientId?.StartsWith(ClientIdPrefix, StringComparison.Ordinal) == true;

    /// <summary>Whether a request may be authenticated with an MCP token.</summary>
    public static bool IsMcpRequest(HttpRequest? request) => request?.Path.StartsWithSegments(Path) == true;

    /// <summary>Whether the endpoint of the request opted in, and the token has the scopes that it asks for.</summary>
    public static bool IsAllowed(HttpRequest? request, ClaimsPrincipal principal)
        => request?.HttpContext.GetEndpoint()?.Metadata.GetMetadata<AllowMcpTokenAttribute>() is { } allowed
           && principal.HasScope(PlanningScope)
           && (!allowed.Changes || principal.HasScope(WriteScope));

    /// <summary>Registers the guard on an OpenIddict validation builder (all services, Identity included).</summary>
    public static OpenIddictValidationBuilder RejectMcpTokensOutsideMcp(this OpenIddictValidationBuilder builder)
        => builder.AddEventHandler(RejectOutsideMcp.Descriptor);

    /// <summary>Fails the authentication of an MCP token anywhere but the MCP endpoint and the endpoints that opted in.</summary>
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
                && context.Transaction.GetHttpRequest() is var request
                && !IsMcpRequest(request) && !IsAllowed(request, principal))
            {
                context.Reject(
                    error: OpenIddictConstants.Errors.InvalidToken,
                    description: "This token is only valid for the MCP endpoint.");
            }

            return default;
        }
    }
}
