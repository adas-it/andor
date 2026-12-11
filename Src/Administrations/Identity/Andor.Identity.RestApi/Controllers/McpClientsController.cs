namespace Andor.Identity.RestApi.Controllers;

using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Andor.Authentication.Jwt;
using Andor.Foundation.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

/// <summary>Configuration section <c>Mcp</c> of Identity (docs/docs/domains/mcp.md).</summary>
public sealed class McpClientOptions
{
    public const string SectionName = "Mcp";

    /// <summary>
    /// The only redirect URIs a client may register: those of the MCP clients Lareo works with (Claude). A client that
    /// cannot send the code anywhere else cannot be used to steal one.
    /// </summary>
    public string[] RedirectUris { get; set; } =
    [
        "https://claude.ai/api/mcp/auth_callback",
        "https://claude.com/api/mcp/auth_callback",
    ];

    /// <summary>The MCP URLs people paste in Claude (the public address of Accounts' /mcp through the proxy).</summary>
    public string[] Resources { get; set; } = [];

    /// <summary>Registrations per window, for all callers together.</summary>
    public int RegistrationPermitLimit { get; set; } = 60;

    public int RegistrationWindowMinutes { get; set; } = 60;
}

/// <summary>RFC 7591 registration request (the fields Lareo reads).</summary>
public sealed record McpClientRegistration(
    [property: JsonPropertyName("redirect_uris")] string[]? RedirectUris,
    [property: JsonPropertyName("client_name")] string? ClientName,
    [property: JsonPropertyName("grant_types")] string[]? GrantTypes,
    [property: JsonPropertyName("response_types")] string[]? ResponseTypes,
    [property: JsonPropertyName("token_endpoint_auth_method")] string? TokenEndpointAuthMethod);

public sealed record McpClientRegistered(
    [property: JsonPropertyName("client_id")] string ClientId,
    [property: JsonPropertyName("client_id_issued_at")] long ClientIdIssuedAt,
    [property: JsonPropertyName("client_name")] string ClientName,
    [property: JsonPropertyName("redirect_uris")] string[] RedirectUris,
    [property: JsonPropertyName("grant_types")] string[] GrantTypes,
    [property: JsonPropertyName("response_types")] string[] ResponseTypes,
    [property: JsonPropertyName("token_endpoint_auth_method")] string TokenEndpointAuthMethod,
    [property: JsonPropertyName("scope")] string Scope);

public sealed record McpRegistrationError(
    [property: JsonPropertyName("error")] string Error,
    [property: JsonPropertyName("error_description")] string Description);

/// <summary>An MCP client the person allowed to read their accounts.</summary>
public sealed record McpConnection(string Id, string ClientName, DateTimeOffset? ConnectedAt);

/// <summary>
/// Dynamic client registration for MCP clients (RFC 7591): Claude registers itself when the person adds the Lareo
/// connector, so nobody copies a client id or secret. A registered client is public (PKCE, no secret), can only send
/// codes to <see cref="McpClientOptions.RedirectUris"/> and only gets the read-only MCP scope; each person still has to
/// sign in and allow it on the consent screen.
/// </summary>
[ApiController]
public sealed class McpClientsController(
    IOpenIddictApplicationManager applications,
    IOpenIddictAuthorizationManager authorizations,
    IOpenIddictTokenManager tokens,
    IOptions<McpClientOptions> options,
    TimeProvider clock) : ControllerBase
{
    public const string RegistrationPath = "connect/register";

    private static readonly string[] Grants = [GrantTypes.AuthorizationCode, GrantTypes.RefreshToken];

    [HttpPost(RegistrationPath)]
    [AllowAnonymous]
    [EnableRateLimiting(McpRegistrationRateLimits.Policy)]
    [RequestSizeLimit(16_384)]
    [ProducesResponseType(typeof(McpClientRegistered), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(McpRegistrationError), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Register([FromBody] McpClientRegistration? registration, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        var redirects = registration?.RedirectUris ?? [];
        if (redirects.Length == 0 || redirects.Any(uri => !options.Value.RedirectUris.Contains(uri, StringComparer.Ordinal)))
            return BadRequest(new McpRegistrationError("invalid_redirect_uri",
                "Only the redirect URIs of the supported MCP clients can be registered."));

        if (registration!.TokenEndpointAuthMethod is { } method && method != "none")
            return BadRequest(new McpRegistrationError("invalid_client_metadata",
                "Only public clients (token_endpoint_auth_method \"none\", with PKCE) can be registered."));

        if (registration.GrantTypes?.Any(grant => !Grants.Contains(grant)) == true
            || registration.ResponseTypes?.Any(type => type != ResponseTypes.Code) == true)
            return BadRequest(new McpRegistrationError("invalid_client_metadata",
                "Only the authorization code (with refresh tokens) can be used."));

        var name = NameOf(registration.ClientName);
        var clientId = McpTokens.ClientIdPrefix + Guid.NewGuid().ToString("N");
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = clientId,
            ClientType = ClientTypes.Public,
            ConsentType = ConsentTypes.Explicit,
            DisplayName = name,
            Permissions =
            {
                Permissions.Endpoints.Authorization,
                Permissions.Endpoints.Token,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.GrantTypes.RefreshToken,
                Permissions.ResponseTypes.Code,
                Permissions.Prefixes.Scope + McpTokens.Scope,
                Permissions.Prefixes.Scope + Scopes.OfflineAccess,
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange },
        };
        foreach (var uri in redirects.Distinct(StringComparer.Ordinal))
            _ = descriptor.RedirectUris.Add(new Uri(uri));

        _ = await applications.CreateAsync(descriptor, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, new McpClientRegistered(clientId, clock.GetUtcNow().ToUnixTimeSeconds(), name,
            [.. descriptor.RedirectUris.Select(uri => uri.AbsoluteUri)], Grants, [ResponseTypes.Code], "none",
            $"{McpTokens.Scope} {Scopes.OfflineAccess}"));
    }

    /// <summary>The MCP clients the signed-in person allowed (the app's "Connections" screen).</summary>
    [HttpGet("api/account/mcp-connections")]
    [Authorize(AuthenticationSchemes = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(List<McpConnection>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Connections(CancellationToken cancellationToken)
    {
        if (SubjectOf(User) is not { } subject)
            return Unauthorized();

        var result = new List<McpConnection>();
        await foreach (var (authorization, application) in McpAuthorizationsAsync(subject, cancellationToken))
        {
            result.Add(new McpConnection(
                (await authorizations.GetIdAsync(authorization, cancellationToken))!,
                await applications.GetDisplayNameAsync(application, cancellationToken) ?? "MCP",
                await authorizations.GetCreationDateAsync(authorization, cancellationToken)));
        }

        return Ok(result.OrderByDescending(c => c.ConnectedAt).ToList());
    }

    /// <summary>
    /// Ends a connection: the authorization and its tokens are revoked (a refresh token stops working at once; an access
    /// token already issued lasts until it expires, one hour at most).
    /// </summary>
    [HttpDelete("api/account/mcp-connections/{id}")]
    [Authorize(AuthenticationSchemes = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Disconnect(string id, CancellationToken cancellationToken)
    {
        if (SubjectOf(User) is not { } subject)
            return Unauthorized();

        await foreach (var (authorization, _) in McpAuthorizationsAsync(subject, cancellationToken))
        {
            if (await authorizations.GetIdAsync(authorization, cancellationToken) != id)
                continue;

            // one by one rather than in bulk: few tokens per connection, and it works on every EF provider
            await foreach (var token in tokens.FindByAuthorizationIdAsync(id, cancellationToken))
                _ = await tokens.TryRevokeAsync(token, cancellationToken);
            _ = await authorizations.TryRevokeAsync(authorization, cancellationToken);
            return NoContent();
        }

        return NotFound();
    }

    private async IAsyncEnumerable<(object Authorization, object Application)> McpAuthorizationsAsync(string subject,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var authorization in authorizations.FindBySubjectAsync(subject, cancellationToken))
        {
            if (!await authorizations.HasStatusAsync(authorization, Statuses.Valid, cancellationToken)
                || await authorizations.GetApplicationIdAsync(authorization, cancellationToken) is not { } applicationId
                || await applications.FindByIdAsync(applicationId, cancellationToken) is not { } application
                || !McpTokens.IsMcpClient(await applications.GetClientIdAsync(application, cancellationToken)))
                continue;

            yield return (authorization, application);
        }
    }

    private static string? SubjectOf(ClaimsPrincipal user) => user.FindFirst(Claims.Subject)?.Value;

    /// <summary>The name shown on the consent screen and in the connections: plain text, short.</summary>
    internal static string NameOf(string? clientName)
    {
        var name = new string((clientName ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (name.Length == 0)
            return "MCP client";
        return name.Length > 60 ? name[..60] : name;
    }
}

/// <summary>Registrations are anonymous: one window for all callers, against filling the client table.</summary>
public static class McpRegistrationRateLimits
{
    public const string Policy = "mcp-registration";

    public static IServiceCollection AddMcpRegistrationRateLimits(this IServiceCollection services)
    {
        services.AddRateLimiter(options => options.RejectionStatusCode = StatusCodes.Status429TooManyRequests);
        services.AddOptions<RateLimiterOptions>()
            .Configure<IConfiguration, IHostEnvironment, IOptions<McpClientOptions>>((options, configuration, environment, mcp) =>
            {
                var testSupport = TestSupportAttribute.IsEnabled(configuration, environment);
                var limits = mcp.Value;
                options.AddPolicy(Policy, _ => testSupport
                    ? RateLimitPartition.GetNoLimiter("test-support")
                    : RateLimitPartition.GetFixedWindowLimiter("all", _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(limits.RegistrationPermitLimit, 1),
                        Window = TimeSpan.FromMinutes(Math.Max(limits.RegistrationWindowMinutes, 1)),
                        QueueLimit = 0,
                        AutoReplenishment = true,
                    }));
            });
        return services;
    }
}
