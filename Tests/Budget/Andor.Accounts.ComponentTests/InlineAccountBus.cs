using Andor.Accounts.Application.History;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Application.Realtime;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// Stand-in for the topic and its subscriptions: after a save, the events it put in the Outbox are handed to the history
/// handlers, so the history is there when the request answers. The handlers that send a command back to the account actor
/// run in the background, as the real subscription does (awaited here, the actor would wait for itself).
/// </summary>
public sealed class InlineAccountBus(IServiceProvider services) : SaveChangesInterceptor
{
    private readonly List<(string Subject, string Body)> _pending = [];

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        _pending.Clear();
        _pending.AddRange(eventData.Context!.ChangeTracker.Entries<OutboxMessage>()
            .Where(e => e.State == EntityState.Added)
            .Select(e => (Type.GetType(e.Entity.Type)!.Name, e.Entity.Content)));
        return ValueTask.FromResult(result);
    }

    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
        CancellationToken cancellationToken = default)
    {
        var messages = _pending.ToList();
        _pending.Clear();

        foreach (var (subject, body) in messages)
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<MovementHistoryWriter>().HandleAsync(subject, body, cancellationToken);
            await scope.ServiceProvider.GetRequiredService<AccountHistoryWriter>().HandleAsync(subject, body, cancellationToken);
            await scope.ServiceProvider.GetRequiredService<AccountRealtimeHandler>().HandleAsync(subject, body, cancellationToken);
            await scope.ServiceProvider.GetRequiredService<AutoRealizedMovementNoticesHandler>().HandleAsync(subject, body, cancellationToken);
            await scope.ServiceProvider.GetRequiredService<UpgradeRequestNoticesHandler>().HandleAsync(subject, body, cancellationToken);
            // the provider given here is the request's scope, gone by then: the background work opens a scope of the root
            var scopes = services.GetRequiredService<IServiceScopeFactory>();
            _ = Task.Run(async () =>
            {
                await using var background = scopes.CreateAsyncScope();
                await background.ServiceProvider.GetRequiredService<CardInvoicesReassigner>()
                    .HandleAsync(subject, body, CancellationToken.None);
                await background.ServiceProvider.GetRequiredService<ImportedRecurrencesHandler>()
                    .HandleAsync(subject, body, CancellationToken.None);
                await background.ServiceProvider.GetRequiredService<ReceiptAttachmentRealizer>()
                    .HandleAsync(subject, body, CancellationToken.None);
            }, CancellationToken.None);
        }

        return result;
    }
}
