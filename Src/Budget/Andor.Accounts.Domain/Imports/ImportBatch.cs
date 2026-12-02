namespace Andor.Accounts.Domain.Imports;

/// <summary>
/// One spreadsheet import (all-or-nothing). Keyed by the <c>Idempotency-Key</c> of the request: the same key returns
/// the stored result instead of importing again.
/// </summary>
public class ImportBatch
{
    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public string IdempotencyKey { get; private set; } = string.Empty;
    public string FileName { get; private set; } = string.Empty;
    public int Count { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public DateTime CreatedAt { get; private set; }

    /// <summary>The API answer, returned again on a repeated key.</summary>
    public string ResultJson { get; private set; } = "{}";

    protected ImportBatch()
    {
    }

    public static ImportBatch New(Guid id, Guid accountId, string idempotencyKey, string fileName, int count, Guid userId, DateTime utcNow,
        string resultJson)
        => new()
        {
            Id = id,
            AccountId = accountId,
            IdempotencyKey = idempotencyKey.Length > 100 ? idempotencyKey[..100] : idempotencyKey,
            FileName = Path.GetFileName(fileName) is { Length: > 200 } longName ? longName[..200] : Path.GetFileName(fileName),
            Count = count,
            CreatedByUserId = userId,
            CreatedAt = utcNow,
            ResultJson = resultJson,
        };
}
