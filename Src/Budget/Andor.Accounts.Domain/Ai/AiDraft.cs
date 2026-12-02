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
    public Guid CreatedByUserId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime ExpiresAt { get; private set; }

    protected AiDraft()
    {
    }

    public static AiDraft New(Guid id, Guid accountId, Guid billingOwnerId, string fileHash, string fileName, string contentType,
        long sizeBytes, string blobName, string documentType, string draftJson, string warningsJson, Guid userId, DateTime utcNow)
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
            CreatedByUserId = userId,
            CreatedAt = utcNow,
            ExpiresAt = utcNow.Add(Lifetime),
        };

    public bool IsExpired(DateTime utcNow) => ExpiresAt <= utcNow;

    /// <summary>Receipts and payment proofs become a "Comprovante"; everything else a "Fatura".</summary>
    public bool IsReceipt => DocumentType is "receipt" or "payment_proof";
}

/// <summary>AI calls per account and month: the <c>ai.imports.monthly</c> quota (summed per billing owner) and the cost.</summary>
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

    /// <summary><see cref="AiUsageKinds"/>: document_read (bill, receipt, payslip) or statement_read (list import).</summary>
    public string Kind { get; private set; } = AiUsageKinds.DocumentRead;

    public int Count { get; private set; }
    public long InputTokens { get; private set; }
    public long OutputTokens { get; private set; }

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

    public void Add(long inputTokens, long outputTokens)
    {
        Count++;
        InputTokens += inputTokens;
        OutputTokens += outputTokens;
    }
}

public static class AiUsageKinds
{
    public const string DocumentRead = "document_read";
    public const string StatementRead = "statement_read";
}
