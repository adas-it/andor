using Andor.Accounts.Domain.FinancialMovements;
using Andor.Foundation.Domain.Events;

namespace Andor.Accounts.Domain.Accounts.DomainEvents;

/// <summary>
/// What the movement history shows about a change. It travels in the movement's domain event and is written by the
/// history consumer; <see cref="Id"/> is the id of the history row, so a redelivered message writes nothing twice.
/// </summary>
public sealed record MovementHistoryEntry
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public MovementEventAction Action { get; init; }

    /// <summary>Null = the system.</summary>
    public Guid? ActorUserId { get; init; }

    public MovementEventOrigin Origin { get; init; }
    public DateTime OccurredAt { get; init; }
    public IReadOnlyList<MovementDiff> Diffs { get; init; } = [];
    public string? OriginDetail { get; init; }
    public string? FileName { get; init; }
    public Guid? RevertOfEventId { get; init; }

    /// <summary>The state before the change, to restore it (also all that is left of a purged movement).</summary>
    public MovementState? Before { get; init; }
}

/// <summary>The account history item of a change, written by the account history consumer.</summary>
public sealed record AccountHistoryEntry
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid? ActorUserId { get; init; }
    public string Kind { get; init; } = string.Empty;
    public string Action { get; init; } = string.Empty;
    public string? Subject { get; init; }
    public IReadOnlyList<AccountEventDiff>? Diffs { get; init; }
    public string? Meta { get; init; }
    public string? RefType { get; init; }
    public Guid? RefId { get; init; }
    public DateTime OccurredAt { get; init; }
}

/// <summary>A change of the account, its members or its classification.</summary>
public abstract record AccountChangeDomainEvent : DomainEvent
{
    /// <summary>Null when the change is not part of the account history.</summary>
    public AccountHistoryEntry? AccountHistory { get; init; }
}

/// <summary>
/// One change of one movement: the only event it raises. Each consumer does its own part from it (balance, history,
/// chat, notices).
/// </summary>
public abstract record MovementDomainEvent : DomainEvent
{
    /// <summary>Name of the account.</summary>
    public string Name { get; init; } = string.Empty;

    public Guid FinancialMovementId { get; init; }
    public string MovementName { get; init; } = string.Empty;
    public Guid CreatorUserId { get; init; }

    /// <summary>
    /// True when a person acted on this movement itself, not a side effect (fee of a deleted advance, recurrence).
    /// </summary>
    public bool DirectChange { get; init; }

    public MovementHistoryEntry? MovementHistory { get; init; }
}
