using Andor.Assets.Domain;

namespace Andor.Assets.Application;

public interface IAssetRepository
{
    Task<List<Asset>> ListByAccountAsync(Guid accountId, bool includeArchived, CancellationToken cancellationToken);
    Task<Asset?> GetByIdAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken);
    Task<List<Asset>> GetByIdsAsync(Guid accountId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
    Task<int> CountActiveAsync(Guid accountId, CancellationToken cancellationToken);
    Task AddAsync(Asset asset, CancellationToken cancellationToken);
    Task AddAttachmentAsync(AssetAttachment attachment, CancellationToken cancellationToken);
    Task<AssetAttachment?> GetAttachmentAsync(Guid accountId, Guid assetId, Guid attachmentId, CancellationToken cancellationToken);
    Task DeleteAttachmentAsync(AssetAttachment attachment, CancellationToken cancellationToken);
    Task AddNoteAsync(AssetNote note, CancellationToken cancellationToken);
    Task<AssetNote?> GetNoteAsync(Guid accountId, Guid assetId, Guid noteId, CancellationToken cancellationToken);
    Task DeleteNoteAsync(AssetNote note, CancellationToken cancellationToken);
    Task EnqueueAssetDeletedEventAsync(Guid accountId, Guid assetId, Guid userId, DateTime utcNow, CancellationToken cancellationToken);
    Task SaveChangesAsync(CancellationToken cancellationToken);
    Task DeleteAsync(Asset asset, CancellationToken cancellationToken);
}

public sealed record PlanningAccess(
    bool IsMember,
    bool CanView,
    bool CanEdit,
    Guid BillingOwnerId,
    string Currency,
    int? AssetsMax);

public sealed record AssetMovementSummary(
    Guid AssetId,
    decimal SumSinceValueDate,
    decimal YearTotal,
    int MovementCount,
    decimal DebtPaymentsSinceValueDate = 0m,
    decimal YearExpenses = 0m,
    decimal AcquisitionTotal = 0m,
    decimal LoanDisbursementTotal = 0m);

public interface IAccountsGateway
{
    Task<PlanningAccess> GetAccessAsync(Guid accountId, CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<Guid, AssetMovementSummary>> GetAssetMovementsAsync(
        Guid accountId, int year, IReadOnlyList<(Guid AssetId, DateOnly ValueDate)> assets, CancellationToken cancellationToken);
}

public interface IAssetAttachmentStorage
{
    Task UploadAsync(string blobName, Stream content, string contentType, CancellationToken cancellationToken);
    Task<Stream?> OpenReadAsync(string blobName, CancellationToken cancellationToken);
    Task DeleteAsync(string blobName, CancellationToken cancellationToken);
}

public sealed record AssetAttachmentDownload(Stream Content, string ContentType, string FileName);

public enum AssetExtractionStatus
{
    Ok = 1,
    NotConfigured = 2,
    Unavailable = 3,
}

public sealed record AssetExtractionResult(
    AssetExtractionStatus Status,
    Andor.Assets.Contracts.AssetDocumentExtractionOutput? Data);

public sealed class AssetAiOptions
{
    public const string SectionName = "Ai";
    public string? ApiKey { get; set; }
    public string Model { get; set; } = "claude-sonnet-4-6";
    public int MaxTokens { get; set; } = 2048;
    public int TimeoutSeconds { get; set; } = 60;
}

public interface IAssetDocumentExtractor
{
    bool IsConfigured { get; }
    Task<AssetExtractionResult> ExtractAsync(
        byte[] content,
        string contentType,
        string assetName,
        string currency,
        CancellationToken cancellationToken);
}
