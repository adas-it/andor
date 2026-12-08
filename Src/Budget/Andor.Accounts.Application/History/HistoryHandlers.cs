using System.Text.Json;
using Andor.Accounts.Application.Realtime;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.FinancialMovements;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.Application.History;

/// <summary>Writes history rows once: false when the row of that id is already there (redelivery).</summary>
public interface IHistoryStore
{
    Task<bool> AddAsync(FinancialMovementEvent row, CancellationToken cancellationToken);
    Task<bool> AddAsync(AccountEvent row, CancellationToken cancellationToken);
}

/// <summary>One thing done with an event of the Accounts topic (subject = event name, body = the event).</summary>
public interface IAccountEventHandler
{
    Task HandleAsync(string subject, string body, CancellationToken cancellationToken);
}

/// <summary>The screens that read the history again once the row is there (they refreshed on the save, before it).</summary>
internal static class HistoryRefresh
{
    public static async Task PushAsync(IAccountRealtimeNotifier notifier, ILogger logger, Guid accountId, string subject,
        CancellationToken cancellationToken)
    {
        var kinds = AccountChangeKinds.Of(subject);
        if (kinds.Count == 0)
        {
            return;
        }

        try
        {
            await notifier.ChangedAsync(accountId, kinds, null, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Account real time: history push to account {AccountId} failed.", accountId);
        }
    }
}

/// <summary>Writes the movement history. Only that.</summary>
public sealed class MovementHistoryWriter(IHistoryStore store, IAccountRealtimeNotifier notifier, ILogger<MovementHistoryWriter> logger)
    : IAccountEventHandler
{
    private sealed record Message(Guid Id, Guid FinancialMovementId, MovementHistoryEntry? MovementHistory);

    public async Task HandleAsync(string subject, string body, CancellationToken cancellationToken)
    {
        if (JsonSerializer.Deserialize<Message>(body) is not { MovementHistory: { } entry } message)
        {
            return;
        }

        if (await store.AddAsync(FinancialMovementEvent.From(message.Id, message.FinancialMovementId, entry), cancellationToken))
        {
            await HistoryRefresh.PushAsync(notifier, logger, message.Id, subject, cancellationToken);
        }
    }
}

/// <summary>Writes the account history. Only that.</summary>
public sealed class AccountHistoryWriter(IHistoryStore store, IAccountRealtimeNotifier notifier, ILogger<AccountHistoryWriter> logger)
    : IAccountEventHandler
{
    private sealed record Message(Guid Id, AccountHistoryEntry? AccountHistory);

    public async Task HandleAsync(string subject, string body, CancellationToken cancellationToken)
    {
        if (JsonSerializer.Deserialize<Message>(body) is not { AccountHistory: { } entry } message)
        {
            return;
        }

        if (await store.AddAsync(AccountEvent.From(message.Id, entry), cancellationToken))
        {
            await HistoryRefresh.PushAsync(notifier, logger, message.Id, subject, cancellationToken);
        }
    }
}
