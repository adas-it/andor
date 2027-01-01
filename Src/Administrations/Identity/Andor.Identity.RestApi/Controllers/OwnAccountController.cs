namespace Andor.Identity.RestApi.Controllers;

using Andor.Identity.Application;
using Andor.Identity.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

public sealed record TwoStepStatus(bool Enabled, bool CanDisable);

public sealed record TwoStepEnrollment(string Secret, string ProvisioningUri);

public sealed record TwoStepCode(string? Code);

public sealed record TwoStepRecoveryCodes(IReadOnlyList<string> RecoveryCodes);

public sealed record OwnPasswordChange(string? CurrentPassword, string? NewPassword);

public sealed record OwnPasswordError(string Error, IReadOnlyList<string>? Details = null)
{
    public const string WrongCurrentPassword = "wrong_current_password";
    public const string WeakPassword = "weak_password";
    public const string TooManyAttempts = "too_many_attempts";
}

/// <summary>
/// What a signed-in person does to their own sign-in, with their token. Deactivation is called by Accounts (after it
/// checked that no shared budget depends on them); two-step verification and the password by the app's own screens.
/// </summary>
[ApiController]
[Route("api/account")]
[Authorize(AuthenticationSchemes = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)]
public sealed class OwnAccountController(AccountService accounts, TotpMfaService mfa, TimeProvider timeProvider) : ControllerBase
{
    /// <summary>How the account appears in the authenticator app.</summary>
    private const string AuthenticatorName = "Lemven";

    [HttpGet("two-step")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(TwoStepStatus), StatusCodes.Status200OK)]
    public async Task<IActionResult> TwoStep(CancellationToken cancellationToken)
        => await SignedInUserAsync(cancellationToken) is { } user
            ? Ok(new TwoStepStatus(user.MfaEnabled, !accounts.Options.IsMfaRequired(user)))
            : NotFound();

    /// <summary>The key to add to an authenticator app; nothing changes until a code of it is confirmed.</summary>
    [HttpPost("two-step/enrollment")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(TwoStepEnrollment), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Enroll(CancellationToken cancellationToken)
    {
        if (await SignedInUserAsync(cancellationToken) is not { } user)
            return NotFound();
        if (mfa.BeginEnrollment(user, AuthenticatorName) is not { } enrollment)
            return Conflict();

        await accounts.SaveAsync(cancellationToken);
        return Ok(new TwoStepEnrollment(enrollment.Secret, enrollment.ProvisioningUri));
    }

    /// <summary>Turns two-step verification on. The recovery codes are shown only in this answer.</summary>
    [HttpPost("two-step/confirm")]
    [EnableRateLimiting(SignInRateLimits.IpPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(TwoStepRecoveryCodes), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Confirm([FromBody] TwoStepCode input, CancellationToken cancellationToken)
    {
        if (await SignedInUserAsync(cancellationToken) is not { } user)
            return NotFound();
        if (mfa.GetPendingEnrollment(user) is null)
            return Conflict();
        if (IsLocked(user))
            return Locked();

        if (mfa.CompleteEnrollment(user, input.Code) is not { } recoveryCodes)
            return await WrongCodeAsync(user, cancellationToken);

        await accounts.SaveAsync(cancellationToken);
        return Ok(new TwoStepRecoveryCodes(recoveryCodes));
    }

    /// <summary>Turns it off with a current (or recovery) code, unless the account is one that must have it.</summary>
    [HttpPost("two-step/disable")]
    [EnableRateLimiting(SignInRateLimits.IpPolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Disable([FromBody] TwoStepCode input, CancellationToken cancellationToken)
    {
        if (await SignedInUserAsync(cancellationToken) is not { } user)
            return NotFound();
        if (!user.MfaEnabled)
            return Conflict();
        if (accounts.Options.IsMfaRequired(user))
            return StatusCode(StatusCodes.Status403Forbidden);
        if (IsLocked(user))
            return Locked();

        if (!mfa.Verify(user, input.Code))
            return await WrongCodeAsync(user, cancellationToken);

        TotpMfaService.Reset(user);
        await accounts.SaveAsync(cancellationToken);
        return NoContent();
    }

    private async Task<ApplicationUser?> SignedInUserAsync(CancellationToken cancellationToken)
        => Guid.TryParse(User.FindFirst(Claims.Subject)?.Value, out var userId)
            && await accounts.FindByIdAsync(userId, cancellationToken) is { Enabled: true } user
                ? user
                : null;

    private bool IsLocked(ApplicationUser user) => user.IsLockedOut(timeProvider.GetUtcNow().UtcDateTime);

    private ObjectResult Locked() => StatusCode(StatusCodes.Status429TooManyRequests, new { error = "locked_out" });

    /// <summary>A wrong code counts towards the lockout, like a wrong password.</summary>
    private async Task<IActionResult> WrongCodeAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        await accounts.RecordFailureAsync(user, cancellationToken);
        return BadRequest(new { error = "invalid_mfa_code" });
    }

    /// <summary>
    /// The person's own password, from the app. Changing it ends every session's renewal, this one included: the app
    /// signs in again with the new password. The body is never logged.
    /// </summary>
    [HttpPost("password")]
    [EnableRateLimiting(SignInRateLimits.IpPolicy)]
    [RequestSizeLimit(8_192)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ChangePassword(
        [FromBody] OwnPasswordChange input, [FromServices] InitialPasswordUserLimiter userLimiter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (await SignedInUserAsync(cancellationToken) is not { } user)
            return NotFound();

        using var lease = userLimiter.Acquire(user.Id);
        if (!lease.IsAcquired || IsLocked(user))
            return StatusCode(StatusCodes.Status429TooManyRequests, new OwnPasswordError(OwnPasswordError.TooManyAttempts));

        var result = await accounts.ChangeOwnPasswordAsync(user, input.CurrentPassword, input.NewPassword, forced: false, cancellationToken);
        if (result.Succeeded)
            return NoContent();
        if (result.Errors.Contains(AccountErrors.AccountLocked))
            return StatusCode(StatusCodes.Status429TooManyRequests, new OwnPasswordError(OwnPasswordError.TooManyAttempts));

        return BadRequest(result.Errors.Contains(AccountErrors.CurrentPasswordIncorrect)
            ? new OwnPasswordError(OwnPasswordError.WrongCurrentPassword)
            : new OwnPasswordError(OwnPasswordError.WeakPassword, result.Errors));
    }

    [HttpPost("deactivate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Deactivate(CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(User.FindFirst(Claims.Subject)?.Value, out var userId))
            return NotFound();

        var result = await accounts.DeactivateOwnAsync(userId, cancellationToken);
        return result.Outcome switch
        {
            AccountOutcome.Ok => NoContent(),
            AccountOutcome.Forbidden => StatusCode(StatusCodes.Status403Forbidden),
            _ => NotFound(),
        };
    }
}
