namespace Andor.Chat.Domain;

public enum ChatMessageKind
{
    User = 1,
    System = 2,
}

public enum ChatTopicStatus
{
    Open = 1,
    Resolved = 2,
}

public enum ChatSubjectType
{
    Movement = 1,
    Asset = 2,
    Project = 3,
}

/// <summary>Domain failures of the chat (turned into API errors by the application layer).</summary>
public enum ChatError
{
    None = 0,
    EmptyText,
    TextTooLong,
    NotAuthor,
    EditWindowClosed,
    SystemNotEditable,
    Deleted,
    TopicNotFound,
    MessageNotFound,
    AlreadyResolved,
    AlreadyOpen,
    SubjectDeleted,
    InvalidSubject,
}

/// <summary>
/// A conversation about one movement, asset, or project (spec chat-conta §1 and planejamento-v2 §8).
/// </summary>
public class ChatTopic
{
    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public ChatSubjectType SubjectType { get; private set; } = ChatSubjectType.Movement;
    public Guid SubjectId { get; private set; }
    public Guid? MovementId { get; private set; }
    public string? SubjectName { get; private set; }
    public DateTime? SubjectDeletedAt { get; private set; }
    public DateTime? ArchiveOfferDismissedAt { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public ChatTopicStatus Status { get; private set; } = ChatTopicStatus.Open;
    public Guid? ResolvedBy { get; private set; }
    public DateTime? ResolvedAt { get; private set; }
    public DateTime LastMessageAt { get; private set; }

    /// <summary>Replies after the opening message.</summary>
    public int ReplyCount { get; private set; }

    public bool IsSubjectDeleted => SubjectDeletedAt is not null;

    protected ChatTopic()
    {
    }

    public static ChatTopic Open(Guid accountId, Guid movementId, Guid userId, DateTime utcNow)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            SubjectType = ChatSubjectType.Movement,
            SubjectId = movementId,
            MovementId = movementId,
            CreatedBy = userId,
            CreatedAt = utcNow,
            LastMessageAt = utcNow,
        };

    public static ChatTopic OpenForSubject(Guid accountId, ChatSubjectType subjectType, Guid subjectId, Guid userId, DateTime utcNow)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            SubjectType = subjectType,
            SubjectId = subjectId,
            MovementId = subjectType == ChatSubjectType.Movement ? subjectId : null,
            CreatedBy = userId,
            CreatedAt = utcNow,
            LastMessageAt = utcNow,
        };

    public void MarkSubjectDeleted(string? lastKnownName, DateTime utcNow)
    {
        SubjectDeletedAt ??= utcNow;
        if (!string.IsNullOrWhiteSpace(lastKnownName) && string.IsNullOrWhiteSpace(SubjectName))
        {
            SubjectName = lastKnownName.Trim();
        }
    }

    public void DismissArchiveOffer(DateTime utcNow)
    {
        ArchiveOfferDismissedAt = utcNow;
    }

    public void Touch(DateTime utcNow, bool reply)
    {
        LastMessageAt = utcNow;
        if (reply)
        {
            ReplyCount++;
        }
    }

    public ChatError Resolve(Guid userId, DateTime utcNow)
    {
        if (Status == ChatTopicStatus.Resolved)
        {
            return ChatError.AlreadyResolved;
        }

        Status = ChatTopicStatus.Resolved;
        ResolvedBy = userId;
        ResolvedAt = utcNow;
        LastMessageAt = utcNow;
        return ChatError.None;
    }

    public ChatError Reopen(DateTime utcNow)
    {
        if (Status == ChatTopicStatus.Open)
        {
            return ChatError.AlreadyOpen;
        }

        Status = ChatTopicStatus.Open;
        ResolvedBy = null;
        ResolvedAt = null;
        LastMessageAt = utcNow;
        return ChatError.None;
    }
}

/// <summary>
/// A message of the "Geral" (<see cref="TopicId"/> null) or of a topic. User messages are edited by the author for 15
/// minutes and deleted ("Mensagem apagada") at any time; system messages ("Ana alterou a categoria…") never change.
/// </summary>
public class ChatMessage
{
    public const int MaxText = 2000;
    public static readonly TimeSpan EditWindow = TimeSpan.FromMinutes(15);

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid? TopicId { get; private set; }

    /// <summary>Null for system messages.</summary>
    public Guid? AuthorUserId { get; private set; }

    public ChatMessageKind Kind { get; private set; }
    public string Text { get; private set; } = string.Empty;
    public Guid? MovementId { get; private set; }

    /// <summary>System messages: JSON <c>{ action, editorUserId, creatorUserId, movementName, changes: [{ field, from, to }] }</c>.</summary>
    public string? SystemPayload { get; private set; }

    /// <summary>The topic this message opened (the first message of a topic, shown in the "Geral").</summary>
    public Guid? OpenedTopicId { get; private set; }

    public DateTime CreatedAt { get; private set; }
    public DateTime? EditedAt { get; private set; }
    public DateTime? DeletedAt { get; private set; }

    protected ChatMessage()
    {
    }

    public static ChatError Validate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return ChatError.EmptyText;
        }

        return text.Trim().Length > MaxText ? ChatError.TextTooLong : ChatError.None;
    }

    public static ChatMessage FromUser(Guid accountId, Guid? topicId, Guid authorUserId, string text, Guid? movementId, Guid? openedTopicId,
        DateTime utcNow)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            TopicId = topicId,
            AuthorUserId = authorUserId,
            Kind = ChatMessageKind.User,
            Text = text.Trim(),
            MovementId = movementId,
            OpenedTopicId = openedTopicId,
            CreatedAt = utcNow,
        };

    public static ChatMessage FromSystem(Guid accountId, Guid? topicId, string text, Guid? movementId, string payload, DateTime utcNow)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            TopicId = topicId,
            Kind = ChatMessageKind.System,
            Text = text,
            MovementId = movementId,
            SystemPayload = payload,
            CreatedAt = utcNow,
        };

    public ChatError Edit(Guid userId, string text, DateTime utcNow)
    {
        if (Kind == ChatMessageKind.System)
        {
            return ChatError.SystemNotEditable;
        }

        if (AuthorUserId != userId)
        {
            return ChatError.NotAuthor;
        }

        if (DeletedAt is not null)
        {
            return ChatError.Deleted;
        }

        if (utcNow - CreatedAt > EditWindow)
        {
            return ChatError.EditWindowClosed;
        }

        var invalid = Validate(text);
        if (invalid != ChatError.None)
        {
            return invalid;
        }

        Text = text.Trim();
        EditedAt = utcNow;
        return ChatError.None;
    }

    public ChatError Delete(Guid userId, DateTime utcNow)
    {
        if (Kind == ChatMessageKind.System)
        {
            return ChatError.SystemNotEditable;
        }

        if (AuthorUserId != userId)
        {
            return ChatError.NotAuthor;
        }

        DeletedAt ??= utcNow;
        Text = string.Empty;
        return ChatError.None;
    }

    /// <summary>Folds a change of the same movement and editor into this system message (5-minute grouping).</summary>
    public void MergeSystem(string text, string payload, DateTime utcNow)
    {
        Text = text;
        SystemPayload = payload;
        EditedAt = utcNow;
    }
}

/// <summary>What a user has read: <see cref="TopicId"/> <see cref="Guid.Empty"/> = the "Geral".</summary>
public class ChatReadState
{
    public Guid UserId { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid TopicId { get; private set; }
    public DateTime LastReadAt { get; private set; }
    public Guid LastReadMessageId { get; private set; }

    protected ChatReadState()
    {
    }

    public static ChatReadState New(Guid userId, Guid accountId, Guid? topicId)
        => new() { UserId = userId, AccountId = accountId, TopicId = topicId ?? Guid.Empty };

    public void Read(Guid messageId, DateTime messageCreatedAt)
    {
        if (messageCreatedAt >= LastReadAt)
        {
            LastReadAt = messageCreatedAt;
            LastReadMessageId = messageId;
        }
    }
}
