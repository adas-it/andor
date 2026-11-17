using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Communications.Domain.ValueObjects;

public readonly record struct NotificationDeliveryId : IId<NotificationDeliveryId>
{
    public static NotificationDeliveryId Empty => new NotificationDeliveryId() { Value = Guid.Empty };

    public Guid Value { get; init; }

    private NotificationDeliveryId(Guid value)
    {
        Value = value;
    }

    public static NotificationDeliveryId New() => new NotificationDeliveryId(Guid.NewGuid());

    public static NotificationDeliveryId Load(string value)
    {
        if (!Guid.TryParse(value, out var guid))
        {
            throw new ArgumentException(DefaultsErrorsMessages.InvalidGuid, nameof(value));
        }
        return new NotificationDeliveryId(guid);
    }

    public static NotificationDeliveryId Load(Guid value) => new(value);

    public readonly override string ToString() => Value.ToString();

    public static implicit operator NotificationDeliveryId(Guid value) => new(value);

    public static implicit operator Guid(NotificationDeliveryId id) => id.Value;
}

