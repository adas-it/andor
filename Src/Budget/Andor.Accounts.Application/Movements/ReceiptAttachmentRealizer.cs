using System.Text.Json;
using Andor.Accounts.Application.History;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Authorizations.Domain;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.Application.Movements;

/// <summary>
/// One job: when a receipt attachment is added to a movement, sends <see cref="RealizeMovementByReceiptCommand"/>
/// to realize the movement if it is planned and due.
/// </summary>
public sealed class ReceiptAttachmentRealizer(
    IFinancialMovementCommandsService movements,
    ILogger<ReceiptAttachmentRealizer> logger) : IAccountEventHandler
{
    private sealed record AttachmentAddedMessage(
        Guid Id,
        Guid FinancialMovementId,
        Guid UserId,
        int AttachmentKind,
        string? FileName);

    public async Task HandleAsync(string subject, string body, CancellationToken cancellationToken)
    {
        if (subject != nameof(AccountMovementAttachmentAddedDomainEvent))
        {
            return;
        }

        var message = JsonSerializer.Deserialize<AttachmentAddedMessage>(body);
        if (message is null || message.Id == Guid.Empty || message.FinancialMovementId == Guid.Empty ||
            message.AttachmentKind != (int)AttachmentKind.Receipt)
        {
            return;
        }

        var result = await movements.RunAttachmentAsync(new RealizeMovementByReceiptCommand(
            AccountId.Load(message.Id),
            FinancialMovementId.Load(message.FinancialMovementId),
            message.FileName ?? string.Empty,
            new ApplicationUser(message.UserId, "User", true, "TenantA"),
            cancellationToken));

        if (result.IsFailure)
        {
            logger.LogWarning("Could not realize movement {MovementId} of account {AccountId} from receipt: {Errors}.",
                message.FinancialMovementId, message.Id, string.Join("; ", result.Errors.Select(e => e.Message)));
        }
    }
}
