using Andor.Accounts.Application.Movements;
using FluentAssertions;

namespace Andor.Accounts.ComponentTests.Application;

public sealed class PlannedMovementNoticesTests
{
    [Fact]
    public void Line_ShowsDateNameValueAndTheMarker()
    {
        var movement = new PlannedMovementLine(Guid.NewGuid(), "MEO", 95.5m, new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc), true);

        PlannedMovementNotices.Line(movement, "EUR", withMarker: true).Should().Be("10/12 · MEO · 95.50 EUR 🤖");
        PlannedMovementNotices.Line(movement with { AutoRealize = false }, null, withMarker: true).Should().Be("10/12 · MEO · 95.50 ⏰");
        PlannedMovementNotices.Line(movement, "EUR", withMarker: false).Should().Be("10/12 · MEO · 95.50 EUR");
    }

    [Fact]
    public void Digest_DoesNotDependOnTheOrder_AndChangesWithTheList()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();

        PlannedMovementNotices.Digest([a, b]).Should().Be(PlannedMovementNotices.Digest([b, a]));
        PlannedMovementNotices.Digest([a]).Should().NotBe(PlannedMovementNotices.Digest([a, b]));
    }

    [Fact]
    public void NextRun_IsTodayBeforeTheHour_AndTomorrowAfterIt()
    {
        var at = new TimeOnly(10, 0);

        PlannedMovementsRunner.NextRun(new DateTime(2026, 12, 9, 8, 0, 0, DateTimeKind.Utc), at).Should().Be(new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc));
        PlannedMovementsRunner.NextRun(new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc), at).Should().Be(new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc));
    }
}
