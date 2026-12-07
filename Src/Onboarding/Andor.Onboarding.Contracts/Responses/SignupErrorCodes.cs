using Andor.Foundation.Contracts.Results;

namespace Andor.Onboarding.Contracts.Responses;

internal sealed record SignupErrorCodes : ApplicationErrorCode
{
    private SignupErrorCodes(int original) : base(original)
    {
    }

    public static readonly SignupErrorCodes NotFound = new(13_000);
    public static readonly SignupErrorCodes InvalidCode = new(13_001);
    public static readonly SignupErrorCodes AlreadyVerified = new(13_003);
    public static readonly SignupErrorCodes InviteInvalid = new(13_004);
    public static readonly SignupErrorCodes InviteExpired = new(13_005);
    public static readonly SignupErrorCodes InviteUsed = new(13_006);
    public static readonly SignupErrorCodes EmailAlreadyRegistered = new(13_007);
    public static readonly SignupErrorCodes InvitesUnavailable = new(13_008);
    public static readonly SignupErrorCodes InvalidName = new(13_009);
    public static readonly SignupErrorCodes ConsentsRequired = new(13_010);
    public static readonly SignupErrorCodes CodeExpired = new(13_011);
    public static readonly SignupErrorCodes TooManyAttempts = new(13_012);
    public static readonly SignupErrorCodes TooManyCodes = new(13_013);
}

public record SignupErrors
{
    public static ErrorModel SignupNotFound() => new(SignupErrorCodes.NotFound, "Signup request not found.");
    public static ErrorModel InvalidCode() => new(SignupErrorCodes.InvalidCode, "The verification code is invalid.");
    public static ErrorModel AlreadyVerified() => new(SignupErrorCodes.AlreadyVerified, "This signup request was already verified.");
    public static ErrorModel InviteInvalid() => new(SignupErrorCodes.InviteInvalid, "The invite link is not valid.");
    public static ErrorModel InviteExpired() => new(SignupErrorCodes.InviteExpired, "The invite has expired. Ask for a new one.");
    public static ErrorModel InviteUsed() => new(SignupErrorCodes.InviteUsed, "The invite was already accepted.");
    public static ErrorModel EmailAlreadyRegistered() => new(SignupErrorCodes.EmailAlreadyRegistered,
        "This e-mail already has an account. Sign in to accept the invite.");
    public static ErrorModel InvitesUnavailable() => new(SignupErrorCodes.InvitesUnavailable,
        "The invite could not be checked right now. Try again in a moment.");
    public static ErrorModel InvalidName() => new(SignupErrorCodes.InvalidName, "The name must have between 3 and 70 characters.");

    public static ErrorModel CodeExpired() => new(SignupErrorCodes.CodeExpired, "The verification code has expired. Request a new one.");
    public static ErrorModel TooManyAttempts() => new(SignupErrorCodes.TooManyAttempts, "Too many wrong attempts. Request a new code.");
    public static ErrorModel TooManyCodes() => new(SignupErrorCodes.TooManyCodes, "Too many codes were requested. Try again later.");

    /// <summary>The terms of use and the privacy policy must be accepted; marketing is optional.</summary>
    public static ErrorModel ConsentsRequired() => new(SignupErrorCodes.ConsentsRequired, "The terms of use and the privacy policy must be accepted.");
}
