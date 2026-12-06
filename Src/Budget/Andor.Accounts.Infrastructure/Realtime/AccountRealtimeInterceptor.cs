using System.Text.Json;
using Andor.Accounts.Application.Realtime;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.Infrastructure.Realtime;

/// <summary>
/// Tells the account's clients what changed as soon as a save commits, without waiting for the Outbox dispatcher and
/// Service Bus. It reads the Outbox rows the save adds (one per domain event: <c>Type</c> names the event, the JSON
/// carries the account in <c>AccountId</c> or <c>Id</c>) and pushes after the commit, so a failed save pushes nothing.
/// A push that fails is logged and never fails the write: the screens also refresh on focus and on reconnect.
/// </summary>
public sealed class AccountRealtimeInterceptor(IAccountRealtimeNotifier notifier, ILogger<AccountRealtimeInterceptor> logger)
    : SaveChangesInterceptor
{
    private readonly List<(Guid AccountId, Guid? UserId, IReadOnlyList<string> Kinds)> _pending = [];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Collect(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Collect(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        PushAsync(CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
        CancellationToken cancellationToken = default)
    {
        await PushAsync(cancellationToken);
        return result;
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => _pending.Clear();

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        _pending.Clear();
        return Task.CompletedTask;
    }

    private void Collect(DbContext? context)
    {
        _pending.Clear();
        if (context is null)
        {
            return;
        }

        foreach (var message in context.ChangeTracker.Entries<OutboxMessage>().Where(e => e.State == EntityState.Added).Select(e => e.Entity))
        {
            var kinds = AccountChangeKinds.Of(EventName(message.Type));
            if (kinds.Count == 0 || Read(message.Content) is not { } ids)
            {
                continue;
            }

            _pending.Add((ids.AccountId, ids.UserId, kinds));
        }
    }

    private async Task PushAsync(CancellationToken cancellationToken)
    {
        if (_pending.Count == 0)
        {
            return;
        }

        // One push per account and author: an import or a save with several events becomes a single refresh.
        var batches = _pending
            .GroupBy(p => (p.AccountId, p.UserId))
            .Select(g => (g.Key.AccountId, g.Key.UserId, Kinds: g.SelectMany(p => p.Kinds).Distinct().ToList()))
            .ToList();
        _pending.Clear();

        foreach (var (accountId, userId, kinds) in batches)
        {
            try
            {
                await notifier.ChangedAsync(accountId, kinds, userId, cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Account real time: push of {Kinds} to account {AccountId} failed.", string.Join(',', kinds), accountId);
            }
        }
    }

    /// <summary>"Ns.AccountFinancialMovementAddedDomainEvent, Assembly, ..." → "AccountFinancialMovementAddedDomainEvent".</summary>
    internal static string EventName(string assemblyQualifiedName)
    {
        var typeName = assemblyQualifiedName.Split(',')[0];
        var nested = typeName.LastIndexOf('+');
        var dot = typeName.LastIndexOf('.');
        return typeName[(Math.Max(nested, dot) + 1)..];
    }

    private static (Guid AccountId, Guid? UserId)? Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var accountId = GuidOf(root, "AccountId") ?? GuidOf(root, "Id");
            return accountId is { } id && id != Guid.Empty ? (id, GuidOf(root, "UserId")) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Guid? GuidOf(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.TryGetGuid(out var guid)
            ? guid
            : null;
}
