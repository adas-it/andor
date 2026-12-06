using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Foundation.Domain.Events;

namespace Andor.Accounts.Domain.Accounts.DomainEvents;

public sealed record AccountCreatedDomainEvent : DomainEvent
{
    public string Name { get; init; } = string.Empty;

    public static AccountCreatedDomainEvent FromAggregator(Account entity, Guid userId)
        => new AccountCreatedDomainEvent() with
        {
            EventName = nameof(AccountCreatedDomainEvent),
            Id = entity.Id,
            Name = entity.Name!,
            UserId = userId
        };
}

public sealed record AccountDetailsUpdatedDomainEvent : DomainEvent
{
    public required string Name { get; init; }

    public static AccountDetailsUpdatedDomainEvent FromAggregator(Account entity, Guid userId)
        => new AccountDetailsUpdatedDomainEvent()
        {
            EventName = nameof(AccountDetailsUpdatedDomainEvent),
            Id = entity.Id,
            Name = entity.Name!,
            UserId = userId
        };
}

public sealed record AccountStartMonthSetDomainEvent : DomainEvent
{
    public required int Year { get; init; }
    public required int Month { get; init; }

    public static AccountStartMonthSetDomainEvent FromAggregator(Account entity, Guid userId)
        => new()
        {
            EventName = nameof(AccountStartMonthSetDomainEvent),
            Id = entity.Id,
            Year = entity.StartYear!.Value.Value,
            Month = entity.StartMonth!.Value.Value,
            UserId = userId
        };
}

public sealed record AccountDeletedDomainEvent : DomainEvent
{
    public string Name { get; init; } = string.Empty;

    public static AccountDeletedDomainEvent FromAggregator(Account entity, Guid userId)
        => new AccountDeletedDomainEvent() with
        {
            Id = entity.Id,
            Name = entity.Name!,
            UserId = userId
        };
}
public sealed record AccountCategoryAddedDomainEvent : DomainEvent
{
    public string Name { get; init; } = string.Empty;

    public static AccountCategoryAddedDomainEvent FromAggregator(Account entity, Guid userId)
        => new AccountCategoryAddedDomainEvent() with
        {
            Id = entity.Id,
            Name = entity.Name!,
            UserId = userId
        };
}
public sealed record AccountSubCategoryAddedDomainEvent : DomainEvent
{
    public string Name { get; init; } = string.Empty;

    public static AccountSubCategoryAddedDomainEvent FromAggregator(Account entity, Guid userId)
        => new AccountSubCategoryAddedDomainEvent() with
        {
            Id = entity.Id,
            Name = entity.Name!,
            UserId = userId
        };
}
public sealed record AccountPaymentMethodAddedDomainEvent : DomainEvent
{
    public string Name { get; init; } = string.Empty;

    public static AccountPaymentMethodAddedDomainEvent FromAggregator(Account entity, Guid userId)
        => new AccountPaymentMethodAddedDomainEvent() with
        {
            Id = entity.Id,
            Name = entity.Name!,
            UserId = userId
        };
}
public sealed record AccountMemberAddedDomainEvent : DomainEvent
{
    public string Name { get; init; } = string.Empty;

    public static AccountMemberAddedDomainEvent FromAggregator(Account entity, Guid userId)
        => new AccountMemberAddedDomainEvent() with
        {
            Id = entity.Id,
            Name = entity.Name!,
            UserId = userId
        };
}
public sealed record AccountMemberRemovedDomainEvent : DomainEvent
{
    public string Name { get; init; } = string.Empty;

    public static AccountMemberRemovedDomainEvent FromAggregator(Account entity, Guid userId)
        => new AccountMemberRemovedDomainEvent() with
        {
            Id = entity.Id,
            Name = entity.Name!,
            UserId = userId
        };
}
public sealed record AccountMemberInvitedDomainEvent : DomainEvent
{
    public string Name { get; init; } = string.Empty;

    public static AccountMemberInvitedDomainEvent FromAggregator(Account entity, Guid userId)
        => new AccountMemberInvitedDomainEvent() with
        {
            Id = entity.Id,
            Name = entity.Name!,
            UserId = userId
        };
}
public sealed record AccountMemberInviteAcceptedDomainEvent : DomainEvent
{
    public string Name { get; init; } = string.Empty;
    public Guid InviteId { get; init; }
    public Guid InvitedUserId { get; init; }

    public static AccountMemberInviteAcceptedDomainEvent FromAggregator(Account entity, Guid inviteId, Guid invitedUserId, Guid userId)
        => new AccountMemberInviteAcceptedDomainEvent() with
        {
            Id = entity.Id,
            Name = entity.Name!,
            InviteId = inviteId,
            InvitedUserId = invitedUserId,
            UserId = userId
        };
}
public sealed record AccountMemberInviteDeclinedDomainEvent : DomainEvent
{
    public string Name { get; init; } = string.Empty;
    public Guid InviteId { get; init; }
    public Guid InvitedUserId { get; init; }

    public static AccountMemberInviteDeclinedDomainEvent FromAggregator(Account entity, Guid inviteId, Guid invitedUserId, Guid userId)
        => new AccountMemberInviteDeclinedDomainEvent() with
        {
            Id = entity.Id,
            Name = entity.Name!,
            InviteId = inviteId,
            InvitedUserId = invitedUserId,
            UserId = userId
        };
}
public sealed record AccountInviteUserLinkedDomainEvent : DomainEvent
{
    public string Name { get; init; } = string.Empty;

    public static AccountInviteUserLinkedDomainEvent FromAggregator(Account entity, Guid userId)
        => new AccountInviteUserLinkedDomainEvent() with
        {
            Id = entity.Id,
            Name = entity.Name!,
            UserId = userId
        };
}
public sealed record AccountFinancialMovementAddedDomainEvent : DomainEvent
{
    public string Name { get; init; } = string.Empty;
    public Guid FinancialMovementId { get; init; }
    public DateTime Date { get; init; }
    public string? Description { get; init; }
    public Guid SubCategoryId { get; init; }
    public Guid PaymentMethodId { get; init; }
    public decimal Value { get; init; }
    public int Status { get; init; }
    public int Type { get; init; }

    /// <summary>False for a credit card purchase: the cash flow ignores it (its invoice payment counts).</summary>
    public bool AffectsBalance { get; init; } = true;

    public static AccountFinancialMovementAddedDomainEvent FromAggregator(Account entity, FinancialMovement movement, Guid userId)
        => new AccountFinancialMovementAddedDomainEvent() with
        {
            Id = entity.Id,
            Name = entity.Name!,
            UserId = userId,
            FinancialMovementId = movement.Id,
            Date = movement.Date,
            Description = movement.Description,
            SubCategoryId = movement.SubCategoryId?.Value ?? Guid.Empty,
            AffectsBalance = movement.AffectsBalance,
            PaymentMethodId = movement.PaymentMethodId,
            Value = movement.Value,
            Status = movement.Status.Key,
            Type = movement.Type.Key,
        };
}
public sealed record AccountFinancialMovementRemovedDomainEvent : DomainEvent
{
    public string Name { get; init; } = string.Empty;
    public Guid FinancialMovementId { get; init; }
    public DateTime Date { get; init; }
    public decimal Value { get; init; }
    public int Status { get; init; }
    public int Type { get; init; }
    public bool AffectsBalance { get; init; } = true;

    public static AccountFinancialMovementRemovedDomainEvent FromAggregator(Account entity, FinancialMovement movement, Guid userId)
        => new AccountFinancialMovementRemovedDomainEvent() with
        {
            AffectsBalance = movement.AffectsBalance,
            Id = entity.Id,
            Name = entity.Name!,
            UserId = userId,
            FinancialMovementId = movement.Id,
            Date = movement.Date,
            Value = movement.Value,
            Status = movement.Status.Key,
            Type = movement.Type.Key,
        };
}
public sealed record AccountFinancialMovementEditedDomainEvent : DomainEvent
{
    public string Name { get; init; } = string.Empty;
    public Guid FinancialMovementId { get; init; }
    public DateTime Date { get; init; }
    public int Type { get; init; }
    public decimal PreviousValue { get; init; }
    public int PreviousStatus { get; init; }
    public decimal Value { get; init; }
    public int Status { get; init; }
    public bool AffectsBalance { get; init; } = true;

    public static AccountFinancialMovementEditedDomainEvent FromAggregator(
        Account entity, FinancialMovement movement, decimal previousValue, MovementStatus previousStatus, Guid userId)
        => new AccountFinancialMovementEditedDomainEvent() with
        {
            AffectsBalance = movement.AffectsBalance,
            Id = entity.Id,
            Name = entity.Name!,
            UserId = userId,
            FinancialMovementId = movement.Id,
            Date = movement.Date,
            Type = movement.Type.Key,
            PreviousValue = previousValue,
            PreviousStatus = previousStatus.Key,
            Value = movement.Value,
            Status = movement.Status.Key,
        };
}

/// <summary>A category, subcategory or payment method of the account was updated, deleted, (de)activated.</summary>
public sealed record AccountClassificationChangedDomainEvent : DomainEvent
{
    public required string Entity { get; init; }
    public required Guid EntityId { get; init; }
    public required string Change { get; init; }

    public static AccountClassificationChangedDomainEvent FromAggregator(Account entity, string kind, Guid entityId, string change, Guid userId)
        => new()
        {
            EventName = nameof(AccountClassificationChangedDomainEvent),
            Id = entity.Id,
            Entity = kind,
            EntityId = entityId,
            Change = change,
            UserId = userId,
        };
}

/// <summary>A spreadsheet import created <see cref="Count"/> movements (to tell the other members).</summary>
public sealed record AccountFinancialMovementsImportedDomainEvent : DomainEvent
{
    public required Guid BatchId { get; init; }
    public required int Count { get; init; }
    public string FileName { get; init; } = string.Empty;
}

/// <summary>Someone restored the version before another member's edit; that member is notified.</summary>
public sealed record FinancialMovementEditRevertedDomainEvent : DomainEvent
{
    public required Guid FinancialMovementId { get; init; }
    public required string MovementName { get; init; }
    /// <summary>Who made the reverted edit (to notify).</summary>
    public Guid? EditorUserId { get; init; }
    public IReadOnlyList<string> Fields { get; init; } = [];
}
