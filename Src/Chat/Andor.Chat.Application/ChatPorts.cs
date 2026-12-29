using Andor.Chat.Contracts;
using Andor.Chat.Domain;

namespace Andor.Chat.Application;

/// <summary>The caller's access to an account, as Accounts answers it (role permissions, ADR-0010).</summary>
public sealed record ChatAccess(bool IsMember, bool CanView, bool CanWrite);

/// <summary>A member of the account, from Accounts (the chat keeps no copy of names: read model of Accounts).</summary>
public sealed record ChatMember(Guid UserId, string Name, string Initials);

/// <summary>Reads of the Accounts module, made with the caller's token (permissions stay where they are decided).</summary>
public interface IAccountsGateway
{
    Task<ChatAccess> AccessAsync(Guid accountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ChatMember>> MembersAsync(Guid accountId, CancellationToken cancellationToken);

    /// <summary>Movements by id, now (deleted flagged).</summary>
    Task<IReadOnlyDictionary<Guid, ChatMovementOutput>> MovementsAsync(Guid accountId, IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken);

    /// <summary>Accounts' movement picker, passed through as it comes (list format of the movements).</summary>
    Task<System.Text.Json.JsonElement?> PickerAsync(Guid accountId, string? q, int days, CancellationToken cancellationToken);
}

/// <summary>Reads of Assets and Goals for chat topics by subject (spec planejamento-v2 §8).</summary>
public interface ISubjectsGateway
{
    Task<IReadOnlyDictionary<Guid, ChatSubjectOutput>> AssetsAsync(Guid accountId, IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, ChatSubjectOutput>> ProjectsAsync(Guid accountId, IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken);
}

/// <summary>Persistence of the chat (own schema, ADR-0005).</summary>
public interface IChatRepository
{
    Task<ChatTopic?> TopicAsync(Guid accountId, Guid topicId, CancellationToken cancellationToken);

    Task<ChatTopic?> TopicBySubjectAsync(Guid accountId, ChatSubjectType subjectType, Guid subjectId, CancellationToken cancellationToken);

    Task<ChatTopic?> OpenTopicOfMovementAsync(Guid accountId, Guid movementId, CancellationToken cancellationToken);

    Task<ChatMessage?> MessageAsync(Guid accountId, Guid messageId, CancellationToken cancellationToken);

    /// <summary>The "Geral" (topic null) or a topic, newest first, before a message.</summary>
    Task<List<ChatMessage>> MessagesAsync(Guid accountId, Guid? topicId, Guid? before, int take, CancellationToken cancellationToken);

    /// <summary>The "Geral" message that opened the topic.</summary>
    Task<ChatMessage?> OpeningMessageAsync(Guid accountId, Guid topicId, CancellationToken cancellationToken);

    Task<List<ChatTopic>> TopicsAsync(Guid accountId, ChatTopicStatus? status, CancellationToken cancellationToken);

    Task<Dictionary<Guid, ChatMessage>> LastMessagesAsync(Guid accountId, IReadOnlyCollection<Guid> topicIds, CancellationToken cancellationToken);

    /// <summary>The system message about a movement by an editor after <paramref name="since"/> (5-minute grouping).</summary>
    Task<ChatMessage?> RecentSystemMessageAsync(Guid accountId, Guid movementId, Guid editorUserId, DateTime since,
        CancellationToken cancellationToken);

    Task<List<Guid>> TopicParticipantsAsync(Guid topicId, CancellationToken cancellationToken);

    Task<ChatReadState?> ReadStateAsync(Guid userId, Guid accountId, Guid? topicId, CancellationToken cancellationToken);

    Task<List<ChatReadState>> ReadStatesAsync(Guid userId, Guid accountId, CancellationToken cancellationToken);

    /// <summary>Messages of others after the read mark, per topic (Guid.Empty = "Geral").</summary>
    Task<Dictionary<Guid, int>> UnreadAsync(Guid userId, Guid accountId, IReadOnlyCollection<ChatReadState> marks, CancellationToken cancellationToken);

    void Add(ChatTopic topic);

    void Add(ChatMessage message);

    void Add(ChatReadState state);

    /// <summary>Publishes a Chat event to the Chat topic through the Outbox, in the same save.</summary>
    void Publish<TEvent>(TEvent evt) where TEvent : class;

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Real-time pushes to the account group of the SignalR hub.</summary>
public interface IChatNotifier
{
    Task MessageCreatedAsync(Guid accountId, ChatMessageOutput message, CancellationToken cancellationToken);

    Task MessageUpdatedAsync(Guid accountId, ChatMessageOutput message, CancellationToken cancellationToken);

    Task MessageDeletedAsync(Guid accountId, Guid messageId, Guid? topicId, CancellationToken cancellationToken);

    Task TopicUpdatedAsync(Guid accountId, ChatTopicRefOutput topic, CancellationToken cancellationToken);

    /// <summary>Tells the clients of the account to read <c>GET .../unread</c> again (counts are per user).</summary>
    Task UnreadChangedAsync(Guid accountId, CancellationToken cancellationToken);
}

public static class ChatGroups
{
    public static string Account(Guid accountId) => $"account:{accountId}";
}

/// <summary>
/// The caller of a hub invocation (no HttpContext flows there): the hub fills it from the connection so the Accounts
/// gateway can forward the same token. Scoped: one per invocation.
/// </summary>
public sealed class ChatCallerContext
{
    public string? BearerToken { get; set; }
}
