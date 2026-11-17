using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Communications.Domain.ValueObjects;

public readonly record struct TemplateSelectionRuleId : IId<TemplateSelectionRuleId>
{
    public static TemplateSelectionRuleId Empty => new TemplateSelectionRuleId() { Value = Guid.Empty };

    public Guid Value { get; init; }

    private TemplateSelectionRuleId(Guid value)
    {
        Value = value;
    }

    public static TemplateSelectionRuleId New() => new TemplateSelectionRuleId(Guid.NewGuid());

    public static TemplateSelectionRuleId Load(string value)
    {
        if (!Guid.TryParse(value, out var guid))
        {
            throw new ArgumentException(DefaultsErrorsMessages.InvalidGuid, nameof(value));
        }
        return new TemplateSelectionRuleId(guid);
    }

    public static TemplateSelectionRuleId Load(Guid value) => new(value);

    public readonly override string ToString() => Value.ToString();

    public static implicit operator TemplateSelectionRuleId(Guid value) => new(value);

    public static implicit operator Guid(TemplateSelectionRuleId id) => id.Value;
}

