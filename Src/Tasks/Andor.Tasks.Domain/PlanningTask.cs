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

public static class TaskErrorCode
{
    public static readonly DomainErrorCode InvalidTitle = DomainErrorCode.New(6_201);
    public static readonly DomainErrorCode InvalidExpectedMovement = DomainErrorCode.New(6_202);
    public static readonly DomainErrorCode PlanLimitReached = DomainErrorCode.New(6_203);
    public static readonly DomainErrorCode NotFound = DomainErrorCode.New(6_204);
    public static readonly DomainErrorCode Forbidden = DomainErrorCode.New(6_205);
}

public record PlanningTaskDetails(
    string Title,
    string? Note,
    DateOnly? DueDate,
    Guid? AssetId,
    Guid? GoalId,
    decimal? ExpectedAmount,
    Guid? ExpectedSubCategoryId,
    Guid? ExpectedPaymentMethodId);

public sealed class PlanningTask
{
    private PlanningTask()
    {
    }

    private PlanningTask(Guid id, Guid accountId, PlanningTaskDetails details, DateTime utcNow)
    {
        Id = id;
        AccountId = accountId;
        Apply(details);
        CreatedAt = utcNow;
        UpdatedAt = utcNow;
    }

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string? Note { get; private set; }
    public DateOnly? DueDate { get; private set; }
    public DateTime? DoneAt { get; private set; }
    public Guid? AssetId { get; private set; }
    public Guid? GoalId { get; private set; }
    public decimal? ExpectedAmount { get; private set; }
    public Guid? ExpectedSubCategoryId { get; private set; }
    public Guid? ExpectedPaymentMethodId { get; private set; }
    public Guid? ExpectedMovementId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    public static (DomainResult Result, PlanningTask? Task) Create(
        Guid accountId,
        PlanningTaskDetails details,
        DateTime utcNow,
        int? activeLimit = null,
        int currentOpenCount = 0)
    {
        if (activeLimit.HasValue && currentOpenCount >= activeLimit.Value)
        {
            return (DomainResult.Failure(errors: [new Notification("tasks.max", $"Open tasks limit ({activeLimit.Value}) reached for your current plan.", TaskErrorCode.PlanLimitReached)]), null);
        }

        var validation = Validate(details);
        if (validation.IsFailure)
        {
            return (validation, null);
        }

        var task = new PlanningTask(Guid.NewGuid(), accountId, details, utcNow);
        return (DomainResult.Success(), task);
    }

    public DomainResult Update(PlanningTaskDetails details, DateTime utcNow)
    {
        var validation = Validate(details);
        if (validation.IsFailure)
        {
            return validation;
        }

        Apply(details);
        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    public void Complete(DateTime utcNow)
    {
        DoneAt ??= utcNow;
        UpdatedAt = utcNow;
    }

    public DomainResult Reopen(DateTime utcNow, int? activeLimit = null, int currentOpenCount = 0)
    {
        if (DoneAt is not null && activeLimit.HasValue && currentOpenCount >= activeLimit.Value)
        {
            return DomainResult.Failure(errors: [new Notification("tasks.max", $"Open tasks limit ({activeLimit.Value}) reached for your current plan.", TaskErrorCode.PlanLimitReached)]);
        }

        DoneAt = null;
        UpdatedAt = utcNow;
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

    private void Apply(PlanningTaskDetails details)
    {
        Title = details.Title.Trim();
        Note = string.IsNullOrWhiteSpace(details.Note) ? null : details.Note.Trim();
        DueDate = details.DueDate;
        AssetId = details.AssetId;
        GoalId = details.GoalId;
        ExpectedAmount = details.ExpectedAmount;
        ExpectedSubCategoryId = details.ExpectedSubCategoryId;
        ExpectedPaymentMethodId = details.ExpectedPaymentMethodId;
    }

    private static DomainResult Validate(PlanningTaskDetails details)
    {
        var errors = new List<Notification>();
        if (string.IsNullOrWhiteSpace(details.Title) || details.Title.Trim().Length > 160)
        {
            errors.Add(new Notification("title", "Title is required and must be at most 160 characters.", TaskErrorCode.InvalidTitle));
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

        return errors.Count > 0 ? DomainResult.Failure(errors: errors) : DomainResult.Success();
    }
}
