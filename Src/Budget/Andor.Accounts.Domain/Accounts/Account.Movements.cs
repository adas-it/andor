using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>Editing a movement in place (identity kept for the history) and restoring it from the trash.</summary>
public partial class Account
{
    /// <summary>
    /// Replaces the movement's fields. The cash flow projection buckets by month, type and balance effect: when one of
    /// them changes, the movement leaves its old bucket (Removed, with the old values) and enters the new one (Added),
    /// keeping the same id; otherwise a single Edited event carries the difference.
    /// </summary>
    public DomainResult ReviseFinancialMovement(FinancialMovement movement, MovementDetails details, Guid userId, DateTime utcNow)
    {
        ValidateMember(userId);
        if (movement is null)
        {
            AddNotification(nameof(FinancialMovement), FinancialMovementErrorMessages.FinancialMovementCannotBeNull,
                FinancialMovementErrorCode.FinancialMovementCannotBeNull);
            return Validate();
        }

        var membership = Validate();
        if (membership.IsFailure)
        {
            return membership;
        }

        var before = (movement.Date, movement.Type, movement.AffectsBalance, movement.Value, movement.Status, movement.PaymentMethodId);

        var updated = movement.Update(details, userId, utcNow);
        if (updated.IsFailure)
        {
            return updated;
        }

        ValidateMovementParts(movement, before.PaymentMethodId);
        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        var moved = before.Date.Year != movement.Date.Year || before.Date.Month != movement.Date.Month ||
                    before.Type != movement.Type || before.AffectsBalance != movement.AffectsBalance;
        if (moved)
        {
            RaiseDomainEvent(new AccountFinancialMovementRemovedDomainEvent
            {
                EventName = nameof(AccountFinancialMovementRemovedDomainEvent),
                Id = Id,
                Name = Name!,
                UserId = userId,
                FinancialMovementId = movement.Id,
                Date = before.Date,
                Value = before.Value,
                Status = before.Status.Key,
                Type = before.Type.Key,
                AffectsBalance = before.AffectsBalance,
            });
            RaiseDomainEvent(AccountFinancialMovementAddedDomainEvent.FromAggregator(this, movement, userId));
        }
        else
        {
            RaiseDomainEvent(AccountFinancialMovementEditedDomainEvent.FromAggregator(this, movement, before.Value, before.Status, userId));
        }

        LastUpdate = utcNow;
        return result;
    }

    /// <summary>Validates that the user is a member (for operations whose rule lives outside the aggregate).</summary>
    public DomainResult CheckMember(Guid userId)
    {
        ValidateMember(userId);
        return Validate();
    }

    /// <summary>The status changed outside an edit (receipt attached): the cash flow moves the value between buckets.</summary>
    public void RecordStatusChange(FinancialMovement movement, MovementStatuses.MovementStatus previousStatus, Guid userId)
    {
        RaiseDomainEvent(AccountFinancialMovementEditedDomainEvent.FromAggregator(this, movement, movement.Value, previousStatus, userId));
        LastUpdate = DateTime.UtcNow;
    }

    /// <summary>Tells (Outbox → Communications) the person whose edit was reverted.</summary>
    public void RaiseFinancialMovementsImported(Guid batchId, int count, string fileName, Guid userId)
        => RaiseDomainEvent(new AccountFinancialMovementsImportedDomainEvent
        {
            EventName = nameof(AccountFinancialMovementsImportedDomainEvent),
            Id = Id,
            UserId = userId,
            BatchId = batchId,
            Count = count,
            FileName = fileName,
        });

    public void RaiseFinancialMovementEditReverted(FinancialMovement movement, Guid? editorUserId, Guid userId, IReadOnlyList<string> fields)
        => RaiseDomainEvent(new FinancialMovementEditRevertedDomainEvent
        {
            EventName = nameof(FinancialMovementEditRevertedDomainEvent),
            Id = Id,
            UserId = userId,
            FinancialMovementId = movement.Id.Value,
            MovementName = movement.Name,
            EditorUserId = editorUserId,
            Fields = fields,
        });

    /// <summary>Takes a movement out of the trash (within 30 days); it counts again.</summary>
    public DomainResult RestoreFinancialMovement(FinancialMovement movement, Guid userId, DateTime utcNow)
    {
        ValidateMember(userId);
        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        var restored = movement.RestoreFromTrash(userId, utcNow);
        if (restored.IsFailure)
        {
            return restored;
        }

        RaiseDomainEvent(AccountFinancialMovementAddedDomainEvent.FromAggregator(this, movement, userId));
        LastUpdate = utcNow;
        return restored;
    }
}
