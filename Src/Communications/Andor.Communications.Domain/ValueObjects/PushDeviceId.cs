using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Communications.Domain.ValueObjects;

public readonly record struct PushDeviceId : IId<PushDeviceId>
{
    public static PushDeviceId Empty => new PushDeviceId() { Value = Guid.Empty };

    public Guid Value { get; init; }

    private PushDeviceId(Guid value)
    {
        Value = value;
    }

    public static PushDeviceId New() => new PushDeviceId(Guid.NewGuid());

    public static PushDeviceId Load(string value)
    {
        if (!Guid.TryParse(value, out var guid))
        {
            throw new ArgumentException(DefaultsErrorsMessages.InvalidGuid, nameof(value));
        }
        return new PushDeviceId(guid);
    }

    public static PushDeviceId Load(Guid value) => new(value);

    public readonly override string ToString() => Value.ToString();

    public static implicit operator PushDeviceId(Guid value) => new(value);

    public static implicit operator Guid(PushDeviceId id) => id.Value;
}
