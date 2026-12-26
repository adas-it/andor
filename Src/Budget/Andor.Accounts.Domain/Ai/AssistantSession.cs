namespace Andor.Accounts.Domain.Ai;

/// <summary>
/// One conversation of a person with Larito in one account. Private to its user: the last
/// <see cref="MaxPerUser"/> sessions are kept, each for <see cref="Lifetime"/> after its last message (the cleanup job
/// removes the rest). The title and the messages are stored encrypted.
/// </summary>
public class AssistantSession
{
    public const int MaxPerUser = 10;
    public const int MaxTitleLength = 80;

    /// <summary>Messages kept in a session: the oldest are dropped.</summary>
    public const int MaxMessages = 100;

    /// <summary>A stored reply is cut to this length (the model gets it cut shorter, see <c>MaxReplyLength</c>).</summary>
    public const int MaxStoredReply = 20_000;

    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid UserId { get; private set; }
    public string Title { get; private set; } = string.Empty;

    /// <summary>JSON list of <c>{role, text}</c>, oldest first.</summary>
    public string MessagesJson { get; private set; } = "[]";

    /// <summary>The document the conversation is about (<see cref="DocumentReading"/>): later questions get it without a new reading.</summary>
    public Guid? ReadingId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    /// <summary>Changes with every save: two questions answered at once in a session cannot overwrite each other.</summary>
    public Guid Version { get; private set; } = Guid.NewGuid();

    protected AssistantSession()
    {
    }

    public static AssistantSession New(Guid accountId, Guid userId, string firstQuestion, string messagesJson, DateTime utcNow,
        Guid? readingId = null)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            UserId = userId,
            Title = TitleOf(firstQuestion),
            MessagesJson = messagesJson,
            ReadingId = readingId,
            CreatedAt = utcNow,
            UpdatedAt = utcNow,
        };

    public void Update(string messagesJson, DateTime utcNow, Guid? readingId = null)
    {
        MessagesJson = messagesJson;
        ReadingId = readingId ?? ReadingId;
        UpdatedAt = utcNow;
        Version = Guid.NewGuid();
    }

    public bool IsExpired(DateTime utcNow) => UpdatedAt + Lifetime <= utcNow;

    public static string TitleOf(string question)
    {
        var text = string.Join(' ', question.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length <= MaxTitleLength)
        {
            return text;
        }

        // not in the middle of a surrogate pair (an emoji)
        var length = char.IsHighSurrogate(text[MaxTitleLength - 2]) ? MaxTitleLength - 2 : MaxTitleLength - 1;
        return text[..length] + "…";
    }
}
