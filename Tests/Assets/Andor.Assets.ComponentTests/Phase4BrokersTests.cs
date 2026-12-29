using Andor.Assets.Domain;
using FluentAssertions;

namespace Andor.Assets.ComponentTests;

public class Phase4BrokersTests
{
    [Fact]
    public void RebalanceProportionally_ScalesPartsAndAssignsRemainderToLargest()
    {
        var brokerId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        var (_, p1) = BrokerPart.Create(brokerId, accountId, BrokerPartKind.Free, "A", null, 100m, null, null, 0, now);
        var (_, p2) = BrokerPart.Create(brokerId, accountId, BrokerPartKind.Reserved, "B", null, 100m, null, null, 1, now);
        var (_, p3) = BrokerPart.Create(brokerId, accountId, BrokerPartKind.Reserved, "C", null, 100m, null, null, 2, now);

        var parts = new[] { p1!, p2!, p3! };
        BrokerPartSplitter.RebalanceProportionally(parts, 100m, now.AddMinutes(1));

        parts.Sum(p => p.Value).Should().Be(100m);
        parts.Select(p => p.Value).Should().BeEquivalentTo([33.34m, 33.33m, 33.33m]);
    }

    [Fact]
    public void RebalanceProportionally_WhenPreviousSumZero_AssignsAllToFreePart()
    {
        var brokerId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        var (_, p1) = BrokerPart.Create(brokerId, accountId, BrokerPartKind.Free, "General", null, 0m, null, null, 0, now);
        var (_, p2) = BrokerPart.Create(brokerId, accountId, BrokerPartKind.Reserved, "Trip", null, 0m, null, null, 1, now);

        var parts = new[] { p1!, p2! };
        BrokerPartSplitter.RebalanceProportionally(parts, 2500m, now.AddMinutes(1));

        p1!.Value.Should().Be(2500m);
        p2!.Value.Should().Be(0m);
        parts.Sum(p => p.Value).Should().Be(2500m);
    }

    [Fact]
    public void BrokerPart_Create_RejectsNegativeValueOrEmptyName()
    {
        var now = DateTime.UtcNow;

        BrokerPart.Create(Guid.NewGuid(), Guid.NewGuid(), BrokerPartKind.Free, "", null, 10m, null, null, 0, now).Item1.IsFailure.Should().BeTrue();
        BrokerPart.Create(Guid.NewGuid(), Guid.NewGuid(), BrokerPartKind.Free, "Valid", null, -1m, null, null, 0, now).Item1.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void BrokerEntry_Create_RejectsNegativeDepositOrWithdrawal()
    {
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);
        var userId = Guid.NewGuid();

        BrokerEntry.Create(Guid.NewGuid(), Guid.NewGuid(), BrokerEntryKind.Deposit, today, -50m, null, null, null, userId, now)
            .Item1.IsFailure.Should().BeTrue();
        BrokerEntry.Create(Guid.NewGuid(), Guid.NewGuid(), BrokerEntryKind.Withdrawal, today, 0m, null, null, null, userId, now)
            .Item1.IsFailure.Should().BeTrue();
        BrokerEntry.Create(Guid.NewGuid(), Guid.NewGuid(), BrokerEntryKind.Opening, today, 0m, null, null, null, userId, now)
            .Item1.IsFailure.Should().BeFalse();
    }

    [Fact]
    public void BrokerPartTarget_Create_ValidatesPercentageRange()
    {
        BrokerPartTarget.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "ETF", "Fixed Income", -5m, 50m, null, 0).Item1.IsFailure.Should().BeTrue();
        BrokerPartTarget.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "ETF", "Fixed Income", 105m, 50m, null, 0).Item1.IsFailure.Should().BeTrue();
        BrokerPartTarget.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "ETF", "Fixed Income", 60m, 50m, null, 0).Item1.IsFailure.Should().BeFalse();
    }
}
