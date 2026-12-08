using Akka.Actor;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Actors;

/// <summary>Attachment rows. A receipt on a planned movement already due makes it realized.</summary>
public partial class AccountActor
{
    private void ReadyAttachments()
    {
        ReceiveAsync<AddMovementAttachmentCommand>(HandleAddAttachmentAsync);
        ReceiveAsync<RemoveMovementAttachmentCommand>(HandleRemoveAttachmentAsync);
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
            cmd.Mobile ? MovementEventOrigin.Mobile : MovementEventOrigin.Web, now, fileName: attachment.FileName), cmd.CurrentUser.UserId);

        // "Automático, pelo comprovante anexado"
        if (cmd.Kind == AttachmentKind.Receipt && movement.Status != MovementStatus.Accomplished &&
            DateOnly.FromDateTime(movement.Date) <= DateOnly.FromDateTime(now))
        {
            var before = MovementState.Of(movement);
            var previousStatus = movement.Status;
            _ = movement.MarkRealized(null, now);
            _account.RecordStatusChange(movement, previousStatus, cmd.CurrentUser.UserId);
            _account.RecordMovementHistory(movement, Entry(MovementEventAction.StatusChanged, null, MovementEventOrigin.System,
                now.AddMilliseconds(1), MovementState.Diff(before, MovementState.Of(movement)), "receipt", attachment.FileName));
            await repo.UpsertFinancialMovement(movement, cmd.CancellationToken);
        }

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
