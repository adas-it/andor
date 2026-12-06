using Andor.Foundation.Domain.Events;

namespace Andor.Foundation.Api.Tests;

public class DomainEventTests
{
    [Fact]
    public void New_ShouldDefaultEventNameToEmptyAndGenerateIdentity()
    {
        var first = new DomainEvent();
        var second = new DomainEvent();

        first.EventName.Should().BeEmpty();
        first.EventId.Should().NotBeEmpty().And.NotBe(second.EventId);
        first.UserId.Should().BeEmpty();
        first.Id.Should().BeEmpty();
        first.EventDate.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void With_EventName_ShouldOverrideDefault()
    {
        var evt = new DomainEvent { EventName = "SomethingHappened" };

        evt.EventName.Should().Be("SomethingHappened");
    }
}
