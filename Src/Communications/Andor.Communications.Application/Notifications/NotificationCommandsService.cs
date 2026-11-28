using Andor.Communications.Application.Interfaces;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.Notifications;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Contracts.Results;
using Microsoft.Extensions.Options;

namespace Andor.Communications.Application.Notifications;

public class NotificationCommandsService(
    ICommandsNotificationRepository repository,
    INotificationDispatcher dispatcher,
    IOptions<NotificationOptions> options,
    TimeProvider timeProvider) : INotificationCommandsService
{
    public async Task<ApplicationResult<NotificationOutput?>> RetryAsync(Guid notificationId, Guid requestedBy,
        CancellationToken cancellationToken)
    {
        var response = ApplicationResult<NotificationOutput?>.Success();
        var notification = await repository.GetByIdAsync(NotificationId.Load(notificationId), cancellationToken);
        if (notification is null)
        {
            return response.AddError(NotificationErrors.NotificationNotFound());
        }

        if (!notification.PrepareRetry(timeProvider.GetUtcNow().UtcDateTime)
            && !notification.Deliveries.Any(d => d.NeedsDelivery))
        {
            return response.SetData(notification.ToOutput());
        }

        if (options.Value.DispatchMode == NotificationDispatchMode.InProcess)
        {
            await repository.PersistAsync(notification, cancellationToken);
            return await dispatcher.DispatchAsync(notificationId, cancellationToken);
        }

        notification.RequestDispatch(requestedBy);
        await repository.PersistAsync(notification, cancellationToken);
        return response.SetData(notification.ToOutput());
    }
}

public class NotificationQueriesService(ICommandsNotificationRepository repository) : INotificationQueriesService
{
    public async Task<ApplicationResult<NotificationListOutput?>> SearchAsync(NotificationSearchInput input,
        CancellationToken cancellationToken)
    {
        var page = Math.Max(1, input.Page);
        var perPage = Math.Clamp(input.PerPage, 1, 100);
        NotificationStatus? status = input.Status is { } s && Enum.IsDefined(typeof(NotificationStatus), s)
            ? (NotificationStatus)s
            : null;

        var (items, total) = await repository.SearchAsync(
            new NotificationSearchCriteria(
                string.IsNullOrWhiteSpace(input.Type) ? null : input.Type.Trim().ToLowerInvariant(),
                status,
                string.IsNullOrWhiteSpace(input.Recipient) ? null : input.Recipient.Trim(),
                string.IsNullOrWhiteSpace(input.Trigger) ? null : input.Trigger.Trim(),
                input.SinceDays is > 0 ? DateTime.UtcNow.AddDays(-input.SinceDays.Value) : null),
            page, perPage, cancellationToken);

        return ApplicationResult<NotificationListOutput?>.Success(
            Data: new NotificationListOutput(page, perPage, total, items.Select(n => n.ToOutput()).ToList()));
    }

    public async Task<ApplicationResult<NotificationOutput?>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var response = ApplicationResult<NotificationOutput?>.Success();
        var notification = await repository.GetByIdAsync(NotificationId.Load(id), cancellationToken);
        return notification is null
            ? response.AddError(NotificationErrors.NotificationNotFound())
            : response.SetData(notification.ToOutput());
    }
}
