using System.Globalization;
using System.Text.Json;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Foundation.Application;

namespace Andor.Accounts.Application.History;

/// <summary>The account as a notice needs it.</summary>
public sealed record NoticeAudience(string AccountName, IReadOnlyList<Guid> MemberIds);

public interface INoticeAudienceQuery
{
    /// <summary>Null when the account does not exist (or was deleted).</summary>
    Task<NoticeAudience?> AudienceAsync(Guid accountId, CancellationToken cancellationToken);
}

/// <summary>
/// Sends the notices of movement changes to Communications: an edit that was reverted (to whoever made it) and an import
/// (to the other members). The idempotency keys make a redelivery harmless.
/// </summary>
public sealed class MovementNoticesSender(INoticeAudienceQuery audiences, IMessageSenderInterface sender) : IAccountEventHandler
{
    private sealed record Reverted(Guid Id, Guid UserId, Guid FinancialMovementId, string MovementName,
        Guid? RevertedEditorUserId, MovementHistoryEntry? MovementHistory);

    private sealed record Imported(Guid Id, Guid UserId, Guid BatchId, int Count, bool AnnounceImport = true);

    public Task HandleAsync(string subject, string body, CancellationToken cancellationToken) => subject switch
    {
        nameof(AccountFinancialMovementEditedDomainEvent) => RevertedAsync(JsonSerializer.Deserialize<Reverted>(body)!, cancellationToken),
        nameof(AccountFinancialMovementsImportedDomainEvent) => ImportedAsync(JsonSerializer.Deserialize<Imported>(body)!, cancellationToken),
        _ => Task.CompletedTask,
    };

    private async Task RevertedAsync(Reverted message, CancellationToken cancellationToken)
    {
        if (message.MovementHistory is not { Action: MovementEventAction.Reverted } entry ||
            message.RevertedEditorUserId is not { } editor || editor == message.UserId)
        {
            return;
        }

        var audience = await audiences.AudienceAsync(message.Id, cancellationToken);
        if (audience is null || !audience.MemberIds.Contains(editor))
        {
            return;
        }

        await SendAsync(message.Id, audience, AccountNoticeDomainEvent.EditReverted, editor,
            $"edit-reverted:{message.FinancialMovementId:N}:{entry.Id:N}",
            new Dictionary<string, string> { ["<movement>"] = message.MovementName }, cancellationToken);
    }

    private async Task ImportedAsync(Imported message, CancellationToken cancellationToken)
    {
        if (!message.AnnounceImport)
        {
            return;
        }

        var audience = await audiences.AudienceAsync(message.Id, cancellationToken);
        if (audience is null)
        {
            return;
        }

        foreach (var member in audience.MemberIds.Where(x => x != message.UserId))
        {
            await SendAsync(message.Id, audience, AccountNoticeDomainEvent.MovementsImported, member,
                $"import:{message.BatchId:N}:{member:N}",
                new Dictionary<string, string> { ["<count>"] = message.Count.ToString(CultureInfo.InvariantCulture) },
                cancellationToken);
        }
    }

    private Task SendAsync(Guid accountId, NoticeAudience audience, string type, Guid recipient, string key,
        Dictionary<string, string> values, CancellationToken cancellationToken)
    {
        values["<account>"] = audience.AccountName;
        var notice = new AccountNoticeDomainEvent
        {
            Id = accountId,
            EventName = nameof(AccountNoticeDomainEvent),
            UserId = recipient,
            Type = type,
            IdempotencyKey = key,
            Values = values,
        };

        return sender.RoutedQueueSendAsync(AccountNoticeDomainEvent.Queue, notice, key, cancellationToken);
    }
}
