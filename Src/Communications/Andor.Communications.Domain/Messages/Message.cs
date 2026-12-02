using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Communications.Domain.Messages;

/// <summary>
/// A push notification recorded for in-app delivery: PushPartner writes one of these instead of
/// calling an external push provider (not wired up yet), and the recipient's app lists them via
/// GET /v1/communications/messages.
/// </summary>
public class Message : Entity<MessageId>
{
    public RecipientId RecipientId { get; private set; }
    public string Title { get; private set; }
    public string Body { get; private set; }
    public DateTimeOffset SentAt { get; private set; }

    /// <summary>Notification type key (e.g. <c>account_invite</c>), so the app can render actions for it.</summary>
    public string? Type { get; private set; }

    /// <summary>JSON object with the notification's values (keys without &lt;&gt;), e.g. the invite and account ids.</summary>
    public string? Data { get; private set; }

    private Message()
    {
        Title = string.Empty;
        Body = string.Empty;
    }

    private Message(MessageId id, RecipientId recipientId, string title, string body, DateTimeOffset sentAt,
        string? type, string? data)
    {
        Id = id;
        RecipientId = recipientId;
        Title = title;
        Body = body;
        SentAt = sentAt;
        Type = type;
        Data = data;
    }

    public static (DomainResult, Message?) New(RecipientId recipientId, string title, string body,
        string? type = null, string? data = null)
    {
        var entity = new Message(MessageId.New(), recipientId, title, body, DateTimeOffset.UtcNow,
            string.IsNullOrWhiteSpace(type) ? null : type, string.IsNullOrWhiteSpace(data) ? null : data);

        var result = entity.Validate();

        return result.IsFailure
            ? (result, null)
            : (result, entity);
    }

    protected override DomainResult Validate()
    {
        AddNotification(Title.NotNullOrEmptyOrWhiteSpace());
        AddNotification(Body.NotNullOrEmptyOrWhiteSpace());

        return base.Validate();
    }
}
