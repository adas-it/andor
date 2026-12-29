using Andor.Chat.Domain;
using Andor.Foundation.Contracts.Results;

namespace Andor.Chat.Application;

/// <summary>Error codes of the chat (17_xxx). <see cref="Forbidden"/> is answered with 403 by the controllers.</summary>
public static class ChatErrors
{
    public const int Forbidden = 17_001;
    public const int RateLimited = 17_012;
    public const int MovementNotFound = 17_013;
    public const int SubjectDeleted = 17_013;

    public static ErrorModel NoAccess() => new(Forbidden, "You don't have access to this account's chat.");

    public static ErrorModel TooManyMessages() => new(RateLimited, "Too many messages. Wait a minute and try again.");

    public static ErrorModel UnknownMovement() => new(MovementNotFound, "Movement not found in this account.");

    public static ErrorModel SubjectDeletedError() => new(SubjectDeleted, "Conversation of a deleted subject: read only.");

    public static ErrorModel Of(ChatError error) => error switch
    {
        ChatError.EmptyText => new ErrorModel(17_002, "The message is empty."),
        ChatError.TextTooLong => new ErrorModel(17_003, $"The message is longer than {ChatMessage.MaxText} characters."),
        ChatError.NotAuthor => new ErrorModel(17_004, "Only the author can change this message."),
        ChatError.EditWindowClosed => new ErrorModel(17_005, "Messages can only be edited for 15 minutes."),
        ChatError.SystemNotEditable => new ErrorModel(17_006, "System messages cannot be changed."),
        ChatError.Deleted => new ErrorModel(17_007, "The message was deleted."),
        ChatError.TopicNotFound => new ErrorModel(17_008, "Topic not found."),
        ChatError.MessageNotFound => new ErrorModel(17_009, "Message not found."),
        ChatError.AlreadyResolved => new ErrorModel(17_010, "The topic is already resolved."),
        ChatError.AlreadyOpen => new ErrorModel(17_011, "The topic is already open."),
        ChatError.SubjectDeleted => SubjectDeletedError(),
        ChatError.InvalidSubject => new ErrorModel(17_014, "Invalid subject type."),
        _ => new ErrorModel(17_000, "Chat error."),
    };
}
