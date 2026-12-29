using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Application.Interfaces;

/// <summary>Rendered content for one channel delivery.</summary>
public sealed record ChannelMessage(
    Guid NotificationId,
    string TypeKey,
    RecipientId? RecipientId,
    string? RecipientEmail,
    string Subject,
    string Body,
    IReadOnlyDictionary<string, string>? Values = null,
    bool AlsoInApp = false)
{
    /// <summary>The value with the page of the app the notice opens, e.g. <c>/tasks?task=…</c>.</summary>
    public const string PathKey = "<path>";

    /// <summary>
    /// The values as a JSON object for the in-app message, with the placeholder brackets removed
    /// (<c>&lt;invite_id&gt;</c> → <c>invite_id</c>). Null when there are none.
    /// </summary>
    public string? ValuesJson()
        => Values is null || Values.Count == 0
            ? null
            : System.Text.Json.JsonSerializer.Serialize(Values.ToDictionary(kv => kv.Key.Trim('<', '>'), kv => kv.Value));
}

public enum ChannelSendOutcome
{
    Sent,
    Skipped,
}

public sealed record ChannelSendResult(ChannelSendOutcome Outcome, string? Reason = null)
{
    public static ChannelSendResult Sent() => new(ChannelSendOutcome.Sent);
    public static ChannelSendResult Skipped(string reason) => new(ChannelSendOutcome.Skipped, reason);
}

/// <summary>
/// Delivers rendered content through one <see cref="NotificationChannel"/>. Throw to report a
/// transient failure (the delivery is marked Failed and can be retried); return
/// <see cref="ChannelSendResult.Skipped"/> when the channel cannot deliver by design.
/// </summary>
public interface INotificationChannelSender
{
    NotificationChannel Channel { get; }

    Task<ChannelSendResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// Gateway to the browsers and phones a person turned notices on for.
/// </summary>
public interface IPushProvider
{
    bool IsConfigured { get; }

    /// <summary>
    /// Sends to every device of the person and returns how many accepted it; 0 when they have none. Throws when no
    /// device accepted it for a reason that may pass.
    /// </summary>
    Task<int> SendAsync(RecipientId recipientId, PushContent content, CancellationToken cancellationToken);
}

/// <param name="Path">Page of the app to open on click; null opens the app.</param>
/// <param name="Tag">Two notices with the same tag on one device replace each other, so a repeated delivery is seen once.</param>
public sealed record PushContent(string Title, string Body, string? Path, string Tag);
