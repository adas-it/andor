using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>Editing a movement in place (identity kept for the history) and restoring it from the trash.</summary>
public partial class Account
{
    /// <summary>
    /// Replaces the movement's fields, with a single Edited event. The cash flow projection buckets by month, type and
    /// balance effect: when one of them changes the event also carries the old bucket.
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
        var subCategoriesBefore = movement.Lines.Select(x => x.SubCategoryId).ToHashSet();
        if (movement.SubCategoryId is { } subCategoryBefore)
        {
            subCategoriesBefore.Add(subCategoryBefore);
        }

        var updated = movement.Update(details, userId, utcNow);
        if (updated.IsFailure)
        {
            return updated;
        }

        ValidateMovementParts(movement, before.PaymentMethodId, subCategoriesBefore);
        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        var edited = AccountFinancialMovementEditedDomainEvent.FromAggregator(this, movement, before.Value, before.Status, userId);
        var moved = before.Date.Year != movement.Date.Year || before.Date.Month != movement.Date.Month ||
                    before.Type != movement.Type || before.AffectsBalance != movement.AffectsBalance;
        RaiseDomainEvent(moved
            ? edited with { PreviousDate = before.Date, PreviousType = before.Type.Key, PreviousAffectsBalance = before.AffectsBalance }
            : edited);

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

    /// <summary>The import of a file: one history item for the whole batch; the notices consumer tells the others.</summary>
    public void RaiseFinancialMovementsImported(Guid batchId, int count, int skipped, string fileName, Guid userId,
        bool hasRecurrences = false, bool announceImport = true)
        => RaiseDomainEvent(new AccountFinancialMovementsImportedDomainEvent
        {
            EventName = nameof(AccountFinancialMovementsImportedDomainEvent),
            Id = Id,
            UserId = userId,
            BatchId = batchId,
            Count = count,
            FileName = fileName,
            HasRecurrences = hasRecurrences,
            AnnounceImport = announceImport,
            AccountHistory = announceImport
                ? History(AccountEventKinds.Import, AccountEventActions.Imported, userId, fileName,
                    meta: $"{count}|{skipped}", refType: "import", refId: batchId)
                : null,
        });

    /// <summary>Larito realized due planned movements; a dedicated consumer notifies members.</summary>
    public void RaiseMovementsAutoRealized(DateOnly today, IReadOnlyList<AutoRealizedMovementItem> realized)
        => RaiseDomainEvent(new AccountMovementsAutoRealizedDomainEvent
        {
            EventName = nameof(AccountMovementsAutoRealizedDomainEvent),
            Id = Id,
            Today = today,
            Realized = [.. realized],
        });

    /// <summary>
    /// Puts the history of a change in the event the movement just raised. <paramref name="direct"/>: a person acted on
    /// this movement itself. <paramref name="revertedEditor"/>: whose edit a revert undid.
    /// </summary>
    public void RecordMovementHistory(FinancialMovement movement, MovementHistoryEntry entry, bool direct = false,
        Guid? revertedEditor = null)
    {
        var raised = Events.OfType<MovementDomainEvent>()
            .LastOrDefault(x => x.FinancialMovementId == movement.Id.Value && x.MovementHistory is null)
            ?? throw new InvalidOperationException($"No pending event for the movement {movement.Id.Value}.");

        MovementDomainEvent described = raised with { MovementHistory = entry, DirectChange = direct };
        if (described is AccountFinancialMovementEditedDomainEvent edited)
        {
            described = edited with { RevertedEditorUserId = revertedEditor };
        }

        ReplaceDomainEvent(raised, described);
    }

    /// <summary>A file attached to or removed from a movement.</summary>
    public void RaiseAttachmentChanged(FinancialMovement movement, bool added, MovementHistoryEntry entry, Guid userId,
        AttachmentKind? kind = null, string? fileName = null)
    {
        MovementDomainEvent raised = added
            ? new AccountMovementAttachmentAddedDomainEvent
            {
                EventName = nameof(AccountMovementAttachmentAddedDomainEvent),
                AttachmentKind = (int)(kind ?? AttachmentKind.Other),
                FileName = fileName ?? string.Empty,
            }
            : new AccountMovementAttachmentRemovedDomainEvent { EventName = nameof(AccountMovementAttachmentRemovedDomainEvent) };
        RaiseDomainEvent(raised with
        {
            Id = Id,
            Name = Name!,
            UserId = userId,
            FinancialMovementId = movement.Id.Value,
            MovementName = movement.Name,
            CreatorUserId = movement.CreatedByUserId,
            DirectChange = true,
            MovementHistory = entry,
        });
    }

    /// <summary>Takes a movement out of the trash (within 30 days); it counts again.</summary>
    public DomainResult RestoreFinancialMovement(FinancialMovement movement, Guid userId, DateTime utcNow)
        => RestoreFinancialMovementWithChildren(movement, userId, utcNow, null, []).Result;

    /// <summary>
    /// Takes a movement out of the trash (within 30 days); it counts again. The children deleted with it (the fee of a
    /// card cash advance) come back too, each with its own event; a child does not come back while its parent is in the
    /// trash. Returns the children restored.
    /// </summary>
    public (DomainResult Result, IReadOnlyList<FinancialMovement> Children) RestoreFinancialMovementWithChildren(FinancialMovement movement,
        Guid userId, DateTime utcNow, FinancialMovement? parent, IReadOnlyCollection<FinancialMovement> children)
    {
        ValidateMember(userId);
        if (movement.ParentMovementId is not null && parent is { IsDeleted: true })
        {
            AddNotification(nameof(FinancialMovement.ParentMovementId), FinancialMovementErrorMessages.TransferParentInvalid,
                FinancialMovementErrorCode.TransferParentInvalid);
        }

        var result = Validate();
        if (result.IsFailure)
        {
            return (result, []);
        }

        if (movement.IsExtraPayment && parent is { IsDeleted: false })
        {
            // a payment that left the purchase (or one deleted by itself) never comes back alone: only with its purchase
            AddNotification(nameof(FinancialMovement), FinancialMovementErrorMessages.SplitPaymentIsFixed, FinancialMovementErrorCode.SplitPaymentIsFixed);
            return (Validate(), []);
        }

        var deletedAt = movement.DeletedAt;
        var restored = movement.RestoreFromTrash(userId, utcNow);
        if (restored.IsFailure)
        {
            return (restored, []);
        }

        RaiseDomainEvent(AccountFinancialMovementAddedDomainEvent.FromAggregator(this, movement, userId));
        var withIt = children
            .Where(c => c.ParentMovementId == movement.Id && c.IsDeleted && c.DeletedAt == deletedAt)
            .ToList();
        foreach (var child in withIt)
        {
            _ = child.RestoreFromTrash(userId, utcNow);
            RaiseDomainEvent(AccountFinancialMovementAddedDomainEvent.FromAggregator(this, child, userId));
        }

        LastUpdate = utcNow;
        return (restored, withIt);
    }

    /// <summary>
    /// Moves a movement to the trash with its live children (the fee of a card cash advance), each with its own event and
    /// the same deletion time (so they come back together). Returns the children deleted.
    /// </summary>
    public (DomainResult Result, IReadOnlyList<FinancialMovement> Children) RemoveFinancialMovementWithChildren(FinancialMovement movement,
        Guid userId, IReadOnlyCollection<FinancialMovement> children)
    {
        var result = RemoveFinancialMovement(movement, userId);
        if (result.IsFailure)
        {
            return (result, []);
        }

        var deletedAt = movement.DeletedAt ?? DateTime.UtcNow;
        var live = children.Where(c => c.ParentMovementId == movement.Id && !c.IsDeleted).ToList();
        foreach (var child in live)
        {
            _ = child.Delete(userId, deletedAt);
            RaiseDomainEvent(AccountFinancialMovementRemovedDomainEvent.FromAggregator(this, child, userId));
        }

        return (result, live);
    }

    /// <summary>The account's template subcategory for the fee of a card cash advance ("bank-fees"), when linked.</summary>
    public Andor.Accounts.Domain.SubCategories.SubCategory? TransferFeeSubCategory()
        => _subCategories
            .Select(x => x.SubCategory)
            .FirstOrDefault(x => x is { IsTemplate: true, IsDeleted: false } &&
                                 string.Equals(x.Name.Value, Andor.Accounts.Domain.SubCategories.SubCategory.BankFeesTemplateName, StringComparison.Ordinal));

    /// <summary>
    /// Adds a card cash advance and, when given, its fee: an expense with the same card, date and invoice, child of the
    /// advance, saved in the same unit of work. Each one counts in the monthly transactions limit.
    /// </summary>
    public DomainResult AddCardCashAdvance(FinancialMovement advance, FinancialMovement? fee, Guid userId,
        LimitValue? monthlyTransactionLimit = null, long transactionsInMovementMonth = 0,
        IReadOnlyList<FinancialMovement>? repayments = null)
    {
        if (!advance.IsCardCashAdvance || (fee is not null && (fee.IsTransfer || fee.IsInvoicePayment)))
        {
            AddNotification(nameof(FinancialMovement.TransferKind), FinancialMovementErrorMessages.TransferFeeInvalid,
                FinancialMovementErrorCode.TransferFeeInvalid);
            return Validate();
        }

        ValidateMember(userId);
        EnsureWithinPlanLimit(EntitlementCatalog.Limits.MonthlyTransactionsMax, monthlyTransactionLimit,
            transactionsInMovementMonth + (fee is null ? 0 : 1));
        ValidateMovementParts(advance, previousPaymentMethodId: null);
        if (fee is not null)
        {
            fee.AttachTo(advance);
            ValidateMovementParts(fee, previousPaymentMethodId: null);
        }

        foreach (var repayment in repayments ?? [])
        {
            repayment.AttachTo(advance);
            ValidateMovementParts(repayment, previousPaymentMethodId: null);
        }

        var result = Validate();
        if (result.IsSuccess)
        {
            RaiseDomainEvent(AccountFinancialMovementAddedDomainEvent.FromAggregator(this, advance, userId));
            if (fee is not null)
            {
                RaiseDomainEvent(AccountFinancialMovementAddedDomainEvent.FromAggregator(this, fee, userId));
            }

            foreach (var repayment in repayments ?? [])
            {
                RaiseDomainEvent(AccountFinancialMovementAddedDomainEvent.FromAggregator(this, repayment, userId));
            }

            LastUpdate = DateTime.UtcNow;
        }

        return result;
    }

    /// <summary>
    /// The fee launched later for a card cash advance ("Lançar taxa"): an expense whose parent is a live advance of this
    /// account that has no live fee yet.
    /// </summary>
    public DomainResult AttachFee(FinancialMovement fee, FinancialMovement? parent, IReadOnlyCollection<FinancialMovement> parentChildren)
    {
        if (parent is null || parent.AccountId != Id || parent.IsDeleted || !parent.IsCardCashAdvance || fee.IsTransfer ||
            fee.IsInvoicePayment || fee.Type != MovementTypes.MovementType.MoneySpending ||
            parentChildren.Any(c => c.ParentMovementId == parent.Id && c.IsAdvanceFee && !c.IsDeleted))
        {
            AddNotification(nameof(FinancialMovement.ParentMovementId), FinancialMovementErrorMessages.TransferParentInvalid,
                FinancialMovementErrorCode.TransferParentInvalid);
            return Validate();
        }

        // a credit under a fee would not follow the advance to the trash
        if (fee.Cashback is not null)
        {
            AddNotification(nameof(FinancialMovement.Discount), FinancialMovementErrorMessages.InvalidDiscount,
                FinancialMovementErrorCode.InvalidDiscount);
            return Validate();
        }

        fee.AttachTo(parent);
        return DomainResult.Success();
    }
}
