namespace Andor.Identity.RestApi.Controllers;

using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Andor.Authentication.Jwt;
using Andor.Foundation.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

/// <summary>Configuration section <c>Mcp</c> of Identity (docs/docs/domains/mcp.md).</summary>
public sealed class McpClientOptions
{
    public const string SectionName = "Mcp";

    /// <summary>
    /// Exact redirect URIs a client may register: the hosted MCP clients Lemven works with (Claude, ChatGPT, VS Code
    /// Web, Cursor, Google Antigravity). A client that cannot send the code anywhere else cannot be used to steal one.
    /// </summary>
    public string[] RedirectUris { get; set; } =
    [
        "https://claude.ai/api/mcp/auth_callback",
        "https://claude.com/api/mcp/auth_callback",
        "https://chatgpt.com/connector_platform_oauth_redirect",
        "https://vscode.dev/redirect",
        "https://www.cursor.com/agents/mcp/oauth/callback",
        "cursor://anysphere.cursor-mcp/oauth/callback",
        "https://antigravity.google/oauth-callback",
        "https://antigravity.google.com/oauth/callback",
    ];

    /// <summary>
    /// HTTPS redirect URI prefixes allowed for providers that issue a per-connection callback path (e.g. ChatGPT's
    /// fallback callback). Checked on the normalized absolute URI without userinfo, query traversal or fragments.
    /// </summary>
    public string[] RedirectUriPrefixes { get; set; } =
    [
        "https://chatgpt.com/connector/oauth/",
    ];

    /// <summary>
    /// Allows RFC 8252 native/CLI loopback callbacks (<c>http://127.0.0.1:&lt;port&gt;/...</c> and
    /// <c>http://localhost:&lt;port&gt;/...</c>) used by Claude Code, VS Code, Cursor Desktop, Gemini CLI and Windsurf.
    /// </summary>
    public bool AllowLoopbackRedirects { get; set; } = true;

    /// <summary>The MCP URLs people paste in their AI assistant (e.g. https://api.lemven.com/accounts/mcp).</summary>
    public string[] Resources { get; set; } = [];

    /// <summary>Registrations per window, for all callers together.</summary>
    public int RegistrationPermitLimit { get; set; } = 60;

    public int RegistrationWindowMinutes { get; set; } = 60;
}

/// <summary>RFC 7591 registration request (the fields Lemven reads).</summary>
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
    [property: JsonPropertyName("scope")] string Scope)
{
    /// <summary>Only for a confidential client: its own secret, made for this registration and shown only here.</summary>
    [JsonPropertyName("client_secret")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ClientSecret { get; init; }

    /// <summary>0: the secret does not expire (the connection ends when the person ends it).</summary>
    [JsonPropertyName("client_secret_expires_at")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? ClientSecretExpiresAt { get; init; }
}

public sealed record McpRegistrationError(
    [property: JsonPropertyName("error")] string Error,
    [property: JsonPropertyName("error_description")] string Description);

/// <summary>An MCP client the person allowed into their accounts.</summary>
public sealed record McpConnection(string Id, string ClientName, DateTimeOffset? ConnectedAt);

/// <summary>
/// Dynamic client registration for MCP clients (RFC 7591): Claude registers itself when the person adds the Lemven
/// connector, so nobody copies a client id or secret. A registered client is public (PKCE only) or, when it asks for
/// it, confidential with a secret of its own made here (never shared between clients). Either way it can only send codes
/// to <see cref="McpClientOptions.RedirectUris"/>, must use PKCE and only gets the MCP scopes (reading, and changing
/// movements); each person still has to sign in and allow it on the consent screen.
/// </summary>
[ApiController]
public sealed class McpClientsController(
    IOpenIddictApplicationManager applications,
    IOpenIddictAuthorizationManager authorizations,
    IOpenIddictTokenManager tokens,
    IOptions<McpClientOptions> options,
    TimeProvider clock,
    ILogger<McpClientsController> logger) : ControllerBase
{
    public const string RegistrationPath = "connect/register";

    private static readonly string[] Grants = [GrantTypes.AuthorizationCode, GrantTypes.RefreshToken];

    private static readonly string[] SecretMethods = [ClientAuthenticationMethods.ClientSecretPost, ClientAuthenticationMethods.ClientSecretBasic];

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
        if (redirects.Length == 0 || redirects.Any(uri => !IsAllowedRedirectUri(uri, options.Value)))
            return Refuse(registration, "invalid_redirect_uri", "Only the redirect URIs of the supported MCP clients can be registered.");

        var method = registration!.TokenEndpointAuthMethod ?? ClientAuthenticationMethods.None;
        if (method != ClientAuthenticationMethods.None && !SecretMethods.Contains(method))
            return Refuse(registration, "invalid_client_metadata",
                "token_endpoint_auth_method must be none, client_secret_post or client_secret_basic.");

        // the server may narrow the metadata it registers (RFC 7591 section 3.2.1): authorization code with refresh tokens,
        // whatever else was asked; only a client that cannot use the code at all is refused
        if (registration.GrantTypes is { Length: > 0 } grants && !grants.Contains(GrantTypes.AuthorizationCode)
            || registration.ResponseTypes is { Length: > 0 } types && !types.Contains(ResponseTypes.Code))
            return Refuse(registration, "invalid_client_metadata", "Only the authorization code (with refresh tokens) can be used.");

        var name = NameOf(registration.ClientName);
        var clientId = McpTokens.ClientIdPrefix + Guid.NewGuid().ToString("N");
        var secret = method == ClientAuthenticationMethods.None ? null : NewSecret();
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = clientId,
            ClientType = secret is null ? ClientTypes.Public : ClientTypes.Confidential,
            ClientSecret = secret,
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
                Permissions.Prefixes.Scope + McpTokens.WriteScope,
                Permissions.Prefixes.Scope + McpTokens.PlanningScope,
                Permissions.Prefixes.Scope + Scopes.OfflineAccess,
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange },
        };
        foreach (var uri in redirects.Distinct(StringComparer.Ordinal))
            _ = descriptor.RedirectUris.Add(new Uri(uri));

        _ = await applications.CreateAsync(descriptor, cancellationToken);
        logger.LogInformation("MCP client {ClientId} ({ClientName}) registered, token endpoint auth {Method}.", clientId, name, method);
        return StatusCode(StatusCodes.Status201Created, new McpClientRegistered(clientId, clock.GetUtcNow().ToUnixTimeSeconds(), name,
            [.. descriptor.RedirectUris.Select(uri => uri.AbsoluteUri)], Grants, [ResponseTypes.Code], method,
            $"{McpTokens.Scope} {McpTokens.WriteScope} {McpTokens.PlanningScope} {Scopes.OfflineAccess}")
        {
            ClientSecret = secret,
            ClientSecretExpiresAt = secret is null ? null : 0,
        });
    }

    /// <summary>A refused registration, logged with what was asked (the request has no secret), to find out what a client sends.</summary>
    private BadRequestObjectResult Refuse(McpClientRegistration? registration, string error, string description)
    {
        logger.LogWarning(
            "MCP client registration refused ({Error}): redirect_uris {RedirectUris}, token_endpoint_auth_method {Method}, grant_types {Grants}, response_types {Types}, client_name {Name}.",
            error, string.Join(' ', registration?.RedirectUris ?? []), registration?.TokenEndpointAuthMethod,
            string.Join(' ', registration?.GrantTypes ?? []), string.Join(' ', registration?.ResponseTypes ?? []),
            NameOf(registration?.ClientName));
        return BadRequest(new McpRegistrationError(error, description));
    }

    private static string NewSecret() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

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

    public static bool IsAllowedRedirectUri(string? raw, McpClientOptions opts)
    {
        if (string.IsNullOrWhiteSpace(raw) || !Uri.TryCreate(raw, UriKind.Absolute, out var uri))
            return false;

        if (!string.IsNullOrEmpty(uri.Fragment) || !string.IsNullOrEmpty(uri.UserInfo))
            return false;

        if (opts.RedirectUris.Contains(raw, StringComparer.Ordinal))
            return true;

        if (uri.Scheme == Uri.UriSchemeHttps
            && opts.RedirectUriPrefixes.Any(prefix => uri.AbsoluteUri.StartsWith(prefix, StringComparison.Ordinal)))
            return true;

        if (opts.AllowLoopbackRedirects
            && uri.Scheme == Uri.UriSchemeHttp
            && (uri.Host.Equals("127.0.0.1", StringComparison.Ordinal) || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)))
            return true;

        return false;
    }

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
