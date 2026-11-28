namespace Andor.Identity.RestApi.Controllers;

using System.Security.Claims;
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
public class ConnectController(UserGroupService groups) : Controller
{
    [HttpGet("/connect/authorize")]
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

        // Groups are read from the database, not from the session cookie, so a membership change is picked up
        // by the next authorization even for a browser that is still signed in.
        var currentGroups = Guid.TryParse(result.Principal!.FindFirst(Claims.Subject)?.Value, out var userId)
            ? await groups.GetGroupNamesAsync(userId, HttpContext.RequestAborted)
            : Array.Empty<string>();

        var identity = new ClaimsIdentity(
            result.Principal!.Claims.Where(claim => claim.Type != AccountAuthentication.SecurityStampClaim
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

    [HttpGet("/connect/logout")]
    [HttpPost("/connect/logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(AccountAuthentication.PasswordChangeScheme);
        await HttpContext.SignOutAsync(AccountAuthentication.MfaPendingScheme);
        await HttpContext.SignOutAsync(AccountAuthentication.SessionScheme);

        // OpenIddict validates post_logout_redirect_uri against the client registration and redirects there.
        return SignOut(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }
}
