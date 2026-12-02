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
    IReadOnlyDictionary<string, string>? Values = null)
{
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
/// Gateway to a browser/device push provider (Web Push, FCM, APNs). None is configured yet, so the
/// default implementation reports the push delivery as skipped.
/// </summary>
public interface IPushProvider
{
    bool IsConfigured { get; }

    Task SendAsync(RecipientId recipientId, string title, string body, CancellationToken cancellationToken);
}
