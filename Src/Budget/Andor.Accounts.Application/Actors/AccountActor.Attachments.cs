using Akka.Actor;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Actors;

/// <summary>Attachment rows. Receipt auto-realization is handled separately via <see cref="RealizeMovementByReceiptCommand"/>.</summary>
public partial class AccountActor
{
    private void ReadyAttachments()
    {
        ReceiveAsync<AddMovementAttachmentCommand>(HandleAddAttachmentAsync);
        ReceiveAsync<RemoveMovementAttachmentCommand>(HandleRemoveAttachmentAsync);
        ReceiveAsync<RealizeMovementByReceiptCommand>(HandleRealizeByReceiptAsync);
    }

    private async Task HandleAddAttachmentAsync(AddMovementAttachmentCommand cmd)
    {
        var (repo, movement, scope) = await LoadMovementAsync(cmd.FinancialMovementId, cmd.CancellationToken);
        using var loadScope = scope;
        if (movement == null || movement.IsDeleted)
        {
            Sender.Tell((MovementNotFound(), (FinancialMovement?)null));
            return;
        }

        var membership = _account!.CheckMember(cmd.CurrentUser.UserId);
        if (membership.IsFailure)
        {
            Sender.Tell((membership, (FinancialMovement?)null));
            return;
        }

        var now = DateTime.UtcNow;
        var attachment = FinancialMovementAttachment.New(movement, cmd.Kind, cmd.FileName, cmd.ContentType, cmd.SizeBytes, cmd.BlobName,
            cmd.CurrentUser.UserId, now, cmd.AttachmentId);
        repo.AddAttachment(attachment);
        _account.RaiseAttachmentChanged(movement, added: true, Entry(MovementEventAction.AttachmentAdded, cmd.CurrentUser.UserId,
            cmd.Mobile ? MovementEventOrigin.Mobile : MovementEventOrigin.Web, now,
            originDetail: cmd.OriginDetail, fileName: attachment.FileName),
            cmd.CurrentUser.UserId, cmd.Kind, attachment.FileName);

        await repo.PersistAsync(_account, cmd.CancellationToken);
        Sender.Tell((DomainResult.Success(), movement));
    }

    /// <summary>Realizes a due planned movement when a receipt attachment was added ("Automático, pelo comprovante anexado").</summary>
    private async Task HandleRealizeByReceiptAsync(RealizeMovementByReceiptCommand cmd)
    {
        var (repo, movement, scope) = await LoadMovementAsync(cmd.FinancialMovementId, cmd.CancellationToken);
        using var loadScope = scope;
        if (movement == null || movement.IsDeleted)
        {
            Sender.Tell((MovementNotFound(), (FinancialMovement?)null));
            return;
        }

        var now = DateTime.UtcNow;
        if (!FinancialMovementAttachment.ReceiptRealizes(movement.Status == MovementStatus.Accomplished, movement.Date, now))
        {
            Sender.Tell((DomainResult.Success(), movement));
            return;
        }

        var before = MovementState.Of(movement);
        var previousStatus = movement.Status;
        _ = movement.MarkRealized(null, now);
        _account!.RecordStatusChange(movement, previousStatus, cmd.CurrentUser.UserId);
        _account.RecordMovementHistory(movement, Entry(MovementEventAction.StatusChanged, null, MovementEventOrigin.System,
            now.AddMilliseconds(1), MovementState.Diff(before, MovementState.Of(movement)), "receipt", cmd.FileName));
        await repo.UpsertFinancialMovement(movement, cmd.CancellationToken);
        await repo.PersistAsync(_account, cmd.CancellationToken);
        Sender.Tell((DomainResult.Success(), movement));
    }

    private async Task HandleRemoveAttachmentAsync(RemoveMovementAttachmentCommand cmd)
    {
        var (repo, movement, scope) = await LoadMovementAsync(cmd.FinancialMovementId, cmd.CancellationToken);
        using var loadScope = scope;
        if (movement == null)
        {
            Sender.Tell((MovementNotFound(), (FinancialMovement?)null));
            return;
        }

        var attachment = await repo.GetAttachmentAsync(cmd.AttachmentId, cmd.CancellationToken);
        if (attachment == null || attachment.FinancialMovementId != movement.Id.Value)
        {
            Sender.Tell((NotFound("attachmentId", FinancialMovementErrorMessages.AttachmentNotFound, FinancialMovementErrorCode.AttachmentNotFound),
                (FinancialMovement?)null));
            return;
        }

        repo.RemoveAttachment(attachment);
        _account!.RaiseAttachmentChanged(movement, added: false, Entry(MovementEventAction.AttachmentRemoved, cmd.CurrentUser.UserId,
            MovementEventOrigin.Web, DateTime.UtcNow, fileName: attachment.FileName), cmd.CurrentUser.UserId);
        await repo.PersistAsync(_account, cmd.CancellationToken);
        Sender.Tell((DomainResult.Success(), movement));
    }
}
