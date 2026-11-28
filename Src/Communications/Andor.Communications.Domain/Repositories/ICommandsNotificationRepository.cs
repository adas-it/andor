using Andor.Communications.Domain.Notifications;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Domain.SeedWork.CommandRepository;

namespace Andor.Communications.Domain.Repositories;

public interface ICommandsNotificationRepository :
    ICommandRepository<Notification, NotificationId>
{
    Task<Notification?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken);

    Task<(IReadOnlyList<Notification> Items, int Total)> SearchAsync(
        NotificationSearchCriteria criteria, int page, int perPage, CancellationToken cancellationToken);
}

public sealed record NotificationSearchCriteria(string? TypeKey, NotificationStatus? Status, string? Recipient, string? Trigger = null, DateTime? CreatedSince = null);
