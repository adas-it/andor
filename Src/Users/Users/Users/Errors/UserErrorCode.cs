using Andor.Domain.Common.ValuesObjects;

namespace Andor.Users.Domain.Users.Errors;

public static class UserErrorMessages
{
    public const string EmailAlreadyInUse = "A user with this e-mail address already exists.";
}

public sealed record UserErrorCode
{
    public static readonly DomainErrorCode EmailAlreadyInUse = DomainErrorCode.New(4_001);
    public static readonly DomainErrorCode InvalidProfile = DomainErrorCode.New(4_002);
}
