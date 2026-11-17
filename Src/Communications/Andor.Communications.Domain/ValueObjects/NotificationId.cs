using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Communications.Domain.ValueObjects;

public readonly record struct NotificationId : IId<NotificationId>
{
    public static NotificationId Empty => new NotificationId() { Value = Guid.Empty };

    public Guid Value { get; init; }

    private NotificationId(Guid value)
    {
        Value = value;
    }

    public static NotificationId New() => new NotificationId(Guid.NewGuid());

    public static NotificationId Load(string value)
    {
        if (!Guid.TryParse(value, out var guid))
        {
            throw new ArgumentException(DefaultsErrorsMessages.InvalidGuid, nameof(value));
        }
        return new NotificationId(guid);
    }

    public static NotificationId Load(Guid value) => new(value);

    public readonly override string ToString() => Value.ToString();

    public static implicit operator NotificationId(Guid value) => new(value);

    public static implicit operator Guid(NotificationId id) => id.Value;
}

