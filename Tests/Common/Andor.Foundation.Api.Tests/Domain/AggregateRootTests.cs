using Andor.Foundation.Domain.Events;
using Andor.Foundation.Domain.SeedWork;

namespace Andor.Foundation.Api.Tests.Domain;

public class AggregateRootTests
{
    private sealed class Order : AggregateRoot<SampleId>
    {
        public void Raise(DomainEvent domainEvent) => RaiseDomainEvent(domainEvent);
    }

    [Fact]
    public void NewAggregate_HasNoEvents()
    {
        new Order().Events.Should().BeEmpty();
    }

    [Fact]
    public void RaiseDomainEvent_AddsTheEventOnce()
    {
        var order = new Order();
        var raised = new DomainEvent { EventName = "OrderPlaced" };

        order.Raise(raised);
        order.Raise(raised);

        order.Events.Should().ContainSingle().Which.Should().BeSameAs(raised);
    }

    [Fact]
    public void Events_ReturnsASnapshot()
    {
        var order = new Order();
        order.Raise(new DomainEvent { EventName = "A" });
        var snapshot = order.Events;

        order.Raise(new DomainEvent { EventName = "B" });

        snapshot.Should().ContainSingle();
        order.Events.Should().HaveCount(2);
    }

    [Fact]
    public void ClearEvents_RemovesEverythingRaised()
    {
        var order = new Order();
        order.Raise(new DomainEvent { EventName = "A" });
        order.Raise(new DomainEvent { EventName = "B" });

        ((IAggregateRoot)order).ClearEvents();

        order.Events.Should().BeEmpty();
    }
}
