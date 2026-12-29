using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Foundation.Domain.Events;

namespace Andor.Accounts.Domain.Accounts.DomainEvents;

public sealed record AccountCreatedDomainEvent : AccountChangeDomainEvent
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

public sealed record AccountDetailsUpdatedDomainEvent : AccountChangeDomainEvent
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

public sealed record AccountStartMonthSetDomainEvent : AccountChangeDomainEvent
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

public sealed record AccountDeletedDomainEvent : AccountChangeDomainEvent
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
public sealed record AccountCategoryAddedDomainEvent : AccountChangeDomainEvent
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
public sealed record AccountSubCategoryAddedDomainEvent : AccountChangeDomainEvent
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
public sealed record AccountPaymentMethodAddedDomainEvent : AccountChangeDomainEvent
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
public sealed record AccountMemberAddedDomainEvent : AccountChangeDomainEvent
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
public sealed record AccountMemberRemovedDomainEvent : AccountChangeDomainEvent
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
public sealed record AccountMemberInvitedDomainEvent : AccountChangeDomainEvent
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
public sealed record AccountMemberInviteAcceptedDomainEvent : AccountChangeDomainEvent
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
public sealed record AccountMemberInviteDeclinedDomainEvent : AccountChangeDomainEvent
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
public sealed record AccountFinancialMovementAddedDomainEvent : MovementDomainEvent
{
    public DateTime Date { get; init; }
    public string? Description { get; init; }
    public Guid SubCategoryId { get; init; }
    public Guid PaymentMethodId { get; init; }
    public decimal Value { get; init; }
    public int Status { get; init; }
    public int Type { get; init; }
    public int? TransferKind { get; init; }

    /// <summary>False for a credit card purchase: the cash flow ignores it (its invoice payment counts).</summary>
    public bool AffectsBalance { get; init; } = true;

    public static AccountFinancialMovementAddedDomainEvent FromAggregator(Account entity, FinancialMovement movement, Guid userId)
        => new AccountFinancialMovementAddedDomainEvent() with
        {
            Id = entity.Id,
            Name = entity.Name!,
            UserId = userId,
            FinancialMovementId = movement.Id,
            MovementName = movement.Name,
            CreatorUserId = movement.CreatedByUserId,
            Date = movement.Date,
            Description = movement.Description,
            SubCategoryId = movement.SubCategoryId?.Value ?? Guid.Empty,
            AffectsBalance = movement.AffectsBalance,
            PaymentMethodId = movement.PaymentMethodId,
            Value = movement.Value,
            Status = movement.Status.Key,
            Type = movement.Type.Key,
            TransferKind = movement.TransferKind.HasValue ? (int)movement.TransferKind.Value : null,
        };
}
public sealed record AccountFinancialMovementRemovedDomainEvent : MovementDomainEvent
{
    public DateTime Date { get; init; }
    public decimal Value { get; init; }
    public int Status { get; init; }
    public int Type { get; init; }
    public int? TransferKind { get; init; }
    public bool AffectsBalance { get; init; } = true;

    public static AccountFinancialMovementRemovedDomainEvent FromAggregator(Account entity, FinancialMovement movement, Guid userId)
        => new AccountFinancialMovementRemovedDomainEvent() with
        {
            AffectsBalance = movement.AffectsBalance,
            Id = entity.Id,
            Name = entity.Name!,
            UserId = userId,
            FinancialMovementId = movement.Id,
            MovementName = movement.Name,
            CreatorUserId = movement.CreatedByUserId,
            Date = movement.Date,
            Value = movement.Value,
            Status = movement.Status.Key,
            Type = movement.Type.Key,
            TransferKind = movement.TransferKind.HasValue ? (int)movement.TransferKind.Value : null,
        };
}
public sealed record AccountFinancialMovementEditedDomainEvent : MovementDomainEvent
{
    /// <summary>Set when the edit moved the movement to another month, type or balance effect.</summary>
    public DateTime? PreviousDate { get; init; }
    public int? PreviousType { get; init; }
    public bool? PreviousAffectsBalance { get; init; }

    /// <summary>Revert only: whose edit was undone.</summary>
    public Guid? RevertedEditorUserId { get; init; }

    public DateTime Date { get; init; }
    public int Type { get; init; }
    public int? TransferKind { get; init; }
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
            MovementName = movement.Name,
            CreatorUserId = movement.CreatedByUserId,
            Date = movement.Date,
            Type = movement.Type.Key,
            TransferKind = movement.TransferKind.HasValue ? (int)movement.TransferKind.Value : null,
            PreviousValue = previousValue,
            PreviousStatus = previousStatus.Key,
            Value = movement.Value,
            Status = movement.Status.Key,
        };
}

/// <summary>A category, subcategory or payment method of the account was updated, deleted, (de)activated.</summary>
public sealed record AccountClassificationChangedDomainEvent : AccountChangeDomainEvent
{
    public required string Entity { get; init; }
    public required Guid EntityId { get; init; }
    public required string Change { get; init; }

    /// <summary>A card's closing day changed in this edit: its purchases go to the invoices of the new day.</summary>
    public CardClosingDayChange? ClosingDay { get; init; }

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

public sealed record CardClosingDayChange(int Before, int After);

/// <summary>A spreadsheet import created <see cref="Count"/> movements (to tell the other members and generate recurrences).</summary>
public sealed record AccountFinancialMovementsImportedDomainEvent : AccountChangeDomainEvent
{
    public required Guid BatchId { get; init; }
    public required int Count { get; init; }
    public string FileName { get; init; } = string.Empty;
    public bool HasRecurrences { get; init; }
    public bool AnnounceImport { get; init; } = true;
}

/// <summary>One movement automatically realized by Larito on its due date.</summary>
public sealed record AutoRealizedMovementItem(Guid Id, string Name, decimal Value, DateTime Date);

/// <summary>Larito realized one or more due planned movements for an account.</summary>
public sealed record AccountMovementsAutoRealizedDomainEvent : AccountChangeDomainEvent
{
    public required DateOnly Today { get; init; }
    public required List<AutoRealizedMovementItem> Realized { get; init; }
}

/// <summary>A file was attached to a movement.</summary>
public sealed record AccountMovementAttachmentAddedDomainEvent : MovementDomainEvent
{
    public int AttachmentKind { get; init; }
    public string FileName { get; init; } = string.Empty;
}

/// <summary>A file was removed from a movement.</summary>
public sealed record AccountMovementAttachmentRemovedDomainEvent : MovementDomainEvent;
