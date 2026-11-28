using Andor.Foundation.Domain.Events;

namespace Andor.Accounts.Domain.AnnualBudgets.DomainEvents;

/// <summary>The planned amounts of a year were replaced. <c>Id</c> is the budget id.</summary>
public sealed record AnnualBudgetSavedDomainEvent : DomainEvent
{
    public required Guid AccountId { get; init; }
    public required int Year { get; init; }
    public required int Version { get; init; }
    public required int LineCount { get; init; }

    public static AnnualBudgetSavedDomainEvent FromAggregator(AnnualBudget entity, Guid userId)
        => new()
        {
            EventName = nameof(AnnualBudgetSavedDomainEvent),
            Id = entity.Id,
            AccountId = entity.AccountId,
            Year = entity.Year,
            Version = entity.Version,
            LineCount = entity.Lines.Count,
            UserId = userId,
        };
}
