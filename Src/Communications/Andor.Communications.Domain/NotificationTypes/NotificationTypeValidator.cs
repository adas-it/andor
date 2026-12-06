using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Communications.Domain.NotificationTypes;

public class NotificationTypeValidator
    : DefaultValidator<NotificationType, NotificationTypeId>, INotificationTypeValidator
{
    public override async Task<List<Notification>> ValidateCreationAsync(NotificationType entity,
        CancellationToken cancellationToken)
    {
        List<Notification> notifications = entity.ValidateCore(entity.Name, entity.Key, entity.Category, entity.GetChannels());

        // Unknown channel names are dropped by Channels, so compare against the raw value too.
        var raw = entity.EnabledChannels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (raw.Length != entity.GetChannels().Count)
        {
            notifications.Add(new Notification(nameof(entity.EnabledChannels), "Channel is not supported.",
                Errors.CommunicationsErrorCodes.NotificationTypeValidation));
        }

        await DefaultValidationsAsync(entity, notifications, cancellationToken);

        return notifications;
    }
}
