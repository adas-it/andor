using Andor.Foundation.Application;
using Andor.Tasks.Application;

namespace Andor.Tasks.Infrastructure;

public sealed class ServiceBusTaskReminderSender(IMessageSenderInterface sender) : ITaskReminderSender
{
    public const string NotificationQueue = "request-notification";

    public Task SendAsync(TaskReminderNotice notice, CancellationToken cancellationToken)
        => sender.RoutedQueueSendAsync(NotificationQueue, notice, notice.IdempotencyKey, cancellationToken);
}
