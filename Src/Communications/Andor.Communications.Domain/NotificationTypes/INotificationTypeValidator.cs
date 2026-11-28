using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Domain.Validation;

namespace Andor.Communications.Domain.NotificationTypes;

public interface INotificationTypeValidator : IDefaultValidator<NotificationType, NotificationTypeId>
{
}
