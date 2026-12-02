namespace Andor.Accounts.Contracts.Accounts.Responses;

/// <summary>
/// <c>GET v1/account/{id}/history</c> (spec configuracoes-conta §2). <c>NextCursor</c> goes in <c>before</c> for the next
/// page (null at the end). <c>Last30Days</c>: events of the last 30 days (the tab counter).
/// </summary>
public record AccountHistoryOutput(IReadOnlyList<AccountHistoryItemOutput> Items, string? NextCursor, int Last30Days);

/// <summary>
/// <c>Source</c>: account | movement. <c>Kind</c>: account | members | categories | import | movements (the filter chips).
/// <c>Icon</c>: the color group of the front (members, account, movement, deleted, categories, import). <c>Text</c> is
/// already in the language of <c>Accept-Language</c>, without the actor's name.
/// </summary>
public record AccountHistoryItemOutput(
    string Id,
    string Source,
    DateTime OccurredAt,
    HistoryActorOutput? Actor,
    string Kind,
    string Action,
    string Icon,
    string Text,
    IReadOnlyList<HistoryDiffOutput> Diffs,
    string? Meta,
    HistoryRefOutput? Ref,
    bool Restorable,
    DateTime? RestoreUntil);

public record HistoryActorOutput(string UserId, string Name, string Initials);

public record HistoryDiffOutput(string Field, string? From, string? To);

/// <summary><c>Type</c>: movement | category | subcategory | payment_method | user | invite | import. Movements carry their date for the link.</summary>
public record HistoryRefOutput(string Type, string Id)
{
    public string? Date { get; init; }
}
