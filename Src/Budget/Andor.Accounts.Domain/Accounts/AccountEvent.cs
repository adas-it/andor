using System.Text.Json;
using Andor.Accounts.Domain.Accounts.DomainEvents;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>One field changed: shown as "de → para" chips.</summary>
public sealed record AccountEventDiff(string Field, string? From, string? To);

/// <summary>
/// "Histórico" of the account settings (spec configuracoes-conta §1): append-only, written by the
/// consumer of the change's event. Account, members, categories/payment methods and imports; movement events live in
/// <c>FinancialMovementEvent</c>. Kept 12 months (<c>AccountEventRetentionJob</c>).
/// </summary>
public class AccountEvent
{
    public const int RetentionMonths = 12;

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }

    /// <summary>Null = the system.</summary>
    public Guid? ActorUserId { get; private set; }

    /// <summary><see cref="AccountEventKinds"/>.</summary>
    public string Kind { get; private set; } = string.Empty;

    /// <summary><see cref="AccountEventActions"/>.</summary>
    public string Action { get; private set; } = string.Empty;

    /// <summary>What it is about, as it read at the time (category name, e-mail invited, file name…).</summary>
    public string? Subject { get; private set; }

    /// <summary>JSON <c>[{ field, from, to }]</c>.</summary>
    public string? DiffsJson { get; private set; }

    /// <summary>Short extra text, as data: role, count, skipped rows.</summary>
    public string? Meta { get; private set; }

    public string? RefType { get; private set; }
    public Guid? RefId { get; private set; }
    public DateTime OccurredAt { get; private set; }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    protected AccountEvent()
    {
    }

    public static AccountEvent New(Guid accountId, Guid? actor, string kind, string action, string? subject,
        IReadOnlyList<AccountEventDiff>? diffs, string? meta, string? refType, Guid? refId, DateTime utcNow)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            ActorUserId = actor == Guid.Empty ? null : actor,
            Kind = kind,
            Action = action,
            Subject = subject is { Length: > 200 } ? subject[..200] : subject,
            DiffsJson = diffs is { Count: > 0 } ? JsonSerializer.Serialize(diffs, Json) : null,
            Meta = meta is { Length: > 300 } ? meta[..300] : meta,
            RefType = refType,
            RefId = refId,
            OccurredAt = utcNow,
        };

    /// <summary>The row of the entry a domain event carried (same id: a redelivery is recognised).</summary>
    public static AccountEvent From(Guid accountId, AccountHistoryEntry entry)
    {
        var row = New(accountId, entry.ActorUserId, entry.Kind, entry.Action, entry.Subject, entry.Diffs, entry.Meta,
            entry.RefType, entry.RefId, entry.OccurredAt);
        row.Id = entry.Id;
        return row;
    }

    public IReadOnlyList<AccountEventDiff> Diffs
        => DiffsJson is null ? [] : JsonSerializer.Deserialize<List<AccountEventDiff>>(DiffsJson, Json) ?? [];
}

public static class AccountEventKinds
{
    public const string Account = "account";
    public const string Members = "members";
    public const string Categories = "categories";
    public const string Import = "import";
}

public static class AccountEventActions
{
    public const string Created = "created";
    public const string Added = "added";
    public const string Updated = "updated";
    public const string Deleted = "deleted";
    public const string Invited = "invited";
    public const string InviteAccepted = "invite_accepted";
    public const string InviteDeclined = "invite_declined";
    public const string InviteCancelled = "invite_cancelled";
    public const string InviteResent = "invite_resent";
    public const string RoleChanged = "role_changed";
    public const string Removed = "removed";
    public const string Left = "left";
    public const string Activated = "activated";
    public const string Deactivated = "deactivated";
    public const string Imported = "imported";
}
