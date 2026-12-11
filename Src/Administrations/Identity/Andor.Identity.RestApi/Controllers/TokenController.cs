namespace Andor.Identity.RestApi.Controllers;

using System.Security.Claims;
using Andor.Identity.Application;
using Andor.Identity.Domain;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

[ApiController]
[Route("connect")]
public class TokenController : ControllerBase
{
    private readonly AccountService _accounts;
    private readonly UserGroupService _groups;
    private readonly IOpenIddictApplicationManager _applicationManager;
    private readonly SignInIpLimiter? _signInLimiter;
    private readonly TotpMfaService? _mfa;

    public TokenController(AccountService accounts, UserGroupService groups, IOpenIddictApplicationManager applicationManager,
        SignInIpLimiter? signInLimiter = null, TotpMfaService? mfa = null)
    {
        _mfa = mfa;
        _signInLimiter = signInLimiter;
        _accounts = accounts;
        _groups = groups;
        _applicationManager = applicationManager;
    }

    [HttpPost("token")]
    public async Task<IActionResult> Exchange()
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("OpenIddict server request not found.");

        if (request.IsPasswordGrantType())
            return await HandlePasswordFlow(request);

        if (request.IsAuthorizationCodeGrantType() || request.IsRefreshTokenGrantType())
            return await HandleAuthorizationCodeFlow(Andor.Authentication.Jwt.McpTokens.IsMcpClient(request.ClientId));

        if (request.IsClientCredentialsGrantType())
            return await HandleClientCredentialsFlow(request);

        return BadRequest(new { error = "unsupported_grant_type" });
    }

    private async Task<IActionResult> HandlePasswordFlow(OpenIddictRequest request)
    {
        if (_signInLimiter?.TryAcquire(HttpContext) == false)
            return StatusCode(StatusCodes.Status429TooManyRequests);

        var (status, user) = await _accounts.CheckPasswordAsync(request.Username, request.Password, HttpContext.RequestAborted);
        if (status != PasswordCheckStatus.Succeeded || user is null)
            return BadRequest(new { error = "invalid_grant", error_description = "The user name or password is invalid." });

        // This grant cannot carry the interactive steps; those users must sign in through /connect/authorize.
        if (user.MustChangePassword)
            return BadRequest(new { error = "invalid_grant", error_description = "The password must be changed before signing in." });

        if (user.MfaEnabled && await CheckSecondFactorAsync(request, user) is { } refusal)
            return refusal;

        await _accounts.CompleteSignInAsync(user, HttpContext.RequestAborted);

        var identity = new ClaimsIdentity(
            authenticationType: TokenValidationParameters.DefaultAuthenticationType,
            nameType: Claims.Name,
            roleType: Claims.Role);

        identity.AddClaim(Claims.Subject, user.Id.ToString());
        identity.AddClaim(Claims.Name, user.UserName);
        // Same as the authorization code flow: Accounts finds and answers invites sent to this address by it.
        if (!string.IsNullOrWhiteSpace(user.Email))
            identity.AddClaim(Claims.Email, user.Email);
        // Every group of the account: the role claims drive [Authorize(Roles)], "groups" is the documented claim.
        // Both are read at issuance, so they are only as fresh as the token (see the ADR on groups).
        GroupClaims.Replace(identity, user.GetGroupNames(), Destinations.AccessToken);
        // Fixed to "TenantA" for every user until multi-tenant signup exists.
        identity.AddClaim("tenant_id", "TenantA");

        // Coarse-grained group claim only: resource APIs resolve fine-grained permissions
        // for the group server-side, so a permission change never requires re-issuing tokens.
        foreach (var claim in identity.Claims)
        {
            claim.SetDestinations(Destinations.AccessToken);
        }

        // Without a destination, so it travels only inside the refresh token: renewing fails once the stamp changes
        // (password change or reset, sessions revoked).
        identity.AddClaim(new Claim(AccountAuthentication.SecurityStampClaim, user.SecurityStamp));

        var principal = new ClaimsPrincipal(identity);
        principal.SetScopes(Scopes.OpenId, Scopes.Email, Scopes.Profile);
        // A refresh token only for the client that asks for it (and is permitted to: OpenIddict checks that first).
        if (request.HasScope(Scopes.OfflineAccess))
            principal.SetScopes(Scopes.OpenId, Scopes.Email, Scopes.Profile, Scopes.OfflineAccess);

        return SignIn(principal, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    /// <summary>
    /// A user with two-step verification sends the authenticator (or a recovery) code in <c>mfa_code</c>. Without it the
    /// answer is <c>mfa_required</c>, so the client can ask; a wrong one counts towards the lockout like a wrong password.
    /// Null when the code was accepted.
    /// </summary>
    private async Task<IActionResult?> CheckSecondFactorAsync(OpenIddictRequest request, ApplicationUser user)
    {
        if (_accounts.Options.Mfa.BlockPasswordGrantWhenEnabled || _mfa is null)
            return BadRequest(new { error = "invalid_grant", error_description = "Multi-factor authentication is required." });

        var code = (string?)request.GetParameter("mfa_code");
        if (string.IsNullOrWhiteSpace(code))
            return BadRequest(new { error = "mfa_required", error_description = "Enter the code of your authenticator app." });

        if (_mfa.Verify(user, code))
            return null;

        await _accounts.RecordFailureAsync(user, HttpContext.RequestAborted);
        return BadRequest(new { error = "invalid_mfa_code", error_description = "The code is invalid or expired." });
    }

    /// <param name="mcp">An MCP client (Claude): its tokens never carry groups, so no administration rights.</param>
    private async Task<IActionResult> HandleAuthorizationCodeFlow(bool mcp = false)
    {
        // Retrieve the claims principal stored in the authorization code.
        var result = await HttpContext.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);

        if (!result.Succeeded)
            return BadRequest(new { error = "invalid_grant", error_description = "The authorization code is invalid." });

        var principal = result.Principal;

        // The account may have been disabled or locked since the code or refresh token was issued.
        var user = Guid.TryParse(principal.GetClaim(Claims.Subject), out var userId)
            ? await _accounts.FindByIdAsync(userId, HttpContext.RequestAborted)
            : null;
        if (user is null || !user.Enabled || user.IsLockedOut(DateTime.UtcNow))
            return BadRequest(new { error = "invalid_grant", error_description = "The account is no longer active." });

        if (principal.GetClaim(AccountAuthentication.SecurityStampClaim) is { } stamp
            && !string.Equals(stamp, user.SecurityStamp, StringComparison.Ordinal))
            return BadRequest(new { error = "invalid_grant", error_description = "The session was ended. Sign in again." });

        // Authorization code and refresh token redemption re-read the groups, so renewing a token picks up changes.
        if (!mcp && principal.Identity is ClaimsIdentity ticketIdentity)
            GroupClaims.Replace(
                ticketIdentity, await _groups.GetGroupNamesAsync(user.Id, HttpContext.RequestAborted),
                Destinations.AccessToken, Destinations.IdentityToken);

        return SignIn(principal, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private async Task<IActionResult> HandleClientCredentialsFlow(OpenIddictRequest request)
    {
        // The client itself was already authenticated (client_id + secret) by OpenIddict's own
        // token-endpoint pipeline before this action runs — same trust boundary the password flow
        // above relies on for authorization codes. This only needs to look the client up to grant
        // it the scopes it's actually permitted, not re-verify its identity.
        var application = await _applicationManager.FindByClientIdAsync(request.ClientId!)
            ?? throw new InvalidOperationException("The client application details cannot be found.");

        var identity = new ClaimsIdentity(
            authenticationType: TokenValidationParameters.DefaultAuthenticationType,
            nameType: Claims.Name,
            roleType: Claims.Role);

        identity.AddClaim(Claims.Subject, request.ClientId!);
        identity.AddClaim(Claims.Name, (await _applicationManager.GetDisplayNameAsync(application)) ?? request.ClientId!);

        foreach (var claim in identity.Claims)
        {
            claim.SetDestinations(Destinations.AccessToken);
        }

        var principal = new ClaimsPrincipal(identity);

        // Only grant scopes this specific client was registered with
        // (Permissions.Prefixes.Scope + "…") — a client can't request its way into a scope nobody
        // gave it, regardless of what it asks for.
        var grantedScopes = new List<string>();

        foreach (var scope in request.GetScopes())
        {
            if (await _applicationManager.HasPermissionAsync(application, Permissions.Prefixes.Scope + scope))
            {
                grantedScopes.Add(scope);
            }
        }

        principal.SetScopes(grantedScopes);

        return SignIn(principal, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }
}
