using System.Text.Json;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.FinancialMovements;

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

/// <summary>Writes the movement history. Only that.</summary>
public sealed class MovementHistoryWriter(IHistoryStore store) : IAccountEventHandler
{
    private sealed record Message(Guid Id, Guid FinancialMovementId, MovementHistoryEntry? MovementHistory);

    public async Task HandleAsync(string subject, string body, CancellationToken cancellationToken)
    {
        if (JsonSerializer.Deserialize<Message>(body) is not { MovementHistory: { } entry } message)
        {
            return;
        }

        _ = await store.AddAsync(FinancialMovementEvent.From(message.Id, message.FinancialMovementId, entry), cancellationToken);
    }
}

/// <summary>Writes the account history. Only that.</summary>
public sealed class AccountHistoryWriter(IHistoryStore store) : IAccountEventHandler
{
    private sealed record Message(Guid Id, AccountHistoryEntry? AccountHistory);

    public async Task HandleAsync(string subject, string body, CancellationToken cancellationToken)
    {
        if (JsonSerializer.Deserialize<Message>(body) is not { AccountHistory: { } entry } message)
        {
            return;
        }

        _ = await store.AddAsync(AccountEvent.From(message.Id, entry), cancellationToken);
    }
}
