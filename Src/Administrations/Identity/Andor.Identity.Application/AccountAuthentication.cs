using Andor.Identity.Domain;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Andor.Identity.Application;

/// <summary>Cookie schemes of the interactive sign-in: the session plus short-lived pending steps.</summary>
public static class AccountAuthentication
{
    /// <summary>Signed-in browser session used by the OpenIddict authorization endpoint.</summary>
    public const string SessionScheme = "Cookie";

    /// <summary>Password verified, a forced password change is still required.</summary>
    public const string PasswordChangeScheme = "PasswordChange";

    /// <summary>Password verified, the TOTP challenge or enrollment is still required.</summary>
    public const string MfaPendingScheme = "MfaPending";

    public const string SecurityStampClaim = "urn:andor:security-stamp";
    public const string ReturnUrlClaim = "urn:andor:identity:return-url";
    public const string GroupIdClaim = "urn:andor:group-id";
    public const string GroupNameClaim = "urn:andor:group-name";
    public const string AuthenticationMethodClaim = "amr";

    public static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan PendingLifetime = TimeSpan.FromMinutes(10);

    public static AuthenticationBuilder AddAccountAuthentication(this IServiceCollection services)
    {
        return services
            .AddAuthentication(options =>
            {
                options.DefaultScheme = SessionScheme;
                options.DefaultChallengeScheme = SessionScheme;
            })
            .AddCookie(SessionScheme, options =>
            {
                options.Cookie.Name = "andor.identity.session";
                options.LoginPath = "/account/login";
                options.ExpireTimeSpan = SessionLifetime;
                options.SlidingExpiration = true;
                ConfigureCookie(options);
            })
            .AddCookie(PasswordChangeScheme, options =>
            {
                options.Cookie.Name = "andor.identity.password-change";
                options.Cookie.Path = "/account";
                options.ExpireTimeSpan = PendingLifetime;
                options.SlidingExpiration = false;
                ConfigureCookie(options);
            })
            .AddCookie(MfaPendingScheme, options =>
            {
                options.Cookie.Name = "andor.identity.mfa";
                options.Cookie.Path = "/account";
                options.ExpireTimeSpan = PendingLifetime;
                options.SlidingExpiration = false;
                ConfigureCookie(options);
            });
    }

    private static void ConfigureCookie(CookieAuthenticationOptions options)
    {
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Events.OnValidatePrincipal = ValidateSecurityStampAsync;
    }

    /// <summary>Ends every cookie whose user was disabled, locked out or had credentials changed since it was issued.</summary>
    private static async Task ValidateSecurityStampAsync(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        var accounts = context.HttpContext.RequestServices.GetRequiredService<AccountService>();
        var user = Guid.TryParse(principal?.FindFirst(Claims.Subject)?.Value, out var userId)
            ? await accounts.FindByIdAsync(userId, context.HttpContext.RequestAborted)
            : null;

        if (!IsCurrent(user, principal?.FindFirst(SecurityStampClaim)?.Value))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(context.Scheme.Name);
        }
    }

    public static bool IsCurrent(ApplicationUser? user, string? stamp)
        => user is not null
            && user.Enabled
            && !user.IsLockedOut(DateTime.UtcNow)
            && string.Equals(user.SecurityStamp, stamp, StringComparison.Ordinal);

    public static ClaimsPrincipal CreateSessionPrincipal(
        ApplicationUser user, bool mfaVerified, string? authenticationMethod = null)
    {
        ArgumentNullException.ThrowIfNull(user);
        var identity = new ClaimsIdentity(SessionScheme, Claims.Name, Claims.Role);
        identity.AddClaim(new Claim(Claims.Subject, user.Id.ToString("D")));
        identity.AddClaim(new Claim(Claims.Name, user.FullName ?? user.UserName));
        identity.AddClaim(new Claim(Claims.PreferredUsername, user.UserName));
        if (!string.IsNullOrWhiteSpace(user.Email))
            identity.AddClaim(new Claim(Claims.Email, user.Email));
        foreach (var group in user.GetGroupNames())
        {
            identity.AddClaim(new Claim(Claims.Role, group));
            identity.AddClaim(new Claim(IdentityGroups.ClaimType, group));
        }

        identity.AddClaim(new Claim(GroupIdClaim, user.Group));
        identity.AddClaim(new Claim(GroupNameClaim, user.Group));
        identity.AddClaim(new Claim(AuthenticationMethodClaim, authenticationMethod ?? (mfaVerified ? "mfa" : "pwd")));
        identity.AddClaim(new Claim(SecurityStampClaim, user.SecurityStamp));
        return new ClaimsPrincipal(identity);
    }

    public static ClaimsPrincipal CreatePendingPrincipal(
        string scheme, ApplicationUser user, string returnUrl, bool mfaVerified)
    {
        ArgumentNullException.ThrowIfNull(user);
        var identity = new ClaimsIdentity(scheme, Claims.Name, Claims.Role);
        identity.AddClaim(new Claim(Claims.Subject, user.Id.ToString("D")));
        identity.AddClaim(new Claim(Claims.Name, user.UserName));
        identity.AddClaim(new Claim(SecurityStampClaim, user.SecurityStamp));
        identity.AddClaim(new Claim(ReturnUrlClaim, returnUrl));
        identity.AddClaim(new Claim(AuthenticationMethodClaim, mfaVerified ? "mfa" : "pwd"));
        return new ClaimsPrincipal(identity);
    }
}
