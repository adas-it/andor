using System.Text.Json;
using Andor.Chat.Application;
using Andor.Chat.Domain;
using Andor.Foundation.Application;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Andor.Chat.Infrastructure;

public sealed class ServiceBusChatNotificationSender(IMessageSenderInterface sender) : IChatNotificationSender
{
    public const string NotificationQueue = "request-notification";

    public Task SendAsync(ChatNotificationRequest request, CancellationToken cancellationToken)
        => sender.RoutedQueueSendAsync(NotificationQueue, request, request.IdempotencyKey, cancellationToken);
}

public sealed class ChatRepository(ChatContext context) : IChatRepository
{
    public const string NotificationQueue = ServiceBusChatNotificationSender.NotificationQueue;

    public Task<ChatTopic?> TopicAsync(Guid accountId, Guid topicId, CancellationToken cancellationToken)
        => context.Topics.FirstOrDefaultAsync(t => t.AccountId == accountId && t.Id == topicId, cancellationToken);

    public Task<ChatTopic?> TopicBySubjectAsync(Guid accountId, ChatSubjectType subjectType, Guid subjectId, CancellationToken cancellationToken)
        => context.Topics
            .Where(t => t.AccountId == accountId && t.SubjectType == subjectType && t.SubjectId == subjectId)
            .OrderByDescending(t => t.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<ChatTopic?> OpenTopicOfMovementAsync(Guid accountId, Guid movementId, CancellationToken cancellationToken)
        => context.Topics
            .Where(t => t.AccountId == accountId && t.SubjectType == ChatSubjectType.Movement && t.MovementId == movementId && t.Status == ChatTopicStatus.Open)
            .OrderByDescending(t => t.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<ChatMessage?> MessageAsync(Guid accountId, Guid messageId, CancellationToken cancellationToken)
        => context.Messages.FirstOrDefaultAsync(m => m.AccountId == accountId && m.Id == messageId, cancellationToken);

    public Task<ChatMessage?> OpeningMessageAsync(Guid accountId, Guid topicId, CancellationToken cancellationToken)
        => context.Messages.FirstOrDefaultAsync(m => m.AccountId == accountId && m.OpenedTopicId == topicId, cancellationToken);

    public async Task<List<ChatMessage>> MessagesAsync(Guid accountId, Guid? topicId, Guid? before, int take, CancellationToken cancellationToken)
    {
        var query = context.Messages.Where(m => m.AccountId == accountId && m.TopicId == topicId);
        if (before is { } beforeId && await MessageAsync(accountId, beforeId, cancellationToken) is { } pivot)
        {
            query = query.Where(m => m.CreatedAt < pivot.CreatedAt || (m.CreatedAt == pivot.CreatedAt && m.Id.CompareTo(pivot.Id) < 0));
        }

        return await query.OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id).Take(take).ToListAsync(cancellationToken);
    }

    public Task<List<ChatTopic>> TopicsAsync(Guid accountId, ChatTopicStatus? status, CancellationToken cancellationToken)
        => context.Topics
            .Where(t => t.AccountId == accountId && (status == null || t.Status == status))
            .OrderByDescending(t => t.LastMessageAt)
            .Take(200)
            .ToListAsync(cancellationToken);

    public async Task<Dictionary<Guid, ChatMessage>> LastMessagesAsync(Guid accountId, IReadOnlyCollection<Guid> topicIds,
        CancellationToken cancellationToken)
    {
        if (topicIds.Count == 0)
        {
            return [];
        }

        var replies = await context.Messages
            .Where(m => m.AccountId == accountId && m.TopicId != null && topicIds.Contains(m.TopicId.Value))
            .ToListAsync(cancellationToken);
        var openings = await context.Messages
            .Where(m => m.AccountId == accountId && m.OpenedTopicId != null && topicIds.Contains(m.OpenedTopicId.Value))
            .ToListAsync(cancellationToken);

        return replies.Select(m => (TopicId: m.TopicId!.Value, Message: m))
            .Concat(openings.Select(m => (TopicId: m.OpenedTopicId!.Value, Message: m)))
            .GroupBy(x => x.TopicId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Message.CreatedAt).First().Message);
    }

    public Task<ChatMessage?> RecentSystemMessageAsync(Guid accountId, Guid movementId, Guid editorUserId, DateTime since,
        CancellationToken cancellationToken)
    {
        // the editor is inside the JSON payload: filter the few candidates of this movement in memory
        return Find();

        async Task<ChatMessage?> Find()
        {
            var candidates = await context.Messages
                .Where(m => m.AccountId == accountId && m.MovementId == movementId && m.Kind == ChatMessageKind.System &&
                            m.TopicId == null && (m.EditedAt ?? m.CreatedAt) >= since)
                .OrderByDescending(m => m.CreatedAt)
                .Take(10)
                .ToListAsync(cancellationToken);
            return candidates.FirstOrDefault(m => ChatSystemPayload.Parse(m.SystemPayload)?.EditorUserId == editorUserId);
        }
    }

    public async Task<List<Guid>> TopicParticipantsAsync(Guid topicId, CancellationToken cancellationToken)
    {
        var authors = await context.Messages
            .Where(m => (m.TopicId == topicId || m.OpenedTopicId == topicId) && m.AuthorUserId != null)
            .Select(m => m.AuthorUserId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        return authors;
    }

    public Task<ChatReadState?> ReadStateAsync(Guid userId, Guid accountId, Guid? topicId, CancellationToken cancellationToken)
    {
        var key = topicId ?? Guid.Empty;
        return context.ReadStates.FirstOrDefaultAsync(r => r.UserId == userId && r.AccountId == accountId && r.TopicId == key, cancellationToken);
    }

    public Task<List<ChatReadState>> ReadStatesAsync(Guid userId, Guid accountId, CancellationToken cancellationToken)
        => context.ReadStates.Where(r => r.UserId == userId && r.AccountId == accountId).ToListAsync(cancellationToken);

    public async Task<Dictionary<Guid, int>> UnreadAsync(Guid userId, Guid accountId, IReadOnlyCollection<ChatReadState> marks,
        CancellationToken cancellationToken)
    {
        // A topic never read counts from its start; the "Geral" never read counts everything of others.
        var rows = await context.Messages
            .Where(m => m.AccountId == accountId && m.DeletedAt == null && m.AuthorUserId != userId)
            .Select(m => new { m.TopicId, m.CreatedAt })
            .ToListAsync(cancellationToken);
        var marksByTopic = marks.ToDictionary(m => m.TopicId, m => m.LastReadAt);

        return rows
            .Where(r => !marksByTopic.TryGetValue(r.TopicId ?? Guid.Empty, out var readAt) || r.CreatedAt > readAt)
            .GroupBy(r => r.TopicId ?? Guid.Empty)
            .ToDictionary(g => g.Key, g => g.Count());
    }

    public void Add(ChatTopic topic) => context.Topics.Add(topic);

    public void Add(ChatMessage message) => context.Messages.Add(message);

    public void Add(ChatReadState state) => context.ReadStates.Add(state);

    public void Publish<TEvent>(TEvent evt) where TEvent : class
    {
        context.Set<OutboxMessage>().Add(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            OccurredOn = DateTimeOffset.UtcNow,
            Type = typeof(TEvent).AssemblyQualifiedName!,
            Content = JsonSerializer.Serialize(evt),
            TargetQueue = null,
        });
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken) => context.SaveChangesAsync(cancellationToken);
}
