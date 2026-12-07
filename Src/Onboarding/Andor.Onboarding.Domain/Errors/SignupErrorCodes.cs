using Andor.Domain.Common.ValuesObjects;

namespace Andor.Onboarding.Domain.Errors;

public record SignupErrorCodes
{
    public static readonly DomainErrorCode SignupNotFound = DomainErrorCode.New(8_000);
    public static readonly DomainErrorCode InvalidCode = DomainErrorCode.New(8_001);
    public static readonly DomainErrorCode AlreadyVerified = DomainErrorCode.New(8_003);
    public static readonly DomainErrorCode ProvisioningFailed = DomainErrorCode.New(8_005);
    public static readonly DomainErrorCode CommunicationRequestFailed = DomainErrorCode.New(8_006);
    public static readonly DomainErrorCode CodeExpired = DomainErrorCode.New(8_007);
    public static readonly DomainErrorCode TooManyAttempts = DomainErrorCode.New(8_008);
    public static readonly DomainErrorCode TooManyCodes = DomainErrorCode.New(8_009);

    // Info codes
    public static readonly DomainErrorCode SkippedValidations = DomainErrorCode.New(8_004);
}
