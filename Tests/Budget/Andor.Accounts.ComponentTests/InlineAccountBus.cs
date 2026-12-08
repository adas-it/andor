using Andor.Accounts.Application.History;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// Stand-in for the topic and its subscriptions: after a save, the events it put in the Outbox are handed to the history
/// handlers, so the history is there when the request answers.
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
        }

        return result;
    }
}
