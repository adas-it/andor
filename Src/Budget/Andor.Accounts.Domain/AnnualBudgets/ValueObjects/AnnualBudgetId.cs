using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.AnnualBudgets.ValueObjects;

public readonly record struct AnnualBudgetId : IId<AnnualBudgetId>
{
    public static AnnualBudgetId Empty => new AnnualBudgetId() { Value = Guid.Empty };

    private AnnualBudgetId(Guid value)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException(DefaultsErrorsMessages.InvalidGuid, nameof(value));
        }

        Value = value;
    }
    public Guid Value { get; init; }
    public static AnnualBudgetId New() => new(Guid.NewGuid());

    public static AnnualBudgetId Load(string value)
    {
        if (!Guid.TryParse(value, out Guid guid))
        {
            throw new ArgumentException(DefaultsErrorsMessages.InvalidGuid, nameof(value));
        }
        return new AnnualBudgetId(guid);
    }

    public static AnnualBudgetId Load(Guid value) => new(value);

    public override string ToString() => Value.ToString();

    public static implicit operator AnnualBudgetId(Guid value) => new(value);

    public static implicit operator Guid(AnnualBudgetId id) => id.Value;
}