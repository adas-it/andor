namespace Andor.Accounts.Domain.Ai;

/// <summary>
/// A movement proposed by the AI from a file, waiting for the person to review it. Never a movement by itself: it lives
/// 24 h (the file in a temporary blob) and becomes an attachment only when a movement is saved with its id.
/// </summary>
public class AiDraft
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid BillingOwnerId { get; private set; }

    /// <summary>SHA-256 of the file: the same file again in 24 h returns this draft without a new call.</summary>
    public string FileHash { get; private set; } = string.Empty;
    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public string BlobName { get; private set; } = string.Empty;

    /// <summary>invoice | receipt | payment_proof | other.</summary>
    public string DocumentType { get; private set; } = "other";

    /// <summary>The validated draft (JSON of the API output), returned again on a cache hit.</summary>
    public string DraftJson { get; private set; } = "{}";
    public string WarningsJson { get; private set; } = "[]";

    /// <summary>
    /// What the AI answered, before the rules of the account (encrypted): the draft is built again from it, so a rule
    /// changed since is applied without a new reading. Null on drafts made before it was kept.
    /// </summary>
    public string? ProposalJson { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime ExpiresAt { get; private set; }

    protected AiDraft()
    {
    }

    public static AiDraft New(Guid id, Guid accountId, Guid billingOwnerId, string fileHash, string fileName, string contentType,
        long sizeBytes, string blobName, string documentType, string draftJson, string warningsJson, Guid userId, DateTime utcNow,
        string? proposalJson = null)
        => new()
        {
            Id = id,
            AccountId = accountId,
            BillingOwnerId = billingOwnerId,
            FileHash = fileHash,
            FileName = Path.GetFileName(fileName) is { Length: > 200 } longName ? longName[..200] : Path.GetFileName(fileName),
            ContentType = contentType,
            SizeBytes = sizeBytes,
            BlobName = blobName,
            DocumentType = documentType,
            DraftJson = draftJson,
            WarningsJson = warningsJson,
            ProposalJson = proposalJson,
            CreatedByUserId = userId,
            CreatedAt = utcNow,
            ExpiresAt = utcNow.Add(Lifetime),
        };

    public bool IsExpired(DateTime utcNow) => ExpiresAt <= utcNow;

    /// <summary>Receipts and payment proofs become a "Comprovante"; everything else a "Fatura".</summary>
    public bool IsReceipt => DocumentType is "receipt" or "payment_proof";
}

/// <summary>Tokens of one call as the API reports them: <paramref name="Input"/> does not include the cached ones.</summary>
public readonly record struct AiTokens(long Input, long Output, long CacheWrite = 0, long CacheRead = 0)
{
    public static AiTokens operator +(AiTokens a, AiTokens b)
        => new(a.Input + b.Input, a.Output + b.Output, a.CacheWrite + b.CacheWrite, a.CacheRead + b.CacheRead);
}

/// <summary>
/// AI use per account, month, model, person and kind: the monthly quota (summed per billing owner) in credits and, until
/// a plan has credits, in readings (<c>ai.imports.monthly</c>).
/// </summary>
public class AiUsage
{
    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid BillingOwnerId { get; private set; }

    /// <summary>First day of the month (UTC).</summary>
    public DateOnly Month { get; private set; }
    public string Model { get; private set; } = string.Empty;

    /// <summary>Who used it (plano-uso: usage by member). Null on rows recorded before it was tracked.</summary>
    public Guid? UserId { get; private set; }

    /// <summary>One of <see cref="AiUsageKinds"/>.</summary>
    public string Kind { get; private set; } = AiUsageKinds.DocumentRead;

    public int Count { get; private set; }
    public long InputTokens { get; private set; }
    public long OutputTokens { get; private set; }
    public long CacheWriteTokens { get; private set; }
    public long CacheReadTokens { get; private set; }

    /// <summary>Charged at the prices of the moment: a later price does not change what was used.</summary>
    public long Credits { get; private set; }

    /// <summary>Changes with every use: two uses recorded at once never lose one.</summary>
    public Guid Version { get; private set; } = Guid.NewGuid();

    protected AiUsage()
    {
    }

    public static AiUsage New(Guid accountId, Guid billingOwnerId, DateOnly month, string model, Guid? userId = null,
        string kind = AiUsageKinds.DocumentRead)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            BillingOwnerId = billingOwnerId,
            Month = new DateOnly(month.Year, month.Month, 1),
            Model = model,
            UserId = userId,
            Kind = kind,
        };

    /// <param name="counts">False for a call that is only part of a use (the gate) or that gave no answer.</param>
    public void Add(AiTokens tokens, long credits, bool counts)
    {
        Count += counts ? 1 : 0;
        InputTokens += tokens.Input;
        OutputTokens += tokens.Output;
        CacheWriteTokens += tokens.CacheWrite;
        CacheReadTokens += tokens.CacheRead;
        Credits += credits;
        Version = Guid.NewGuid();
    }
}

public static class AiUsageKinds
{
    /// <summary>"Importar de PDF": a bill, a receipt or a payslip.</summary>
    public const string DocumentRead = "document_read";

    /// <summary>"Importar de PDF" in the list: a statement.</summary>
    public const string StatementRead = "statement_read";

    /// <summary>A question to Larito.</summary>
    public const string ChatQuestion = "chat_question";

    /// <summary>A document read in Larito's chat.</summary>
    public const string ChatDocument = "chat_document";

    /// <summary>What the quota of readings (<c>ai.imports.monthly</c>) counts.</summary>
    public static readonly IReadOnlyList<string> Imports = [DocumentRead, StatementRead];
}
