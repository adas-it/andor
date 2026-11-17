using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.Errors;
using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Application;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Communications.Application;

public static class HandleNotificationResult
{
    private static readonly Dictionary<DomainErrorCode, ErrorModel> _errorsMapping = new()
    {
        { CommunicationsErrorCodes.NotificationTypeValidation, NotificationErrors.Validation() },
        { CommonErrorCodes.Validation, NotificationErrors.Validation() },
        { CommunicationsErrorCodes.NotificationTypeNotFound, NotificationErrors.TypeNotFound() },
        { CommunicationsErrorCodes.TemplateNotFound, NotificationErrors.TemplateNotFound() },
        { CommunicationsErrorCodes.SelectionRuleNotFound, NotificationErrors.SelectionRuleNotFound() },
        { CommunicationsErrorCodes.DuplicateKey, NotificationErrors.DuplicateKey() },
        { CommunicationsErrorCodes.DuplicateTemplate, NotificationErrors.DuplicateTemplate() },
        { CommunicationsErrorCodes.NotificationNotFound, NotificationErrors.NotificationNotFound() },
        { CommunicationsErrorCodes.ActionNotAllowed, NotificationErrors.ActionNotAllowed() },
    };

    public static Task Handle<T>(DomainResult result, ApplicationResult<T> notifier) where T : class?
        => HandleResult.Handle(result, notifier, _errorsMapping);
}
