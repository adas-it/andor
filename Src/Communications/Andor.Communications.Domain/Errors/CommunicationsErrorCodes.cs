using Andor.Domain.Common.ValuesObjects;

namespace Andor.Communications.Domain.Errors;

public record CommunicationsErrorCodes
{
    public static readonly DomainErrorCode ActionNotAllowed = DomainErrorCode.New(5_000);
    public static readonly DomainErrorCode NotificationTypeNotFound = DomainErrorCode.New(5_001);
    public static readonly DomainErrorCode NotificationTypeValidation = DomainErrorCode.New(5_003);
    public static readonly DomainErrorCode TemplateNotFound = DomainErrorCode.New(5_004);
    public static readonly DomainErrorCode SelectionRuleNotFound = DomainErrorCode.New(5_005);
    public static readonly DomainErrorCode DuplicateKey = DomainErrorCode.New(5_006);
    public static readonly DomainErrorCode DuplicateTemplate = DomainErrorCode.New(5_007);
    public static readonly DomainErrorCode NotificationNotFound = DomainErrorCode.New(5_008);

    // Info codes
    public static readonly DomainErrorCode SkippedValidations = DomainErrorCode.New(5_002);
}
