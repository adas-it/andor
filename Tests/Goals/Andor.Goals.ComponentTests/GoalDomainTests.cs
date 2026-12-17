using Andor.Goals.Domain;

namespace Andor.Goals.ComponentTests;

public class GoalDomainTests
{
    private static GoalDetails SampleDetails(decimal target = 12_000m, DateOnly? deadline = null)
        => new(
            Name: "Viagem ao Japão",
            Kind: GoalKind.Save,
            TargetAmount: target,
            Deadline: deadline ?? new DateOnly(2027, 1, 1),
            AboutAssetId: null,
            FundingAssetIds: [Guid.NewGuid()],
            Notes: null);

    [Theory]
    [InlineData(1000, GoalPaceStatus.OnTrack)] // ratio = 1.0
    [InlineData(850, GoalPaceStatus.Almost)]   // ratio = 0.85
    [InlineData(500, GoalPaceStatus.Behind)]   // ratio = 0.5
    public void ComputeProgress_ClassifiesPaceStatus_AccordingToSpecThresholds(decimal plannedMonthly, GoalPaceStatus expectedPace)
    {
        var today = new DateOnly(2026, 1, 1);
        var (_, goal) = Goal.Create(Guid.NewGuid(), SampleDetails(12_000m, new DateOnly(2027, 1, 1)), DateTime.UtcNow);

        var (progress, monthlyNeeded, pace, _) = goal!.ComputeProgress(currentAmount: 0m, plannedMonthly, today);

        progress.Should().Be(0m);
        monthlyNeeded.Should().Be(1_000m);
        pace.Should().Be(expectedPace);
    }

    [Fact]
    public void Create_EnforcesPlanLimit_WhenActiveCountReachesMax()
    {
        var (result, goal) = Goal.Create(Guid.NewGuid(), SampleDetails(), DateTime.UtcNow, activeLimit: 2, currentActiveCount: 2);

        result.IsFailure.Should().BeTrue();
        goal.Should().BeNull();
        result.Errors.Should().Contain(e => e.Error.Equals(GoalErrorCode.PlanLimitReached));
    }

    [Fact]
    public void Reopen_EnforcesPlanLimit_WhenActiveCountReachesMax()
    {
        var (_, goal) = Goal.Create(Guid.NewGuid(), SampleDetails(), DateTime.UtcNow);
        goal!.Complete(DateTime.UtcNow);

        var res = goal.Reopen(DateTime.UtcNow, activeLimit: 2, currentActiveCount: 2);

        res.IsFailure.Should().BeTrue();
        res.Errors.Should().Contain(e => e.Error.Equals(GoalErrorCode.PlanLimitReached));
        goal.CompletedAt.Should().NotBeNull();
    }
}
