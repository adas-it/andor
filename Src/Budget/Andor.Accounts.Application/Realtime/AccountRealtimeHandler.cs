using System.Text.Json;
using Andor.Accounts.Application.History;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.Application.Realtime;

/// <summary>
/// Pushes real-time refresh notifications to connected AccountHub clients when account domain events arrive.
/// Only that: commands and projection/history consumers do not push real-time updates directly.
/// </summary>
public sealed class AccountRealtimeHandler(IAccountRealtimeNotifier notifier, ILogger<AccountRealtimeHandler> logger)
    : IAccountEventHandler
{
    public async Task HandleAsync(string subject, string body, CancellationToken cancellationToken)
    {
        var baseKinds = AccountChangeKinds.Of(subject);
        if (baseKinds.Count == 0 || Read(body) is not { } parsed)
        {
            return;
        }

        IReadOnlyCollection<string> kinds = IncludesCashFlow(subject, parsed.AffectsBalance)
            ? [.. baseKinds, AccountChangeKinds.CashFlow]
            : baseKinds;

        try
        {
            await notifier.ChangedAsync(parsed.AccountId, kinds, parsed.UserId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Account real time: push of {Kinds} to account {AccountId} failed.",
                string.Join(',', kinds), parsed.AccountId);
        }
    }

    private static bool IncludesCashFlow(string subject, bool affectsBalance)
        => affectsBalance && subject is
            "AccountFinancialMovementAddedDomainEvent" or
            "AccountFinancialMovementEditedDomainEvent" or
            "AccountFinancialMovementRemovedDomainEvent";

    private static (Guid AccountId, Guid? UserId, bool AffectsBalance)? Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var accountId = GuidOf(root, "AccountId") ?? GuidOf(root, "Id");
            if (accountId is not { } id || id == Guid.Empty)
            {
                return null;
            }

            var currentAffects = !root.TryGetProperty("AffectsBalance", out var affects)
                || affects.ValueKind != JsonValueKind.False;
            var previousAffects = root.TryGetProperty("PreviousAffectsBalance", out var prev)
                && prev.ValueKind == JsonValueKind.True;

            return (id, GuidOf(root, "UserId"), currentAffects || previousAffects);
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
