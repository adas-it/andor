namespace Andor.Accounts.Domain.FinancialMovements;

/// <summary>Invoice (fatura), receipt (comprovante) or other file. A receipt marks a planned movement as realized.</summary>
public enum AttachmentKind
{
    Invoice = 1,
    Receipt = 2,
    Other = 3,
}

/// <summary>A file attached to a movement, stored in a private blob container (<see cref="BlobName"/>).</summary>
public class FinancialMovementAttachment
{
    public const long MaxSizeBytes = 10 * 1024 * 1024;

    public static readonly IReadOnlySet<string> AllowedContentTypes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "image/jpeg", "image/png", "image/heic", "application/pdf" };

    public Guid Id { get; private set; }
    public Guid FinancialMovementId { get; private set; }
    public Guid AccountId { get; private set; }
    public AttachmentKind Kind { get; private set; }
    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public string BlobName { get; private set; } = string.Empty;
    public Guid UploadedByUserId { get; private set; }
    public DateTime UploadedAt { get; private set; }

    protected FinancialMovementAttachment()
    {
    }

    public static FinancialMovementAttachment New(FinancialMovement movement, AttachmentKind kind, string fileName, string contentType,
        long sizeBytes, string blobName, Guid userId, DateTime utcNow, Guid? id = null)
        => new()
        {
            Id = id ?? Guid.NewGuid(),
            FinancialMovementId = movement.Id.Value,
            AccountId = movement.AccountId.Value,
            Kind = kind,
            FileName = Path.GetFileName(fileName).Length > 200 ? Path.GetFileName(fileName)[..200] : Path.GetFileName(fileName),
            ContentType = contentType,
            SizeBytes = sizeBytes,
            BlobName = blobName,
            UploadedByUserId = userId,
            UploadedAt = utcNow,
        };

    /// <summary>Whether a file of this type and size can be attached.</summary>
    public static bool Accepts(string? contentType, long sizeBytes)
        => sizeBytes is > 0 and <= MaxSizeBytes && contentType is not null && AllowedContentTypes.Contains(contentType);

    /// <summary>Whether a receipt marks the movement as realized: it is planned and its date is today or earlier.</summary>
    public static bool ReceiptRealizes(bool alreadyRealized, DateTime date, DateTime utcNow)
        => !alreadyRealized && DateOnly.FromDateTime(date) <= DateOnly.FromDateTime(utcNow);

    public static string KindCode(AttachmentKind kind) => kind switch
    {
        AttachmentKind.Invoice => "invoice",
        AttachmentKind.Receipt => "receipt",
        _ => "other",
    };

    public static AttachmentKind ParseKind(string? value) => value?.ToLowerInvariant() switch
    {
        "invoice" => AttachmentKind.Invoice,
        "receipt" => AttachmentKind.Receipt,
        _ => AttachmentKind.Other,
    };
}
