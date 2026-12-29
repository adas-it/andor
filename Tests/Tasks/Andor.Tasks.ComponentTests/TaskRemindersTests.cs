using Andor.Tasks.Application;
using Andor.Tasks.Contracts;
using Andor.Tasks.Domain;
using Andor.Tasks.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Andor.Tasks.ComponentTests;

public sealed class TaskRemindersTests
{
    private const string Lisbon = "Europe/Lisbon";
    private static readonly DateTime Now = new(2027, 1, 2, 8, 0, 0, DateTimeKind.Utc);
    private static readonly Guid AccountId = Guid.NewGuid();
    private static readonly Guid Creator = Guid.NewGuid();
    private static readonly Guid Spouse = Guid.NewGuid();

    private readonly string _db = Guid.NewGuid().ToString();
    private readonly Mock<IAccountsGateway> _accounts = new();
    private readonly List<TaskReminderNotice> _sent = [];
    private readonly Clock _clock = new(Now);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public TaskRemindersTests()
    {
        _accounts.Setup(a => a.GetPlanningAccessAsync(AccountId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlanningAccessDto(AccountId, true, true, true, Creator, "EUR", null, null, null));
        _accounts.Setup(a => a.IsMemberAsync(AccountId, Spouse, It.IsAny<CancellationToken>())).ReturnsAsync(true);
    }

    private static PlanningTaskDetails Details(TaskReminder? reminder, DateOnly? due, TaskRepeat repeat = TaskRepeat.None,
        Guid? responsible = null, DateOnly? until = null)
        => new("Top up the school account", null, due, null, null, null, null, null, Repeat: repeat, RepeatUntil: until,
            ResponsibleUserId: responsible, Reminder: reminder, ReminderUserId: Creator);

    private static TaskReminder At(int hour, int daysBefore = 0, string? text = null, string zone = Lisbon)
        => new(daysBefore, new TimeOnly(hour, 0), zone, text);

    private static PlanningTask Create(PlanningTaskDetails details, DateTime? now = null)
    {
        var (result, task) = PlanningTask.Create(AccountId, details, now ?? Now);
        result.IsSuccess.Should().BeTrue();
        return task!;
    }

    // ---- when ----

    [Fact]
    public void TheReminder_IsAtTheLocalTime_AlsoAfterTheClocksChange()
    {
        var task = Create(Details(At(9), new DateOnly(2027, 3, 5), TaskRepeat.Monthly));
        task.RemindAtUtc.Should().Be(new DateTime(2027, 3, 5, 9, 0, 0, DateTimeKind.Utc));

        task.MarkReminderSent(new DateTime(2027, 3, 5, 9, 0, 30, DateTimeKind.Utc));

        // summer time in Lisbon since March 28
        task.RemindAtUtc.Should().Be(new DateTime(2027, 4, 5, 8, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void ATimeSkippedByTheClockChange_MovesOneHourOn()
        => new TaskReminder(0, new TimeOnly(1, 30), Lisbon).InstantFor(new DateOnly(2027, 3, 28))
            .Should().Be(new DateTime(2027, 3, 28, 1, 30, 0, DateTimeKind.Utc));

    [Fact]
    public void ARepeatingTaskNobodyCompletes_IsRemindedEveryMonth_KeepingTheDay31()
    {
        var task = Create(Details(At(9), new DateOnly(2027, 1, 31), TaskRepeat.Monthly));
        task.MarkReminderSent(task.RemindAtUtc!.Value);
        task.RemindAtUtc.Should().Be(new DateTime(2027, 2, 28, 9, 0, 0, DateTimeKind.Utc));
        task.MarkReminderSent(task.RemindAtUtc!.Value);
        DateOnly.FromDateTime(task.RemindAtUtc!.Value).Should().Be(new DateOnly(2027, 3, 31));
    }

    [Fact]
    public void AOneOffTask_IsRemindedOnce_AndNeverForAMomentThatPassed()
    {
        var task = Create(Details(At(9), new DateOnly(2027, 1, 5)));
        task.MarkReminderSent(task.RemindAtUtc!.Value);
        task.RemindAtUtc.Should().BeNull();

        Create(Details(At(7), new DateOnly(2027, 1, 2))).RemindAtUtc.Should().BeNull();
    }

    [Fact]
    public void TheRepetitionEnds_WithItsLastDate()
    {
        var task = Create(Details(At(9), new DateOnly(2027, 1, 5), TaskRepeat.Monthly, until: new DateOnly(2027, 2, 5)));
        task.MarkReminderSent(task.RemindAtUtc!.Value);
        task.RemindAtUtc.Should().NotBeNull();
        task.MarkReminderSent(task.RemindAtUtc!.Value);
        task.RemindAtUtc.Should().BeNull();
    }

    [Fact]
    public void TheNextOccurrence_KeepsTheReminder_AndDoesNotRepeatOneAlreadyGiven()
    {
        var task = Create(Details(At(9), new DateOnly(2027, 1, 5), TaskRepeat.Monthly, Spouse));
        var late = new DateTime(2027, 2, 10, 12, 0, 0, DateTimeKind.Utc);
        task.Complete(late);

        var next = task.TryCreateNextOccurrence(null, late)!;

        next.DueDate.Should().Be(new DateOnly(2027, 2, 5));
        next.Reminder.Should().Be(task.Reminder);
        next.ReminderRecipientId.Should().Be(Spouse);
        next.RemindAtUtc.Should().Be(new DateTime(2027, 3, 5, 9, 0, 0, DateTimeKind.Utc));
        next.IsUntouchedOccurrenceOf(task).Should().BeTrue();
    }

    [Theory]
    [InlineData(-1, Lisbon, null, true)]
    [InlineData(61, Lisbon, null, true)]
    [InlineData(0, "Mars/Olympus", null, true)]
    [InlineData(0, "", null, true)]
    [InlineData(0, Lisbon, 201, true)]
    [InlineData(0, Lisbon, null, false)]
    public void AnInvalidReminder_IsRefused(int days, string zone, int? textLength, bool withDate)
    {
        var text = textLength is { } length ? new string('x', length) : null;
        var (result, task) = PlanningTask.Create(AccountId, Details(At(9, days, text, zone), withDate ? new DateOnly(2027, 1, 5) : null), Now);
        result.IsFailure.Should().BeTrue();
        task.Should().BeNull();
    }

    // ---- who ----

    [Fact]
    public void WhenTheResponsibleLeaves_TheReminderGoesToWhoTurnedItOn_AndWithNobodyItStops()
    {
        var task = Create(Details(At(9), new DateOnly(2027, 1, 5), TaskRepeat.Monthly, Spouse));
        task.RemoveMember(Spouse, Now);
        task.ReminderRecipientId.Should().Be(Creator);
        task.RemindAtUtc.Should().NotBeNull();

        task.RemoveMember(Creator, Now);
        task.RemindAtUtc.Should().BeNull();
    }

    [Fact]
    public async Task ATask_CanOnlyBeAssignedToAMember()
    {
        var service = Service();
        var request = new CreateTaskRequest(AccountId, "T", null, null, null, null, null, null, null, ResponsibleUserId: Guid.NewGuid());

        var refused = await service.CreateAsync(request, Creator, Token);
        refused.Errors.Should().Contain(e => e.Code == (int)TaskErrorCode.ResponsibleNotMember);

        var created = await service.CreateAsync(request with { ResponsibleUserId = Spouse }, Creator, Token);
        created.IsSuccess.Should().BeTrue();

        var update = new UpdateTaskRequest(AccountId, "T", null, null, null, null, null, null, null, ResponsibleUserId: Guid.NewGuid());
        (await service.UpdateAsync(created.Data!.Id, update, Creator, Token)).Errors
            .Should().Contain(e => e.Code == (int)TaskErrorCode.ResponsibleNotMember);

        var batch = new CreateTasksBatchRequest(1, Guid.NewGuid(), [new BatchTaskItemRequest("A", null, null, null, null, null, ResponsibleUserId: Guid.NewGuid())]);
        (await service.CreateBatchAsync(AccountId, batch, Token)).Errors.Should().Contain(e => e.Code == (int)TaskErrorCode.ResponsibleNotMember);
    }

    // ---- the run ----

    [Fact]
    public async Task TheRun_SendsWhatIsDue_OnceAndSchedulesTheNext()
    {
        var created = await CreateAsync(new DateOnly(2027, 1, 5), "Put 80 € in the school card");
        created.RemindAtUtc.Should().Be(new DateTime(2027, 1, 5, 9, 0, 0, DateTimeKind.Utc));
        (await RunAsync()).Should().Be(0);

        _clock.Now = new DateTime(2027, 1, 5, 9, 0, 20, DateTimeKind.Utc);
        (await RunAsync()).Should().Be(1);
        (await RunAsync()).Should().Be(0);

        var notice = _sent.Single();
        notice.UserId.Should().Be(Spouse);
        notice.Type.Should().Be("task-reminder");
        notice.Values["<text>"].Should().Be("Put 80 € in the school card");
        notice.Values["<path>"].Should().Be($"/tasks?account={AccountId}&task={created.Id}");
        notice.IdempotencyKey.Should().Be($"task-reminder:{created.Id:N}:202701050900");

        await using var context = Context();
        (await context.Tasks.SingleAsync(Token)).RemindAtUtc.Should().Be(new DateTime(2027, 2, 5, 9, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task ACompletedTask_IsNotReminded_ButItsNextOccurrenceIs()
    {
        var created = await CreateAsync(new DateOnly(2027, 1, 5), null);
        (await Service().CompleteAsync(AccountId, created.Id, Creator, Token)).IsSuccess.Should().BeTrue();

        _clock.Now = new DateTime(2027, 1, 5, 10, 0, 0, DateTimeKind.Utc);
        (await RunAsync()).Should().Be(0);

        _clock.Now = new DateTime(2027, 2, 5, 9, 0, 0, DateTimeKind.Utc);
        (await RunAsync()).Should().Be(1);
        _sent.Single().Values["<text>"].Should().Be("School");
    }

    [Fact]
    public async Task CompletingARepeatingTaskWithoutCost_CreatesTheNextOne_AndReopeningRemovesIt()
    {
        var created = await CreateAsync(new DateOnly(2027, 1, 5), null);
        await Service().CompleteAsync(AccountId, created.Id, Creator, Token);
        await using (var context = Context())
        {
            (await context.Tasks.SingleAsync(t => t.PreviousTaskId == created.Id, Token)).DueDate.Should().Be(new DateOnly(2027, 2, 5));
        }

        (await Service().ReopenAsync(AccountId, created.Id, Creator, Token)).IsSuccess.Should().BeTrue();
        await using var after = Context();
        (await after.Tasks.CountAsync(Token)).Should().Be(1);
    }

    [Fact]
    public async Task ASendThatFails_IsTriedAgain_AndDoesNotStopTheOthers()
    {
        await CreateAsync(new DateOnly(2027, 1, 5), "first");
        await CreateAsync(new DateOnly(2027, 1, 5), "second");
        _clock.Now = new DateTime(2027, 1, 5, 9, 1, 0, DateTimeKind.Utc);

        (await RunAsync(failOn: "first")).Should().Be(1);
        (await RunAsync()).Should().Be(1);
        _sent.Select(n => n.Values["<text>"]).Should().Equal("second", "first");
    }

    [Fact]
    public void ANoticeBeforeTheDay_SaysTheDay()
    {
        var task = Create(Details(At(9, daysBefore: 3), new DateOnly(2027, 1, 8), responsible: Spouse));
        TaskRemindersRunner.NoticeOf(task)!.Values["<text>"].Should().Be("Top up the school account (08/01)");
        TaskRemindersRunner.NoticeOf(Create(Details(null, null))).Should().BeNull();
    }

    [Fact]
    public async Task WhenAMemberLeaves_TheTasksOfTheAccountForgetThem()
    {
        await CreateAsync(new DateOnly(2027, 1, 5), null);
        await Service().OnMemberRemovedAsync(AccountId, Spouse, Token);

        await using var context = Context();
        var task = await context.Tasks.SingleAsync(Token);
        task.ResponsibleUserId.Should().BeNull();
        task.ReminderRecipientId.Should().Be(Creator);
    }

    [Fact]
    public async Task TurningTheReminderOff_ClearsIt_AndEditingKeepsWhoTurnedItOn()
    {
        var created = await CreateAsync(new DateOnly(2027, 1, 5), null);
        var editor = Guid.NewGuid();
        var request = new UpdateTaskRequest(AccountId, "School", null, new DateOnly(2027, 1, 10), null, null, null, null, null,
            Reminder: new TaskReminderDto(1, new TimeOnly(20, 30), "America/Sao_Paulo", " "));

        var edited = (await Service().UpdateAsync(created.Id, request, editor, Token)).Data!;
        edited.ReminderUserId.Should().Be(Creator);
        edited.Reminder!.Text.Should().BeNull();
        edited.RemindAtUtc.Should().Be(new DateTime(2027, 1, 9, 23, 30, 0, DateTimeKind.Utc));

        var off = (await Service().UpdateAsync(created.Id, request with { Reminder = null }, editor, Token)).Data!;
        off.Reminder.Should().BeNull();
        off.ReminderUserId.Should().BeNull();
        off.RemindAtUtc.Should().BeNull();
    }

    private async Task<PlanningTaskOutput> CreateAsync(DateOnly due, string? text)
    {
        var result = await Service().CreateAsync(new CreateTaskRequest(AccountId, "School", null, due, null, null, null, null, null,
            Repeat: (int)TaskRepeat.Monthly, ResponsibleUserId: Spouse, Reminder: new TaskReminderDto(0, new TimeOnly(9, 0), Lisbon, text)),
            Creator, Token);
        result.IsSuccess.Should().BeTrue();
        return result.Data!;
    }

    private async Task<int> RunAsync(string? failOn = null)
    {
        var sender = new Mock<ITaskReminderSender>();
        sender.Setup(s => s.SendAsync(It.IsAny<TaskReminderNotice>(), It.IsAny<CancellationToken>()))
            .Returns((TaskReminderNotice notice, CancellationToken _) =>
            {
                if (notice.Values["<text>"] == failOn)
                {
                    throw new InvalidOperationException("queue down");
                }

                _sent.Add(notice);
                return Task.CompletedTask;
            });
        await using var context = Context();
        return await new TaskRemindersRunner(new TaskRepository(context), sender.Object, _clock, NullLogger<TaskRemindersRunner>.Instance).RunAsync(Token);
    }

    private TasksContext Context() => new(new DbContextOptionsBuilder<TasksContext>().UseInMemoryDatabase(_db).Options);

    private TasksService Service() => new(new TaskRepository(Context()), _accounts.Object, _clock);

    private sealed class Clock(DateTime now) : TimeProvider
    {
        public DateTime Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
    }
}
