using Andor.Communications.Domain.NotificationTypes;
using Andor.Foundation.Domain.Events;

namespace Andor.Communications.Domain.Events;

public record NotificationTypeCreated : DomainEvent
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string Category { get; init; } = "";
    public DateTime CreatedAt { get; init; }

    public static NotificationTypeCreated From(NotificationType type, Guid userId)
        => new NotificationTypeCreated() with
        {
            Id = type.Id,
            Key = type.Key,
            Name = type.Name,
            Category = type.Category.Name,
            CreatedAt = type.CreatedAt,
            UserId = userId
        };
}
