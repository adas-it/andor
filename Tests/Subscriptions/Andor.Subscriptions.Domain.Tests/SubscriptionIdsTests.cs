using Andor.Subscriptions.Domain.ValueObjects;

namespace Andor.Subscriptions.Domain.Tests;

public class SubscriptionIdsTests
{
    private static readonly Guid Value = Guid.Parse("5b8f0c2e-6a51-4c39-9a57-3f0b7d1e2a10");

    [Fact]
    public void LoadedIds_KeepTheirGuid()
    {
        Assert.Equal(Value, (Guid)SubscriptionId.Load(Value));
        Assert.Equal(Value.ToString(), SubscriptionId.Load(Value).ToString());
        Assert.Equal(Value.ToString(), PlanCatalogId.Load(Value).ToString());
    }

    [Fact]
    public void EmptyIds_AreTheEmptyGuid_AndNewOnesAreNot()
    {
        Assert.Equal(Guid.Empty, PlanCatalogId.Empty.Value);
        Assert.Equal(Guid.Empty, SubscriptionId.Empty.Value);
        Assert.NotEqual(PlanCatalogId.Empty, PlanCatalogId.New());
        Assert.NotEqual(SubscriptionId.New(), SubscriptionId.New());
    }
}
