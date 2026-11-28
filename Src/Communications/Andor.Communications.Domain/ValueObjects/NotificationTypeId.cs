using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Communications.Domain.ValueObjects;

public readonly record struct NotificationTypeId : IId<NotificationTypeId>
{
    public static NotificationTypeId Empty => new NotificationTypeId() { Value = Guid.Empty };

    public Guid Value { get; init; }

    private NotificationTypeId(Guid value)
    {
        Value = value;
    }

    public static NotificationTypeId New() => new NotificationTypeId(Guid.NewGuid());

    public static NotificationTypeId Load(string value)
    {
        if (!Guid.TryParse(value, out var guid))
        {
            throw new ArgumentException(DefaultsErrorsMessages.InvalidGuid, nameof(value));
        }
        return new NotificationTypeId(guid);
    }

    public static NotificationTypeId Load(Guid value) => new(value);

    public readonly override string ToString() => Value.ToString();

    public static implicit operator NotificationTypeId(Guid value) => new(value);

    public static implicit operator Guid(NotificationTypeId id) => id.Value;
}

