using Andor.Tasks.Domain;

namespace Andor.Tasks.ComponentTests;

public class TaskDomainTests
{
    private static PlanningTaskDetails SampleDetails(DateOnly? dueDate = null, decimal? expectedAmount = null, Guid? expectedSubCat = null)
        => new(
            Title: "Pagar IUC do carro",
            Note: "Pagar via portal das finanças",
            DueDate: dueDate,
            AssetId: Guid.NewGuid(),
            GoalId: null,
            ExpectedAmount: expectedAmount,
            ExpectedSubCategoryId: expectedSubCat,
            ExpectedPaymentMethodId: null);

    [Fact]
    public void ComputeBucket_ClassifiesOverdue_Next30Days_Later_And_Done()
    {
        var today = new DateOnly(2026, 4, 15);
        var (_, overdue) = PlanningTask.Create(Guid.NewGuid(), SampleDetails(new DateOnly(2026, 4, 10)), DateTime.UtcNow);
        var (_, next30) = PlanningTask.Create(Guid.NewGuid(), SampleDetails(new DateOnly(2026, 5, 10)), DateTime.UtcNow);
        var (_, later) = PlanningTask.Create(Guid.NewGuid(), SampleDetails(new DateOnly(2026, 8, 1)), DateTime.UtcNow);

        overdue!.ComputeBucket(today).Should().Be(TaskBucket.Overdue);
        next30!.ComputeBucket(today).Should().Be(TaskBucket.Next30Days);
        later!.ComputeBucket(today).Should().Be(TaskBucket.Later);

        overdue.Complete(DateTime.UtcNow);
        overdue.ComputeBucket(today).Should().Be(TaskBucket.Done);
    }

    [Fact]
    public void Create_EnforcesPlanLimit_WhenOpenCountReachesMax()
    {
        var (result, task) = PlanningTask.Create(Guid.NewGuid(), SampleDetails(), DateTime.UtcNow, activeLimit: 10, currentOpenCount: 10);

        result.IsFailure.Should().BeTrue();
        task.Should().BeNull();
        result.Errors.Should().Contain(e => e.Error.Equals(TaskErrorCode.PlanLimitReached));
    }

    [Fact]
    public void Reopen_EnforcesPlanLimit_WhenOpenCountReachesMax()
    {
        var (_, task) = PlanningTask.Create(Guid.NewGuid(), SampleDetails(), DateTime.UtcNow);
        task!.Complete(DateTime.UtcNow);

        var res = task.Reopen(DateTime.UtcNow, activeLimit: 10, currentOpenCount: 10);

        res.IsFailure.Should().BeTrue();
        res.Errors.Should().Contain(e => e.Error.Equals(TaskErrorCode.PlanLimitReached));
        task.DoneAt.Should().NotBeNull();
    }

    [Fact]
    public void Create_Fails_WhenExpectedAmountProvidedWithoutSubCategory()
    {
        var (result, task) = PlanningTask.Create(Guid.NewGuid(), SampleDetails(expectedAmount: 96m, expectedSubCat: null), DateTime.UtcNow);

        result.IsFailure.Should().BeTrue();
        task.Should().BeNull();
        result.Errors.Should().Contain(e => e.Error.Equals(TaskErrorCode.InvalidExpectedMovement));
    }
}
