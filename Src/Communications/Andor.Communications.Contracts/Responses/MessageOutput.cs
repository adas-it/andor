namespace Andor.Communications.Contracts.Responses;

/// <summary>
/// An item of the in-app inbox. <see cref="Type"/> is the notification type key (e.g. <c>account_invite</c>) and
/// <see cref="Data"/> its values without the &lt;&gt; (e.g. <c>invite_id</c>, <c>account_id</c>), so the app can offer
/// actions; both are null for messages stored before they existed.
/// </summary>
public record MessageOutput(
    Guid Id,
    string Title,
    string Body,
    DateTimeOffset SentAt,
    string? Type = null,
    IReadOnlyDictionary<string, string>? Data = null);
