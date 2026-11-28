using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Domain.SeedWork.CommandRepository;

namespace Andor.Communications.Domain.Repositories;

public interface ICommandsNotificationTypeRepository :
    ICommandRepository<NotificationType, NotificationTypeId>
{
    Task<NotificationType?> GetByKeyAsync(string key, CancellationToken cancellationToken);

    /// <summary>Loads a tracked, uncached instance for mutation.</summary>
    Task<NotificationType?> GetForUpdateAsync(NotificationTypeId id, CancellationToken cancellationToken);

    Task<bool> KeyExistsAsync(string key, CancellationToken cancellationToken);

    Task<IReadOnlyList<NotificationType>> ListAsync(CancellationToken cancellationToken);
}
