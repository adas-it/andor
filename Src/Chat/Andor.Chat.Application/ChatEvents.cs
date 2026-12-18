using System.Text.Json;
using Andor.Chat.Contracts;

namespace Andor.Chat.Application;

/// <summary>
/// Body sent to Communications' "request-notification" queue (shape of its <c>RequestNotificationInput</c>).
/// </summary>
public sealed record ChatNotificationRequest(
    string Type,
    Guid UserId,
    Dictionary<string, string> Values,
    List<string> Channels,
    string IdempotencyKey,
    string Trigger = "chat");

/// <summary>Published to the Chat topic when a message is posted, replied, or added as a system line.</summary>
public sealed record ChatMessagePostedEvent(
    Guid AccountId,
    ChatMessageOutput Message,
    ChatTopicRefOutput? Topic,
    bool TopicOpened,
    Guid? AuthorUserId,
    string AuthorName,
    string? MovementName,
    Guid? MovementCreatorUserId,
    IReadOnlyList<Guid> ParticipantUserIds,
    IReadOnlyList<Guid> MentionedUserIds,
    bool NotifyUnread);

/// <summary>Published to the Chat topic when a message is edited or a system message is folded.</summary>
public sealed record ChatMessageUpdatedEvent(Guid AccountId, ChatMessageOutput Message);

/// <summary>Published to the Chat topic when a message is soft-deleted.</summary>
public sealed record ChatMessageDeletedEvent(Guid AccountId, Guid MessageId, Guid? TopicId);

/// <summary>Sends a notification request to Communications' <c>request-notification</c> queue.</summary>
public interface IChatNotificationSender
{
    Task SendAsync(ChatNotificationRequest request, CancellationToken cancellationToken);
}

public interface IChatEventHandler
{
    Task HandleAsync(string subject, string payload, CancellationToken cancellationToken);
}

public interface IChatRealtimeHandler : IChatEventHandler;

public interface IChatNotificationsHandler : IChatEventHandler;

/// <summary>Single-responsibility consumer handler: pushes Chat events to SignalR clients.</summary>
public sealed class ChatRealtimeHandler(IChatNotifier notifier) : IChatRealtimeHandler
{
    public async Task HandleAsync(string subject, string payload, CancellationToken cancellationToken)
    {
        switch (subject)
        {
            case nameof(ChatMessagePostedEvent):
            {
                var evt = JsonSerializer.Deserialize<ChatMessagePostedEvent>(payload);
                if (evt is null)
                {
                    return;
                }

                await notifier.MessageCreatedAsync(evt.AccountId, evt.Message, cancellationToken);
                if (evt.Topic is not null)
                {
                    await notifier.TopicUpdatedAsync(evt.AccountId, evt.Topic, cancellationToken);
                }

                if (evt.NotifyUnread)
                {
                    await notifier.UnreadChangedAsync(evt.AccountId, cancellationToken);
                }

                break;
            }
            case nameof(ChatMessageUpdatedEvent):
            {
                var evt = JsonSerializer.Deserialize<ChatMessageUpdatedEvent>(payload);
                if (evt is not null)
                {
                    await notifier.MessageUpdatedAsync(evt.AccountId, evt.Message, cancellationToken);
                }

                break;
            }
            case nameof(ChatMessageDeletedEvent):
            {
                var evt = JsonSerializer.Deserialize<ChatMessageDeletedEvent>(payload);
                if (evt is not null)
                {
                    await notifier.MessageDeletedAsync(evt.AccountId, evt.MessageId, evt.TopicId, cancellationToken);
                }

                break;
            }
        }
    }
}

/// <summary>Single-responsibility consumer handler: sends Communications notifications for Chat events.</summary>
public sealed class ChatNotificationsHandler(IChatNotificationSender sender) : IChatNotificationsHandler
{
    public async Task HandleAsync(string subject, string payload, CancellationToken cancellationToken)
    {
        if (subject != nameof(ChatMessagePostedEvent))
        {
            return;
        }

        var evt = JsonSerializer.Deserialize<ChatMessagePostedEvent>(payload);
        if (evt is null || evt.AuthorUserId is null)
        {
            return;
        }

        var topicId = evt.Topic is not null && Guid.TryParse(evt.Topic.Id, out var parsedTopic)
            ? parsedTopic
            : (Guid?)null;
        var messageId = Guid.TryParse(evt.Message.Id, out var parsedMsg) ? parsedMsg : Guid.Empty;

        if (evt.TopicOpened && topicId is { } openedId && evt.MovementCreatorUserId is { } creator && creator != evt.AuthorUserId)
        {
            await sender.SendAsync(
                new ChatNotificationRequest(
                    ChatNotificationTypes.TopicOpened,
                    creator,
                    Values(evt.AccountId, evt.AuthorName, evt.MovementName, openedId),
                    ["in_app", "email"],
                    $"chat-topic:{openedId:N}"),
                cancellationToken);
        }

        if (!evt.TopicOpened && topicId is { } replyTopicId)
        {
            foreach (var participantId in evt.ParticipantUserIds.Distinct().Where(id => id != evt.AuthorUserId))
            {
                await sender.SendAsync(
                    new ChatNotificationRequest(
                        ChatNotificationTypes.TopicReply,
                        participantId,
                        Values(evt.AccountId, evt.AuthorName, null, replyTopicId),
                        ["in_app"],
                        $"chat-reply:{messageId:N}:{participantId:N}"),
                    cancellationToken);
            }
        }

        var mentionTopicId = topicId;
        foreach (var mentionedId in evt.MentionedUserIds.Distinct().Where(id => id != evt.AuthorUserId))
        {
            await sender.SendAsync(
                new ChatNotificationRequest(
                    ChatNotificationTypes.Mention,
                    mentionedId,
                    Values(evt.AccountId, evt.AuthorName, null, mentionTopicId),
                    ["in_app"],
                    $"chat-mention:{messageId:N}:{mentionedId:N}"),
                cancellationToken);
        }
    }

    /// <summary>Notice values: no message text (free text does not leave the chat, spec §1 privacy).</summary>
    private static Dictionary<string, string> Values(Guid accountId, string authorName, string? movementName, Guid? topicId)
        => new()
        {
            ["<author>"] = authorName,
            ["<movement>"] = movementName ?? string.Empty,
            ["<account>"] = accountId.ToString(),
            ["<link>"] = topicId is { } id ? $"/chat?topic={id}" : "/chat",
        };
}
