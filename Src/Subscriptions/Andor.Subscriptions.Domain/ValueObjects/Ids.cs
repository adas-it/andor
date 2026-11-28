using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Subscriptions.Domain.ValueObjects;

public readonly record struct PlanCatalogId : IId<PlanCatalogId>
{
    public static PlanCatalogId Empty => new(Guid.Empty);

    public Guid Value { get; init; }

    private PlanCatalogId(Guid value) => Value = value;

    public static PlanCatalogId New() => new(Guid.NewGuid());

    public static PlanCatalogId Load(Guid value) => new(value);

    public override string ToString() => Value.ToString();

    public static implicit operator Guid(PlanCatalogId id) => id.Value;
}

public readonly record struct SubscriptionId : IId<SubscriptionId>
{
    public static SubscriptionId Empty => new(Guid.Empty);

    public Guid Value { get; init; }

    private SubscriptionId(Guid value) => Value = value;

    public static SubscriptionId New() => new(Guid.NewGuid());

    public static SubscriptionId Load(Guid value) => new(value);

    public override string ToString() => Value.ToString();

    public static implicit operator Guid(SubscriptionId id) => id.Value;
}
