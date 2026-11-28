using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Communications.Domain.ValueObjects;

public readonly record struct NotificationTemplateId : IId<NotificationTemplateId>
{
    public static NotificationTemplateId Empty => new NotificationTemplateId() { Value = Guid.Empty };

    public Guid Value { get; init; }

    private NotificationTemplateId(Guid value)
    {
        Value = value;
    }

    public static NotificationTemplateId New() => new NotificationTemplateId(Guid.NewGuid());

    public static NotificationTemplateId Load(string value)
    {
        if (!Guid.TryParse(value, out var guid))
        {
            throw new ArgumentException(DefaultsErrorsMessages.InvalidGuid, nameof(value));
        }
        return new NotificationTemplateId(guid);
    }

    public static NotificationTemplateId Load(Guid value) => new(value);

    public readonly override string ToString() => Value.ToString();

    public static implicit operator NotificationTemplateId(Guid value) => new(value);

    public static implicit operator Guid(NotificationTemplateId id) => id.Value;
}

