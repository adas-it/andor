namespace Andor.Chat.Contracts;

/// <summary><c>POST .../messages</c> and <c>.../topics/{id}/messages</c>.</summary>
public record PostMessageInput(string Text, Guid? MovementId = null);

public record EditMessageInput(string Text);

/// <summary><c>POST .../read</c>: <c>TopicId</c> null = the "Geral".</summary>
public record ReadInput(Guid? TopicId, Guid LastReadMessageId);

public record ChatAuthorOutput(string UserId, string Name, string Initials);

/// <summary>The movement linked to a message, as Accounts has it now (never stored by the chat).</summary>
public record ChatMovementOutput(
    string Id,
    string Name,
    decimal Value,
    string Kind,
    string Date,
    string? Category,
    string? CategoryIcon,
    string? CategoryColor,
    string? SubCategory,
    string? PaymentMethod,
    bool Deleted,
    string? CreatedByUserId = null);

public record ChatTopicRefOutput(string Id, string Status, int ReplyCount);

/// <summary>A change in a system message: <c>Field</c> category | subCategory | value | date | paymentMethod | lines.</summary>
public record ChatChangeOutput(string Field, string? From, string? To);

/// <summary><c>Action</c>: edited | deleted | reverted | resolved | reopened.</summary>
public record ChatSystemOutput(string Action, ChatAuthorOutput? Editor, string? MovementName, IReadOnlyList<ChatChangeOutput> Changes);

/// <summary><c>Kind</c>: user | system. Deleted messages come with an empty text and <c>Deleted</c>.</summary>
public record ChatMessageOutput(
    string Id,
    string? TopicId,
    string Kind,
    ChatAuthorOutput? Author,
    string Text,
    DateTime CreatedAt,
    DateTime? EditedAt,
    bool Deleted,
    ChatMovementOutput? Movement,
    ChatTopicRefOutput? Topic,
    ChatSystemOutput? System);

public record ChatMessagesOutput(IReadOnlyList<ChatMessageOutput> Items, bool HasMore);

public record ChatSubjectOutput(
    string Type,
    string Id,
    string Name,
    string? Color,
    int? CoverScene,
    string? TemplateKey,
    bool Deleted);

/// <summary>Left column: <c>Preview</c> "Ana: Foi o jantar…", <c>Unread</c> for the caller.</summary>
public record ChatTopicListItemOutput(
    string Id,
    string Status,
    ChatMovementOutput? Movement,
    string? Preview,
    DateTime LastMessageAt,
    int Unread,
    int ReplyCount,
    ChatSubjectOutput? Subject = null,
    DateTime? ArchiveOfferDismissedAt = null);

public record ChatTopicOutput(
    string Id,
    string Status,
    string? MovementId,
    ChatAuthorOutput? CreatedBy,
    ChatAuthorOutput? ResolvedBy,
    DateTime? ResolvedAt,
    ChatMovementOutput? Movement,
    IReadOnlyList<ChatMessageOutput> Messages,
    ChatSubjectOutput? Subject = null,
    DateTime? ArchiveOfferDismissedAt = null);

public record ChatUnreadOutput(int General, int Topics, int Total);
