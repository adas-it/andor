namespace Andor.Identity.RestApi.Controllers;

using System.Security.Claims;
using Andor.Authentication.Jwt;
using Andor.Identity.Application;
using Andor.Identity.Domain;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

[AllowAnonymous]
[Route("connect")]
public class ConnectController(
    UserGroupService groups,
    IOpenIddictApplicationManager applications,
    IOpenIddictAuthorizationManager authorizations) : Controller
{
    [HttpGet("authorize")]
    public async Task<IActionResult> Authorize()
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("OpenIddict server request not found.");

        // Check if the user is already signed in via the session cookie.
        var result = await HttpContext.AuthenticateAsync(AccountAuthentication.SessionScheme);
        if (!result.Succeeded)
        {
            // Not authenticated — redirect to the login page, preserving the full authorize query string.
            return RedirectToAction("Login", "Account",
                new { returnUrl = Request.PathBase + Request.Path + Request.QueryString });
        }

        // An MCP client (Claude) gets into the person's accounts: they allow it once on the consent screen (again when it
        // asks for more than they allowed).
        if (McpTokens.IsMcpClient(request.ClientId))
        {
            var (application, subject) = await McpPartiesAsync(request, result.Principal);
            var existing = await ValidMcpAuthorizationAsync(subject, application, McpScopes(request));
            return existing is null
                ? View("Consent", await ConsentAsync(request, application))
                : await SignInMcpAsync(request, result.Principal, existing);
        }

        // Groups are read from the database, not from the session cookie, so a membership change is picked up
        // by the next authorization even for a browser that is still signed in.
        var currentGroups = Guid.TryParse(result.Principal.FindFirst(Claims.Subject)?.Value, out var userId)
            ? await groups.GetGroupNamesAsync(userId, HttpContext.RequestAborted)
            : Array.Empty<string>();

        var identity = new ClaimsIdentity(
            result.Principal.Claims.Where(claim => claim.Type != AccountAuthentication.SecurityStampClaim
                && claim.Type != Claims.Role
                && claim.Type != IdentityGroups.ClaimType),
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
            Claims.Name,
            Claims.Role);
        GroupClaims.Replace(identity, currentGroups);
        // Fixed to "TenantA" for every user until multi-tenant signup exists (same as the password grant).
        identity.AddClaim(new Claim("tenant_id", "TenantA"));

        var principal = new ClaimsPrincipal(identity);
        principal.SetScopes(request.GetScopes());
        principal.SetDestinations(claim => claim.Type switch
        {
            Claims.Subject
                or Claims.Name
                or Claims.PreferredUsername
                or Claims.Email
                or Claims.Role
                or IdentityGroups.ClaimType
                or AccountAuthentication.GroupIdClaim
                or AccountAuthentication.GroupNameClaim
                or AccountAuthentication.AuthenticationMethodClaim
                => [Destinations.AccessToken, Destinations.IdentityToken],
            "tenant_id" => [Destinations.AccessToken],
            _ => [],
        });

        return SignIn(principal, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    /// <summary>The answer of the consent screen of an MCP client.</summary>
    [HttpPost("authorize")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Consent()
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("OpenIddict server request not found.");
        var result = await HttpContext.AuthenticateAsync(AccountAuthentication.SessionScheme);
        if (!result.Succeeded || !McpTokens.IsMcpClient(request.ClientId))
            return Forbid(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);

        if (!Request.HasFormContentType || !Request.Form.ContainsKey("submit.Accept"))
            return Forbid(new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.AccessDenied,
                [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "The person did not allow the connection.",
            }), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);

        var (application, subject) = await McpPartiesAsync(request, result.Principal);
        var scopes = McpScopes(request);
        var authorization = await ValidMcpAuthorizationAsync(subject, application, scopes)
            ?? await authorizations.CreateAsync(
                McpIdentity(request, result.Principal), subject, (await applications.GetIdAsync(application))!,
                AuthorizationTypes.Permanent, scopes);
        return await SignInMcpAsync(request, result.Principal, authorization);
    }

    /// <summary>
    /// Reading, what is planned and changing things when the client asks for them, and a refresh token so the connection
    /// lasts until the person ends it.
    /// </summary>
    private static System.Collections.Immutable.ImmutableArray<string> McpScopes(OpenIddictRequest request)
        =>
        [
            McpTokens.Scope,
            .. request.HasScope(McpTokens.WriteScope) ? [McpTokens.WriteScope] : Array.Empty<string>(),
            .. request.HasScope(McpTokens.PlanningScope) ? [McpTokens.PlanningScope] : Array.Empty<string>(),
            Scopes.OfflineAccess,
        ];

    private async Task<(object Application, string Subject)> McpPartiesAsync(OpenIddictRequest request, ClaimsPrincipal user)
    {
        var application = await applications.FindByClientIdAsync(request.ClientId!)
            ?? throw new InvalidOperationException("The client application cannot be found.");
        var subject = user.FindFirst(Claims.Subject)?.Value
            ?? throw new InvalidOperationException("The session has no subject.");
        return (application, subject);
    }

    private async Task<object?> ValidMcpAuthorizationAsync(string subject, object application,
        System.Collections.Immutable.ImmutableArray<string> scopes)
    {
        var client = await applications.GetIdAsync(application);
        return await authorizations.FindAsync(subject, client, Statuses.Valid, AuthorizationTypes.Permanent, scopes)
            .FirstOrDefaultAsync();
    }

    private async Task<McpConsentViewModel> ConsentAsync(OpenIddictRequest request, object application)
        => new(
            await applications.GetDisplayNameAsync(application) ?? "MCP client",
            McpConsentViewModel.TextsFor(Request.Headers.AcceptLanguage.ToString(), request.HasScope(McpTokens.WriteScope),
                request.HasScope(McpTokens.PlanningScope)),
            [.. request.GetParameters().Select(p => new KeyValuePair<string, string>(p.Key, p.Value.ToString() ?? string.Empty))]);

    /// <summary>
    /// The person's id, name and e-mail only: no groups or roles, so an administrator's token given to Claude carries
    /// no administration rights. The audience <see cref="McpTokens.Audience"/> makes every API but the MCP endpoint
    /// refuse it; the resource the client named (RFC 8707, the MCP URL) is kept too, so the token request matches it.
    /// </summary>
    private static ClaimsIdentity McpIdentity(OpenIddictRequest request, ClaimsPrincipal user)
    {
        var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Name, Claims.Role);
        foreach (var type in new[] { Claims.Subject, Claims.Name, Claims.Email })
        {
            if (user.FindFirst(type)?.Value is { } value)
                identity.AddClaim(new Claim(type, value));
        }

        identity.AddClaim(new Claim("tenant_id", "TenantA"));
        identity.SetScopes(McpScopes(request));
        identity.SetResources([McpTokens.Audience, .. request.GetResources()
            .Where(resource => Uri.TryCreate(resource, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            .Take(3)]);
        identity.SetDestinations(_ => [Destinations.AccessToken]);
        return identity;
    }

    private async Task<IActionResult> SignInMcpAsync(OpenIddictRequest request, ClaimsPrincipal user, object authorization)
    {
        var identity = McpIdentity(request, user);
        identity.SetAuthorizationId(await authorizations.GetIdAsync(authorization));
        return SignIn(new ClaimsPrincipal(identity), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    [HttpGet("logout")]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(AccountAuthentication.PasswordChangeScheme);
        await HttpContext.SignOutAsync(AccountAuthentication.MfaPendingScheme);
        await HttpContext.SignOutAsync(AccountAuthentication.SessionScheme);

        // OpenIddict validates post_logout_redirect_uri against the client registration and redirects there.
        return SignOut(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }
}
