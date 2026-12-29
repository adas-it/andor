using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Tasks.Domain;

public enum TaskBucket
{
    Overdue = 1,
    Next30Days = 2,
    Later = 3,
    Done = 4
}

public enum TaskRepeat
{
    None = 0,
    Monthly = 1,
    Yearly = 2
}

public enum PlanSubjectType
{
    Asset = 1,
    Project = 2
}

public static class TaskErrorCode
{
    public static readonly DomainErrorCode InvalidTitle = DomainErrorCode.New(6_201);
    public static readonly DomainErrorCode InvalidExpectedMovement = DomainErrorCode.New(6_202);
    public static readonly DomainErrorCode PlanLimitReached = DomainErrorCode.New(6_203);
    public static readonly DomainErrorCode NotFound = DomainErrorCode.New(6_204);
    public static readonly DomainErrorCode Forbidden = DomainErrorCode.New(6_205);
    public static readonly DomainErrorCode MovementNotCreated = DomainErrorCode.New(6_206);
    public static readonly DomainErrorCode NextOccurrenceKept = DomainErrorCode.New(6_207);
    public static readonly DomainErrorCode ReservationCapped = DomainErrorCode.New(6_208);
    public static readonly DomainErrorCode InvalidReminder = DomainErrorCode.New(6_209);
    public static readonly DomainErrorCode ResponsibleNotMember = DomainErrorCode.New(6_210);
    public static readonly DomainErrorCode ConcurrencyConflict = DomainErrorCode.New(6_299);
}

public record PlanningTaskDetails(
    string Title,
    string? Note,
    DateOnly? DueDate,
    Guid? AssetId,
    Guid? GoalId,
    decimal? ExpectedAmount,
    Guid? ExpectedSubCategoryId,
    Guid? ExpectedPaymentMethodId,
    decimal? UnitAmount = null,
    decimal Quantity = 1m,
    TaskRepeat Repeat = TaskRepeat.None,
    DateOnly? RepeatUntil = null,
    Guid? ResponsibleUserId = null,
    TaskReminder? Reminder = null,
    Guid? ReminderUserId = null);

public sealed class PlanningTask
{
    private PlanningTask()
    {
    }

    private PlanningTask(Guid id, Guid accountId, PlanningTaskDetails details, DateTime utcNow, byte? anchorDay = null, Guid? previousTaskId = null)
    {
        Id = id;
        AccountId = accountId;
        Apply(details, isNew: true);
        if (anchorDay.HasValue)
        {
            AnchorDay = anchorDay;
        }
        else if (DueDate.HasValue && Repeat != TaskRepeat.None)
        {
            AnchorDay = (byte)DueDate.Value.Day;
        }

        PreviousTaskId = previousTaskId;
        CreatedAt = utcNow;
        UpdatedAt = utcNow;
        ScheduleReminder(utcNow);
    }

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string? Note { get; private set; }
    public DateOnly? DueDate { get; private set; }
    public DateTime? DoneAt { get; private set; }
    public Guid? AssetId { get; private set; }
    public Guid? GoalId { get; private set; }
    public decimal? UnitAmount { get; private set; }
    public decimal Quantity { get; private set; } = 1m;
    public decimal? ExpectedAmount { get; private set; }
    public Guid? ExpectedSubCategoryId { get; private set; }
    public Guid? ExpectedPaymentMethodId { get; private set; }
    public Guid? ExpectedMovementId { get; private set; }
    public TaskRepeat Repeat { get; private set; } = TaskRepeat.None;
    public DateOnly? RepeatUntil { get; private set; }
    public byte? AnchorDay { get; private set; }
    public Guid? PreviousTaskId { get; private set; }
    public Guid? ResponsibleUserId { get; private set; }
    public decimal? PaidAmount { get; private set; }
    public DateOnly? PaidOn { get; private set; }
    public Guid? PaidByUserId { get; private set; }
    public decimal PaidFromReserve { get; private set; }
    public bool LinkedExistingMovement { get; private set; }
    public int? ReminderDaysBefore { get; private set; }
    public TimeOnly? ReminderTime { get; private set; }
    public string? ReminderTimeZone { get; private set; }
    public string? ReminderText { get; private set; }

    /// <summary>Who turned the reminder on: receives it while the task has no responsible person.</summary>
    public Guid? ReminderUserId { get; private set; }

    /// <summary>When the next reminder goes out (UTC); null when there is none to send.</summary>
    public DateTime? RemindAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    public bool HasCost => (ExpectedAmount ?? 0m) > 0m;

    public TaskReminder? Reminder => ReminderDaysBefore is { } days && ReminderTime is { } time && ReminderTimeZone is { } zone
        ? new TaskReminder(days, time, zone, ReminderText)
        : null;

    public Guid? ReminderRecipientId => ResponsibleUserId ?? ReminderUserId;

    public string MovementState
    {
        get
        {
            if (!HasCost)
            {
                return "none";
            }

            if (ExpectedMovementId is null)
            {
                return "missing";
            }

            return PaidOn.HasValue || DoneAt.HasValue && PaidAmount.HasValue ? "paid" : "planned";
        }
    }

    public static (DomainResult Result, PlanningTask? Task) Create(
        Guid accountId,
        PlanningTaskDetails details,
        DateTime utcNow,
        int? activeLimit = null,
        int currentOpenCount = 0,
        byte? anchorDay = null,
        Guid? previousTaskId = null)
    {
        if (activeLimit.HasValue && currentOpenCount >= activeLimit.Value)
        {
            return (DomainResult.Failure(errors: [new Notification("tasks.max", $"Open tasks limit ({activeLimit.Value}) reached for your current plan.", TaskErrorCode.PlanLimitReached)]), null);
        }

        var normalized = NormalizeAmounts(details);
        var validation = Validate(normalized, enforceSingleSubject: true);
        if (validation.IsFailure)
        {
            return (validation, null);
        }

        var task = new PlanningTask(Guid.NewGuid(), accountId, normalized, utcNow, anchorDay, previousTaskId);
        return (DomainResult.Success(), task);
    }

    public DomainResult Update(PlanningTaskDetails details, DateTime utcNow)
    {
        var normalized = NormalizeAmounts(details);
        // Existing rows that already had both AssetId and GoalId may keep both; otherwise enforce at most one.
        var enforceSingleSubject = !(AssetId.HasValue && GoalId.HasValue && normalized.AssetId == AssetId && normalized.GoalId == GoalId);
        var validation = Validate(normalized, enforceSingleSubject);
        if (validation.IsFailure)
        {
            return validation;
        }

        var previousDue = DueDate;
        var previousReminder = Reminder;
        var previousSchedule = (DueDate, Repeat, RepeatUntil);
        Apply(normalized, isNew: false);
        if (Repeat != TaskRepeat.None && DueDate.HasValue && (AnchorDay is null || previousDue != DueDate))
        {
            AnchorDay = (byte)DueDate.Value.Day;
        }
        else if (Repeat == TaskRepeat.None)
        {
            AnchorDay = null;
        }

        if (RemindAtUtc is null || previousReminder != Reminder || previousSchedule != (DueDate, Repeat, RepeatUntil))
        {
            ScheduleReminder(utcNow);
        }

        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    /// <summary>The reminder of <see cref="RemindAtUtc"/> went out: a repeating task is reminded again in its next period, done or not.</summary>
    public void MarkReminderSent(DateTime utcNow) => ScheduleReminder(utcNow);

    /// <summary>
    /// Someone left the account: they are no longer responsible for the task, and a reminder only they would receive is turned off.
    /// </summary>
    public void RemoveMember(Guid userId, DateTime utcNow)
    {
        if (ResponsibleUserId == userId)
        {
            ResponsibleUserId = null;
        }

        if (ReminderUserId == userId)
        {
            ReminderUserId = null;
        }

        if (ReminderRecipientId is null)
        {
            RemindAtUtc = null;
        }

        UpdatedAt = utcNow;
    }

    /// <summary>
    /// The first reminder after now. A moment that has passed is not sent late: a one-off task gets none and a repeating
    /// one waits for its next period.
    /// </summary>
    private void ScheduleReminder(DateTime utcNow)
    {
        RemindAtUtc = null;
        if (Reminder is not { } reminder || ReminderRecipientId is null || DueDate is not { } due)
        {
            return;
        }

        for (var step = 0; step < 1200; step++)
        {
            var occurrence = step == 0 ? due : PlanSummaryCalculator.NextDue(due, Repeat, step, AnchorDay);
            if (step > 0 && RepeatUntil is { } until && occurrence > until)
            {
                return;
            }

            var instant = reminder.InstantFor(occurrence);
            if (instant > utcNow)
            {
                RemindAtUtc = instant;
                return;
            }

            if (Repeat == TaskRepeat.None)
            {
                return;
            }
        }
    }

    public void Complete(DateTime utcNow)
    {
        DoneAt ??= utcNow;
        UpdatedAt = utcNow;
    }

    public void MarkPaid(
        decimal paidAmount,
        DateOnly paidOn,
        Guid? paidByUserId,
        decimal paidFromReserve,
        bool linkedExistingMovement,
        Guid? movementId,
        DateTime utcNow)
    {
        PaidAmount = decimal.Round(paidAmount, 2, MidpointRounding.AwayFromZero);
        PaidOn = paidOn;
        PaidByUserId = paidByUserId;
        PaidFromReserve = decimal.Round(Math.Max(0m, paidFromReserve), 2, MidpointRounding.AwayFromZero);
        LinkedExistingMovement = linkedExistingMovement;
        if (movementId.HasValue)
        {
            ExpectedMovementId = movementId.Value;
        }

        DoneAt ??= utcNow;
        UpdatedAt = utcNow;
    }

    public void UpdatePaymentDetails(decimal paidAmount, DateOnly paidOn, DateTime utcNow)
    {
        PaidAmount = decimal.Round(paidAmount, 2, MidpointRounding.AwayFromZero);
        PaidOn = paidOn;
        UpdatedAt = utcNow;
    }

    public decimal UndoPayment(DateTime utcNow)
    {
        var returnedReserve = PaidFromReserve;
        PaidAmount = null;
        PaidOn = null;
        PaidByUserId = null;
        PaidFromReserve = 0m;
        if (LinkedExistingMovement)
        {
            ExpectedMovementId = null;
            LinkedExistingMovement = false;
        }

        DoneAt = null;
        UpdatedAt = utcNow;
        ScheduleReminder(utcNow);
        return returnedReserve;
    }

    public DomainResult Reopen(DateTime utcNow, int? activeLimit = null, int currentOpenCount = 0)
    {
        if (DoneAt is not null && activeLimit.HasValue && currentOpenCount >= activeLimit.Value)
        {
            return DomainResult.Failure(errors: [new Notification("tasks.max", $"Open tasks limit ({activeLimit.Value}) reached for your current plan.", TaskErrorCode.PlanLimitReached)]);
        }

        DoneAt = null;
        UpdatedAt = utcNow;
        ScheduleReminder(utcNow);
        return DomainResult.Success();
    }

    public void AttachExpectedMovement(Guid movementId, DateTime utcNow)
    {
        ExpectedMovementId = movementId;
        UpdatedAt = utcNow;
    }

    /// <summary>Links the task to a movement that already exists, or removes the link; the task stays open.</summary>
    public void LinkMovement(Guid? movementId, DateTime utcNow)
    {
        ExpectedMovementId = movementId;
        UpdatedAt = utcNow;
    }

    public void SyncFromMovementChanged(decimal? amount, DateOnly? date, DateTime utcNow)
    {
        if (DoneAt.HasValue && PaidAmount.HasValue)
        {
            if (amount.HasValue && amount.Value > 0m)
            {
                PaidAmount = decimal.Round(amount.Value, 2, MidpointRounding.AwayFromZero);
            }

            if (date.HasValue)
            {
                PaidOn = date.Value;
            }
        }
        else
        {
            if (amount.HasValue && amount.Value > 0m)
            {
                var qty = Quantity > 0m ? Quantity : 1m;
                ExpectedAmount = decimal.Round(amount.Value, 2, MidpointRounding.AwayFromZero);
                UnitAmount = decimal.Round(amount.Value / qty, 2, MidpointRounding.AwayFromZero);
            }

            if (date.HasValue && DueDate != date.Value)
            {
                DueDate = date.Value;
                ScheduleReminder(utcNow);
            }
        }

        UpdatedAt = utcNow;
    }

    public void SyncFromMovementRemoved(DateTime utcNow)
    {
        ExpectedMovementId = null;
        PaidAmount = null;
        PaidOn = null;
        PaidByUserId = null;
        PaidFromReserve = 0m;
        LinkedExistingMovement = false;
        if (DoneAt.HasValue)
        {
            DoneAt = null;
            ScheduleReminder(utcNow);
        }

        UpdatedAt = utcNow;
    }

    public void ClearSubjectLink(PlanSubjectType subjectType, Guid subjectId, DateTime utcNow)
    {
        if (subjectType == PlanSubjectType.Asset && AssetId == subjectId)
        {
            AssetId = null;
            UpdatedAt = utcNow;
        }
        else if (subjectType == PlanSubjectType.Project && GoalId == subjectId)
        {
            GoalId = null;
            UpdatedAt = utcNow;
        }
    }

    public PlanningTask? TryCreateNextOccurrence(DateOnly? projectEnd, DateTime utcNow)
    {
        if (Repeat == TaskRepeat.None || !DueDate.HasValue)
        {
            return null;
        }

        var anchor = AnchorDay ?? (byte)DueDate.Value.Day;
        var nextDue = PlanSummaryCalculator.NextDue(DueDate.Value, Repeat, 1, anchor);
        if (RepeatUntil.HasValue && nextDue > RepeatUntil.Value)
        {
            return null;
        }

        if (projectEnd.HasValue && nextDue > projectEnd.Value)
        {
            return null;
        }

        var details = new PlanningTaskDetails(
            Title,
            Note,
            nextDue,
            AssetId,
            GoalId,
            ExpectedAmount,
            ExpectedSubCategoryId,
            ExpectedPaymentMethodId,
            UnitAmount,
            Quantity,
            Repeat,
            RepeatUntil,
            ResponsibleUserId,
            Reminder,
            ReminderUserId);

        var (res, next) = Create(AccountId, details, utcNow, anchorDay: anchor, previousTaskId: Id);
        return res.IsSuccess ? next : null;
    }

    public bool IsUntouchedOccurrenceOf(PlanningTask previous)
    {
        if (PreviousTaskId != previous.Id || DoneAt.HasValue || PaidOn.HasValue)
        {
            return false;
        }

        var anchor = previous.AnchorDay ?? (previous.DueDate.HasValue ? (byte)previous.DueDate.Value.Day : (byte)1);
        var expectedNextDue = previous.DueDate.HasValue
            ? PlanSummaryCalculator.NextDue(previous.DueDate.Value, previous.Repeat, 1, anchor)
            : (DateOnly?)null;

        return Title == previous.Title
            && Note == previous.Note
            && DueDate == expectedNextDue
            && UnitAmount == previous.UnitAmount
            && Quantity == previous.Quantity
            && ExpectedAmount == previous.ExpectedAmount
            && ExpectedSubCategoryId == previous.ExpectedSubCategoryId
            && Repeat == previous.Repeat
            && RepeatUntil == previous.RepeatUntil
            && Reminder == previous.Reminder;
    }

    public TaskBucket ComputeBucket(DateOnly today)
    {
        if (DoneAt is not null)
        {
            return TaskBucket.Done;
        }

        if (DueDate.HasValue)
        {
            if (DueDate.Value < today)
            {
                return TaskBucket.Overdue;
            }

            if (DueDate.Value <= today.AddDays(30))
            {
                return TaskBucket.Next30Days;
            }
        }

        return TaskBucket.Later;
    }

    private static PlanningTaskDetails NormalizeAmounts(PlanningTaskDetails details)
    {
        var qty = details.Quantity <= 0m ? 1m : decimal.Round(details.Quantity, 2, MidpointRounding.AwayFromZero);
        decimal? unit = details.UnitAmount;
        decimal? expected = details.ExpectedAmount;

        if (unit.HasValue)
        {
            unit = decimal.Round(unit.Value, 2, MidpointRounding.AwayFromZero);
            expected = decimal.Round(unit.Value * qty, 2, MidpointRounding.AwayFromZero);
        }
        else if (expected.HasValue)
        {
            expected = decimal.Round(expected.Value, 2, MidpointRounding.AwayFromZero);
            unit = expected;
            qty = 1m;
        }

        return details with
        {
            UnitAmount = unit,
            Quantity = qty,
            ExpectedAmount = expected,
            Reminder = details.Reminder?.Normalized(),
        };
    }

    private void Apply(PlanningTaskDetails details, bool isNew)
    {
        Title = details.Title.Trim();
        Note = string.IsNullOrWhiteSpace(details.Note) ? null : details.Note.Trim();
        DueDate = details.DueDate;
        AssetId = details.AssetId;
        GoalId = details.GoalId;
        UnitAmount = details.UnitAmount;
        Quantity = details.Quantity;
        ExpectedAmount = details.ExpectedAmount;
        ExpectedSubCategoryId = details.ExpectedSubCategoryId;
        ExpectedPaymentMethodId = details.ExpectedPaymentMethodId;
        Repeat = details.Repeat;
        RepeatUntil = details.Repeat == TaskRepeat.None ? null : details.RepeatUntil;
        ResponsibleUserId = details.ResponsibleUserId;
        ReminderDaysBefore = details.Reminder?.DaysBefore;
        ReminderTime = details.Reminder?.Time;
        ReminderTimeZone = details.Reminder?.TimeZone;
        ReminderText = details.Reminder?.Text;
        ReminderUserId = details.Reminder is null ? null : ReminderUserId ?? details.ReminderUserId;
        if (isNew && Repeat != TaskRepeat.None && DueDate.HasValue)
        {
            AnchorDay = (byte)DueDate.Value.Day;
        }
    }

    private static DomainResult Validate(PlanningTaskDetails details, bool enforceSingleSubject)
    {
        var errors = new List<Notification>();
        if (string.IsNullOrWhiteSpace(details.Title) || details.Title.Trim().Length > 160)
        {
            errors.Add(new Notification("title", "Title is required and must be at most 160 characters.", TaskErrorCode.InvalidTitle));
        }

        if (enforceSingleSubject && details.AssetId.HasValue && details.GoalId.HasValue)
        {
            errors.Add(new Notification("subject", "A task can belong to at most one asset or project.", TaskErrorCode.InvalidExpectedMovement));
        }

        if (details.ExpectedAmount.HasValue)
        {
            if (details.ExpectedAmount.Value <= 0m)
            {
                errors.Add(new Notification("expectedAmount", "Expected amount must be greater than zero.", TaskErrorCode.InvalidExpectedMovement));
            }

            if (!details.ExpectedSubCategoryId.HasValue)
            {
                errors.Add(new Notification("expectedSubCategoryId", "Subcategory is required when expected amount is set.", TaskErrorCode.InvalidExpectedMovement));
            }
        }

        if (details.Repeat != TaskRepeat.None && !details.DueDate.HasValue)
        {
            errors.Add(new Notification("dueDate", "Due date is required for repeating tasks.", TaskErrorCode.InvalidExpectedMovement));
        }

        if (details.RepeatUntil.HasValue && details.DueDate.HasValue && details.RepeatUntil.Value < details.DueDate.Value)
        {
            errors.Add(new Notification("repeatUntil", "Repeat end date cannot be before due date.", TaskErrorCode.InvalidExpectedMovement));
        }

        if (details.Reminder is { } reminder)
        {
            errors.AddRange(ValidateReminder(reminder, details.DueDate));
        }

        return errors.Count > 0 ? DomainResult.Failure(errors: errors) : DomainResult.Success();
    }

    private static IEnumerable<Notification> ValidateReminder(TaskReminder reminder, DateOnly? dueDate)
    {
        if (!dueDate.HasValue)
        {
            yield return new Notification("dueDate", "Due date is required for a reminder.", TaskErrorCode.InvalidReminder);
        }

        if (reminder.DaysBefore is < 0 or > TaskReminder.MaxDaysBefore)
        {
            yield return new Notification("reminder.daysBefore", $"Days before must be between 0 and {TaskReminder.MaxDaysBefore}.", TaskErrorCode.InvalidReminder);
        }

        if (!reminder.HasValidTimeZone)
        {
            yield return new Notification("reminder.timeZone", "Time zone is unknown.", TaskErrorCode.InvalidReminder);
        }

        if (reminder.Text?.Length > TaskReminder.TextMaxLength)
        {
            yield return new Notification("reminder.text", $"Reminder text must be at most {TaskReminder.TextMaxLength} characters.", TaskErrorCode.InvalidReminder);
        }
    }
}
