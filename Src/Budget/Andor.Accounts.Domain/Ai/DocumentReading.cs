namespace Andor.Accounts.Domain.Ai;

/// <summary>
/// What was read once from a document, as JSON: later questions and proposals use it, never the file (which is not kept
/// here). Private to who sent the document; the name of the file, the reading and the proposal are stored encrypted. The
/// cleanup job removes it after <see cref="Lifetime"/>.
/// </summary>
public class DocumentReading
{
    public const int MaxFileName = 200;

    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid UserId { get; private set; }

    /// <summary>SHA-256 of the file (or of the reading, when it came already read): the same one again is not read again.</summary>
    public string FileHash { get; private set; } = string.Empty;
    public string FileName { get; private set; } = string.Empty;

    /// <summary>One of <see cref="DocumentReadingSources"/>.</summary>
    public string Source { get; private set; } = DocumentReadingSources.Larito;
    public string ReadingJson { get; private set; } = "{}";

    /// <summary>The movements proposed last from this document; its id is what makes saving them twice harmless.</summary>
    public Guid? ProposalId { get; private set; }
    public string? ProposalJson { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime ExpiresAt { get; private set; }

    protected DocumentReading()
    {
    }

    public static DocumentReading New(Guid accountId, Guid userId, string fileHash, string fileName, string source, string readingJson,
        DateTime utcNow)
    {
        var name = Path.GetFileName(fileName);
        return new DocumentReading
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            UserId = userId,
            FileHash = fileHash,
            FileName = name.Length > MaxFileName ? name[..MaxFileName] : name,
            Source = source,
            ReadingJson = readingJson,
            CreatedAt = utcNow,
            ExpiresAt = utcNow + Lifetime,
        };
    }

    public void Replace(string readingJson) => ReadingJson = readingJson;

    /// <summary>
    /// Keeps the proposal. The same one keeps its id (confirming twice saves once); a different one, or one asked again
    /// after it was saved, gets a new id.
    /// </summary>
    public Guid Propose(string proposalJson, bool lastWasSaved)
    {
        if (ProposalId is not { } id || lastWasSaved || ProposalJson != proposalJson)
        {
            id = Guid.NewGuid();
            ProposalId = id;
            ProposalJson = proposalJson;
        }

        return id;
    }
}

public static class DocumentReadingSources
{
    /// <summary>Read by Larito from a file sent in the chat.</summary>
    public const string Larito = "larito";

    /// <summary>Read by the person's own Claude and sent through the MCP connector.</summary>
    public const string Claude = "claude";
}
