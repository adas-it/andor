namespace Andor.Tasks.Domain;

/// <summary>Money set aside for an asset or project (never alters the account cash balance).</summary>
public sealed class PlanReservation
{
    private PlanReservation()
    {
    }

    public PlanReservation(
        Guid accountId,
        PlanSubjectType subjectType,
        Guid subjectId,
        decimal amount,
        DateOnly date,
        Guid userId,
        Guid? taskId,
        DateTime utcNow)
    {
        Id = Guid.NewGuid();
        AccountId = accountId;
        SubjectType = subjectType;
        SubjectId = subjectId;
        Amount = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
        Date = date;
        UserId = userId;
        TaskId = taskId;
        CreatedAt = utcNow;
    }

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public PlanSubjectType SubjectType { get; private set; }
    public Guid SubjectId { get; private set; }
    public decimal Amount { get; private set; }
    public DateOnly Date { get; private set; }
    public Guid UserId { get; private set; }
    public Guid? TaskId { get; private set; }
    public DateTime CreatedAt { get; private set; }
}
