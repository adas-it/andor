using Microsoft.AspNetCore.WebUtilities;
using Andor.Authentication.Jwt;
namespace Andor.Identity.RestApi.Controllers;

using System.Security.Claims;
using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Admin.SharedUi.SignIn;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

/// <summary>
/// Interactive sign-in: password, then (as configured) TOTP challenge, forced password change and TOTP enrollment.
/// Each intermediate step lives in its own short-lived cookie; only the final step issues the session cookie
/// that <see cref="ConnectController"/> turns into OpenID Connect tokens.
/// </summary>
[Route("account")]
[AllowAnonymous]
public sealed class AccountController(
    AccountService accounts,
    TotpMfaService mfa,
    IAntiforgery antiforgery,
    IOpenIddictApplicationManager applications,
    ExternalSignInService externalSignIn,
    ExternalProviderRegistry providerRegistry,
    IConfiguration configuration,
    IPasswordResetSender passwordReset) : Controller
{
    private const int MaximumFormSize = 16_384;

    [HttpGet("login")]
    public async Task<IActionResult> Login(
        [FromQuery] string? returnUrl, [FromQuery] bool externalError, CancellationToken cancellationToken)
    {
        var safeReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : Url.Content("~/");
        if (User.Identity?.IsAuthenticated == true)
            return LocalRedirect(safeReturnUrl);

        return LoginView(await LoginModelAsync(safeReturnUrl, false, null, externalError, cancellationToken));
    }

    [HttpPost("login")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(SignInRateLimits.IpPolicy)]
    [RequestSizeLimit(MaximumFormSize)]
    public async Task<IActionResult> Login(
        [FromForm] string? username,
        [FromForm] string? password,
        [FromForm] string? returnUrl,
        CancellationToken cancellationToken)
    {
        if (!Url.IsLocalUrl(returnUrl))
            return BadRequest();

        var (status, user) = await accounts.CheckPasswordAsync(username, password, cancellationToken);
        if (status != PasswordCheckStatus.Succeeded || user is null)
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            return LoginView(await LoginModelAsync(returnUrl, true, username, false, cancellationToken));
        }

        return await ContinueSignInAsync(user, returnUrl, mfaVerified: false, cancellationToken);
    }

    [HttpGet("forgot-password")]
    public IActionResult ForgotPassword([FromQuery] string? client)
        => passwordReset.IsAvailable
            ? ForgotView(new ProviderForgotPasswordViewModel(AntiForgeryToken(), false) { Client = LemvenClientOf(client) })
            : RedirectToLogin();

    [HttpPost("forgot-password")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(SignInRateLimits.IpPolicy)]
    [RequestSizeLimit(MaximumFormSize)]
    public async Task<IActionResult> ForgotPassword([FromForm] string? username, [FromForm] string? client, CancellationToken cancellationToken)
    {
        if (!passwordReset.IsAvailable)
            return RedirectToLogin();

        var lemven = LemvenClientOf(client);
        if (await accounts.CreatePasswordResetAsync(username, cancellationToken) is var (user, ticket))
            passwordReset.Send(user.Id, user.Email!, user.FullName, ticket, Request.Headers.AcceptLanguage.ToString(), lemven);

        // The same answer whether or not the account exists.
        return ForgotView(new ProviderForgotPasswordViewModel(AntiForgeryToken(), true) { Client = lemven });
    }

    [HttpGet("reset-password")]
    public IActionResult ResetPassword([FromQuery] Guid user, [FromQuery] string? ticket, [FromQuery] string? client)
    {
        PrivatePage();
        return ResetView(CreateResetModel(user, ticket, null, LemvenClientOf(client)));
    }

    [HttpPost("reset-password")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(SignInRateLimits.IpPolicy)]
    [RequestSizeLimit(MaximumFormSize)]
    public async Task<IActionResult> ResetPassword(
        [FromForm] Guid user,
        [FromForm] string? ticket,
        [FromForm] string? newPassword,
        [FromForm] string? confirmPassword,
        [FromForm] string? client,
        CancellationToken cancellationToken)
    {
        PrivatePage();
        var lemven = LemvenClientOf(client);
        string? error = null;
        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            error = ChangePasswordErrors.PasswordMismatch;
        }
        else
        {
            var result = await accounts.RecoverPasswordAsync(user, ticket, newPassword, cancellationToken);
            if (!result.Succeeded)
                error = result.Outcome == AccountOutcome.NotFound ? ChangePasswordErrors.InvalidLink : ChangePasswordErrors.From(result.Errors);
        }

        if (error is null)
        {
            // a Lemven person goes back to Lemven's landing page, not to the root of the identity service
            var back = lemven is null ? null : LandingUrl();
            return ResetView(CreateResetModel(user, null, null, lemven) with { Succeeded = true, ReturnUrl = back ?? Url.Content("~/account/login") });
        }

        Response.StatusCode = StatusCodes.Status400BadRequest;
        return ResetView(CreateResetModel(user, ticket, error, lemven));
    }

    [HttpGet("mfa")]
    public async Task<IActionResult> VerifyMfa(CancellationToken cancellationToken)
    {
        var (principal, user) = await GetPendingAsync(AccountAuthentication.MfaPendingScheme, cancellationToken);
        if (principal is null || user is null)
            return RedirectToLogin();
        if (!user.MfaEnabled)
            return RedirectToAction(nameof(EnrollMfa));

        NoStore();
        return View("Mfa", new ProviderMfaViewModel(AntiForgeryToken(), ReturnUrlOf(principal), null));
    }

    [HttpPost("mfa")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(SignInRateLimits.IpPolicy)]
    [RequestSizeLimit(MaximumFormSize)]
    public async Task<IActionResult> VerifyMfa([FromForm] string? code, CancellationToken cancellationToken)
    {
        var (principal, user) = await GetPendingAsync(AccountAuthentication.MfaPendingScheme, cancellationToken);
        if (principal is null || user is null || !user.MfaEnabled)
            return RedirectToLogin();

        if (!mfa.Verify(user, code))
        {
            await accounts.RecordFailureAsync(user, cancellationToken);
            if (!AccountAuthentication.IsCurrent(user, principal.FindFirst(AccountAuthentication.SecurityStampClaim)?.Value))
                return await AbandonPendingAsync(AccountAuthentication.MfaPendingScheme);

            Response.StatusCode = StatusCodes.Status400BadRequest;
            NoStore();
            return View("Mfa", new ProviderMfaViewModel(AntiForgeryToken(), ReturnUrlOf(principal), "InvalidCode"));
        }

        await accounts.SaveAsync(cancellationToken);
        await HttpContext.SignOutAsync(AccountAuthentication.MfaPendingScheme);
        return await ContinueSignInAsync(user, ReturnUrlOf(principal), mfaVerified: true, cancellationToken);
    }

    [HttpGet("mfa/enroll")]
    public async Task<IActionResult> EnrollMfa(CancellationToken cancellationToken)
    {
        var (principal, user) = await GetPendingAsync(AccountAuthentication.MfaPendingScheme, cancellationToken);
        if (principal is null || user is null)
            return RedirectToLogin();
        if (user.MfaEnabled)
            return RedirectToAction(nameof(VerifyMfa));

        var enrollment = mfa.BeginEnrollment(user)!;
        await accounts.SaveAsync(cancellationToken);
        NoStore();
        return View("MfaEnroll", CreateEnrollmentModel(principal, enrollment, null));
    }

    [HttpPost("mfa/enroll")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(SignInRateLimits.IpPolicy)]
    [RequestSizeLimit(MaximumFormSize)]
    public async Task<IActionResult> EnrollMfa([FromForm] string? code, CancellationToken cancellationToken)
    {
        var (principal, user) = await GetPendingAsync(AccountAuthentication.MfaPendingScheme, cancellationToken);
        if (principal is null || user is null || user.MfaEnabled)
            return RedirectToLogin();

        var recoveryCodes = mfa.CompleteEnrollment(user, code);
        if (recoveryCodes is null)
        {
            await accounts.RecordFailureAsync(user, cancellationToken);
            var enrollment = mfa.GetPendingEnrollment(user);
            if (enrollment is null
                || !AccountAuthentication.IsCurrent(user, principal.FindFirst(AccountAuthentication.SecurityStampClaim)?.Value))
                return await AbandonPendingAsync(AccountAuthentication.MfaPendingScheme);

            Response.StatusCode = StatusCodes.Status400BadRequest;
            NoStore();
            return View("MfaEnroll", CreateEnrollmentModel(principal, enrollment, "InvalidCode"));
        }

        await accounts.SaveAsync(cancellationToken);
        await HttpContext.SignOutAsync(AccountAuthentication.MfaPendingScheme);
        await SignInSessionAsync(user, mfaVerified: true, cancellationToken);
        NoStore();
        return View("MfaRecoveryCodes", new ProviderMfaRecoveryCodesViewModel(recoveryCodes, ReturnUrlOf(principal)));
    }

    [HttpGet("change-password")]
    public async Task<IActionResult> ChangePassword([FromQuery] string? returnUrl, CancellationToken cancellationToken)
    {
        var (pending, _) = await GetPendingAsync(AccountAuthentication.PasswordChangeScheme, cancellationToken);
        if (pending is not null)
            return View(CreateChangePasswordModel(true, ReturnUrlOf(pending), null, false));

        var safeReturnUrl = await SafeVoluntaryReturnUrlAsync(returnUrl, cancellationToken);
        if (User.Identity?.IsAuthenticated != true)
        {
            // Sign in first, then come back here (and still return to the page the person came from).
            var back = Url.Content("~/account/change-password")
                + (safeReturnUrl is null ? string.Empty : $"?returnUrl={Uri.EscapeDataString(safeReturnUrl)}");
            return RedirectToAction(nameof(Login), new { returnUrl = back });
        }

        return View(CreateChangePasswordModel(false, safeReturnUrl, null, false));
    }

    [HttpPost("change-password")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaximumFormSize)]
    public async Task<IActionResult> ChangePassword(
        [FromForm] string? currentPassword,
        [FromForm] string? newPassword,
        [FromForm] string? confirmPassword,
        [FromForm] string? returnUrl,
        CancellationToken cancellationToken)
    {
        var (pending, pendingUser) = await GetPendingAsync(AccountAuthentication.PasswordChangeScheme, cancellationToken);
        var forced = pending is not null;
        ApplicationUser? user;
        string? safeReturnUrl;
        bool mfaVerified;
        if (forced)
        {
            user = pendingUser;
            safeReturnUrl = ReturnUrlOf(pending!);
            mfaVerified = pending!.HasClaim(AccountAuthentication.AuthenticationMethodClaim, "mfa");
        }
        else
        {
            if (User.Identity?.IsAuthenticated != true)
                return RedirectToLogin();

            user = Guid.TryParse(User.FindFirst(Claims.Subject)?.Value, out var userId)
                ? await accounts.FindByIdAsync(userId, cancellationToken)
                : null;
            safeReturnUrl = await SafeVoluntaryReturnUrlAsync(returnUrl, cancellationToken);
            mfaVerified = User.HasClaim(AccountAuthentication.AuthenticationMethodClaim, "mfa");
        }

        if (user is null)
            return await AbandonPendingAsync(AccountAuthentication.PasswordChangeScheme);

        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
            return ChangePasswordFailed(forced, safeReturnUrl, ChangePasswordErrors.PasswordMismatch);

        var result = await accounts.ChangeOwnPasswordAsync(user, currentPassword, newPassword, forced, cancellationToken);
        if (!result.Succeeded)
            return ChangePasswordFailed(forced, safeReturnUrl, ChangePasswordErrors.From(result.Errors));

        // The new password rotated the security stamp: this browser continues, every other session ends.
        await HttpContext.SignOutAsync(AccountAuthentication.PasswordChangeScheme);
        if (forced)
            return await ContinueSignInAsync(user, safeReturnUrl!, mfaVerified, cancellationToken);

        await SignInSessionAsync(user, mfaVerified, cancellationToken);
        return View(new ProviderChangePasswordViewModel(false, safeReturnUrl, string.Empty, 0, false, null, true));
    }

    /// <summary>Moves a password-verified user to the next required step, or completes the sign-in.</summary>
    private async Task<IActionResult> ContinueSignInAsync(
        ApplicationUser user, string returnUrl, bool mfaVerified, CancellationToken cancellationToken)
    {
        if (user.MfaEnabled && !mfaVerified)
        {
            await SignInPendingAsync(AccountAuthentication.MfaPendingScheme, user, returnUrl, mfaVerified);
            return RedirectToAction(nameof(VerifyMfa));
        }

        if (user.MustChangePassword)
        {
            await SignInPendingAsync(AccountAuthentication.PasswordChangeScheme, user, returnUrl, mfaVerified);
            return RedirectToAction(nameof(ChangePassword));
        }

        if (!user.MfaEnabled && accounts.Options.IsMfaRequired(user))
        {
            await SignInPendingAsync(AccountAuthentication.MfaPendingScheme, user, returnUrl, mfaVerified);
            return RedirectToAction(nameof(EnrollMfa));
        }

        await SignInSessionAsync(user, mfaVerified, cancellationToken);
        return LocalRedirect(returnUrl);
    }

    private async Task SignInSessionAsync(ApplicationUser user, bool mfaVerified, CancellationToken cancellationToken)
    {
        await accounts.CompleteSignInAsync(user, cancellationToken);
        await HttpContext.SignOutAsync(AccountAuthentication.PasswordChangeScheme);
        await HttpContext.SignOutAsync(AccountAuthentication.MfaPendingScheme);
        await HttpContext.SignInAsync(
            AccountAuthentication.SessionScheme,
            AccountAuthentication.CreateSessionPrincipal(user, mfaVerified),
            new AuthenticationProperties { IsPersistent = false, AllowRefresh = true });
    }

    private async Task SignInPendingAsync(string scheme, ApplicationUser user, string returnUrl, bool mfaVerified)
    {
        await HttpContext.SignOutAsync(AccountAuthentication.SessionScheme);
        await HttpContext.SignOutAsync(scheme == AccountAuthentication.MfaPendingScheme
            ? AccountAuthentication.PasswordChangeScheme
            : AccountAuthentication.MfaPendingScheme);
        await HttpContext.SignInAsync(
            scheme,
            AccountAuthentication.CreatePendingPrincipal(scheme, user, returnUrl, mfaVerified),
            new AuthenticationProperties { IsPersistent = false, AllowRefresh = false });
    }

    /// <summary>Reads a pending step and re-checks the account; an outdated step is signed out.</summary>
    private async Task<(ClaimsPrincipal? Principal, ApplicationUser? User)> GetPendingAsync(
        string scheme, CancellationToken cancellationToken)
    {
        var result = await HttpContext.AuthenticateAsync(scheme);
        if (!result.Succeeded
            || !Guid.TryParse(result.Principal.FindFirst(Claims.Subject)?.Value, out var userId)
            || !Url.IsLocalUrl(result.Principal.FindFirst(AccountAuthentication.ReturnUrlClaim)?.Value))
            return (null, null);

        var user = await accounts.FindByIdAsync(userId, cancellationToken);
        if (!AccountAuthentication.IsCurrent(user, result.Principal.FindFirst(AccountAuthentication.SecurityStampClaim)?.Value))
        {
            await HttpContext.SignOutAsync(scheme);
            return (null, null);
        }

        return (result.Principal, user);
    }

    private async Task<IActionResult> AbandonPendingAsync(string scheme)
    {
        await HttpContext.SignOutAsync(scheme);
        return RedirectToLogin();
    }

    private static string ReturnUrlOf(ClaimsPrincipal principal)
        => principal.FindFirst(AccountAuthentication.ReturnUrlClaim)!.Value;

    private string AntiForgeryToken() => antiforgery.GetAndStoreTokens(HttpContext).RequestToken!;

    private async Task<ProviderLoginViewModel> LoginModelAsync(
        string returnUrl, bool signInFailed, string? username, bool externalSignInFailed, CancellationToken cancellationToken)
    {
        var enabled = await externalSignIn.EnabledProvidersAsync(cancellationToken);
        var providers = providerRegistry.GetAll()
            .Where(provider => enabled.Contains(provider.Key))
            .Select(provider => new SignInProvider { Key = provider.Key, Name = provider.Name })
            .ToArray();
        return new ProviderLoginViewModel(
            returnUrl, AntiForgeryToken(), signInFailed, username, externalSignInFailed, providers, passwordReset.IsAvailable);
    }

    /// <summary>Someone connecting Claude is a Lemven user and sees Lemven; everyone else, the admin sign-in.</summary>
    private ViewResult LoginView(ProviderLoginViewModel model)
        => View(IsMcpSignIn(model.ReturnUrl) ? "LoginLemven" : "Login", model);

    private static bool IsMcpSignIn(string returnUrl)
    {
        var query = returnUrl.IndexOf('?', StringComparison.Ordinal);
        return query >= 0
               && returnUrl[..query].EndsWith("/connect/authorize", StringComparison.OrdinalIgnoreCase)
               && QueryHelpers.ParseQuery(returnUrl[query..]).TryGetValue("client_id", out var client)
               && McpTokens.IsMcpClient(client.ToString());
    }

    private void NoStore() => Response.Headers.CacheControl = "no-store";

    private RedirectToActionResult RedirectToLogin() => RedirectToAction(nameof(Login));

    private ProviderMfaEnrollmentViewModel CreateEnrollmentModel(
        ClaimsPrincipal pending, MfaEnrollment enrollment, string? errorCode)
        => new(AntiForgeryToken(), enrollment.Secret, enrollment.ProvisioningUri, ReturnUrlOf(pending), errorCode);

    private ProviderChangePasswordViewModel CreateChangePasswordModel(
        bool forced, string? returnUrl, string? errorCode, bool succeeded)
    {
        var policy = accounts.Options.PasswordPolicy;
        return new ProviderChangePasswordViewModel(
            forced, returnUrl, AntiForgeryToken(), policy.MinimumLength, policy.RequireStrongPassword, errorCode, succeeded);
    }

    private ProviderChangePasswordViewModel CreateResetModel(Guid user, string? ticket, string? errorCode, string? client)
        => CreateChangePasswordModel(false, null, errorCode, false) with { ResetUser = user, ResetTicket = ticket ?? string.Empty, Client = client };

    /// <summary>The ids of the Lemven clients: <c>Identity:Lemven:ClientIds</c>, or the Kenobi client of <c>OpenIddictClients</c> (<c>kenobi</c>).</summary>
    private string[] LemvenClientIds()
        => configuration.GetSection("Identity:Lemven:ClientIds").Get<string[]>() is { Length: > 0 } ids
            ? ids
            : [configuration["OpenIddictClients:Kenobi:ClientId"] ?? "kenobi"];

    /// <summary>The app that asked, when it is a Lemven one; null otherwise.</summary>
    private string? LemvenClientOf(string? client)
        => !string.IsNullOrWhiteSpace(client) && LemvenClientIds().Contains(client, StringComparer.OrdinalIgnoreCase) ? client : null;

    /// <summary>
    /// Lemven's landing page: <c>Identity:Lemven:LandingUrl</c> (https or loopback) or, when not set, the root of the address
    /// Kenobi is served from (its first redirect URI); null when neither is known.
    /// </summary>
    private string? LandingUrl()
    {
        static bool Usable(Uri url) => url.Scheme == Uri.UriSchemeHttps || url.IsLoopback;
        if (Uri.TryCreate(configuration["Identity:Lemven:LandingUrl"], UriKind.Absolute, out var configured) && Usable(configured))
            return configured.AbsoluteUri;

        var redirect = configuration.GetSection("OpenIddictClients:Kenobi:RedirectUris").Get<string[]>()?.FirstOrDefault();
        return Uri.TryCreate(redirect, UriKind.Absolute, out var origin) && Usable(origin) ? new Uri(origin, "/").AbsoluteUri : null;
    }

    private IActionResult ForgotView(ProviderForgotPasswordViewModel model) => View(model.Client is null ? "ForgotPassword" : "ForgotPasswordLemven", model);

    private IActionResult ResetView(ProviderChangePasswordViewModel model) => View(model.Client is null ? "ChangePassword" : "ResetPasswordLemven", model);

    /// <summary>The address carries the ticket: nothing may cache the page or pass the address on.</summary>
    private void PrivatePage()
    {
        NoStore();
        Response.Headers["Referrer-Policy"] = "no-referrer";
    }

    private ViewResult ChangePasswordFailed(bool forced, string? returnUrl, string errorCode)
    {
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return View(nameof(ChangePassword), CreateChangePasswordModel(forced, returnUrl, errorCode, false));
    }

    /// <summary>
    /// The voluntary change is opened from the administration portal and from the app, so besides local URLs it may
    /// return to their registered origins. Anything else gets no continue link.
    /// </summary>
    private async Task<string?> SafeVoluntaryReturnUrlAsync(string? returnUrl, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(returnUrl))
            return null;
        if (Url.IsLocalUrl(returnUrl))
            return returnUrl;
        if (!Uri.TryCreate(returnUrl, UriKind.Absolute, out var target) || target.Scheme != Uri.UriSchemeHttps)
            return null;

        string[] clientIds =
        [
            configuration["OpenIddictClients:AdminWeb:ClientId"] ?? "andor-admin-web",
            configuration["OpenIddictClients:Kenobi:ClientId"] ?? "kenobi",
        ];
        foreach (var clientId in clientIds)
        {
            var client = await applications.FindByClientIdAsync(clientId, cancellationToken);
            if (client is null)
                continue;

            var redirectUris = await applications.GetRedirectUrisAsync(client, cancellationToken);
            var postLogoutRedirectUris = await applications.GetPostLogoutRedirectUrisAsync(client, cancellationToken);
            if (redirectUris.Concat(postLogoutRedirectUris).Any(uri => SameServer(uri, target)))
                return target.AbsoluteUri;
        }

        return null;
    }

    private static bool SameServer(string registered, Uri target)
        => Uri.TryCreate(registered, UriKind.Absolute, out var allowed)
            && Uri.Compare(allowed, target, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;
}

public sealed record ProviderLoginViewModel(
    string ReturnUrl,
    string AntiForgeryToken,
    bool SignInFailed,
    string? Username,
    bool ExternalSignInFailed,
    IReadOnlyList<SignInProvider> ExternalProviders,
    bool CanResetPassword = false);

public sealed record ProviderForgotPasswordViewModel(string AntiForgeryToken, bool Sent)
{
    /// <summary>The Lemven app the person came from (its look is kept); null for the admin pages.</summary>
    public string? Client { get; init; }
}

public sealed record ProviderMfaViewModel(string AntiForgeryToken, string ReturnUrl, string? ErrorCode);

public sealed record ProviderMfaEnrollmentViewModel(
    string AntiForgeryToken, string Secret, string ProvisioningUri, string ReturnUrl, string? ErrorCode);

public sealed record ProviderMfaRecoveryCodesViewModel(IReadOnlyList<string> RecoveryCodes, string ReturnUrl);

public sealed record ProviderChangePasswordViewModel(
    bool Forced,
    string? ReturnUrl,
    string AntiForgeryToken,
    int MinimumPasswordLength,
    bool RequireStrongPassword,
    string? ErrorCode,
    bool Succeeded)
{
    /// <summary>Set when the page is reached from the e-mail of "forgot password": no current password is asked.</summary>
    public Guid? ResetUser { get; init; }

    public string? ResetTicket { get; init; }

    /// <summary>The Lemven app the person came from (its look is kept); null for the admin pages.</summary>
    public string? Client { get; init; }
}

/// <summary>Stable error codes the change-password screen maps to localized messages.</summary>
public static class ChangePasswordErrors
{
    public const string CurrentPasswordIncorrect = "CurrentPasswordIncorrect";
    public const string AccountLocked = "AccountLocked";
    public const string PasswordReused = "PasswordReused";
    public const string Policy = "Policy";
    public const string PasswordRequired = "PasswordRequired";
    public const string PasswordMismatch = "PasswordMismatch";
    public const string Failed = "Failed";
    public const string InvalidLink = "InvalidLink";

    public static string From(IReadOnlyList<string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return errors.FirstOrDefault() switch
        {
            AccountErrors.CurrentPasswordIncorrect => CurrentPasswordIncorrect,
            AccountErrors.AccountLocked => AccountLocked,
            AccountErrors.PasswordReused => PasswordReused,
            AccountErrors.PasswordRequired => PasswordRequired,
            AccountErrors.PasswordTooShort or AccountErrors.PasswordNotStrong => Policy,
            _ => Failed,
        };
    }
}
