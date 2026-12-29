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

public sealed record AccountsTransferResult(Guid MovementId, Guid PaymentMethodId);

public interface IAccountsGateway
{
    Task<PlanningAccess> GetAccessAsync(Guid accountId, CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<Guid, AssetMovementSummary>> GetAssetMovementsAsync(
        Guid accountId, int year, IReadOnlyList<(Guid AssetId, DateOnly ValueDate)> assets, CancellationToken cancellationToken);
    Task<AccountsTransferResult?> CreateInvestmentTransferAsync(
        Guid accountId, Guid brokerId, string direction, decimal amount, DateOnly date, Guid? paymentMethodId, string? name, Guid transferId, CancellationToken cancellationToken);
    Task<AccountsTransferResult?> UpdateInvestmentTransferAsync(
        Guid accountId, Guid transferId, Guid brokerId, string direction, decimal amount, DateOnly date, Guid? paymentMethodId, string? name, CancellationToken cancellationToken);
    Task<bool> DeleteInvestmentTransferAsync(
        Guid accountId, Guid transferId, CancellationToken cancellationToken);
}

public interface IBrokerRepository
{
    Task<List<Asset>> ListBrokersAsync(Guid accountId, CancellationToken cancellationToken);

    /// <summary>Archived ones too: what they sold in the year still counts for the tax.</summary>
    Task<List<Asset>> ListAllBrokersAsync(Guid accountId, CancellationToken cancellationToken);
    Task<Asset?> GetBrokerAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken);
    Task<List<BrokerEntry>> ListEntriesAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken);
    Task<List<BrokerEntry>> ListEntriesForBrokersAsync(Guid accountId, IReadOnlyCollection<Guid> brokerIds, CancellationToken cancellationToken);
    Task<BrokerEntry?> GetEntryAsync(Guid accountId, Guid brokerId, Guid entryId, CancellationToken cancellationToken);
    Task AddEntryAsync(BrokerEntry entry, CancellationToken cancellationToken);
    Task DeleteEntryAsync(BrokerEntry entry, CancellationToken cancellationToken);
    Task<List<BrokerPart>> ListPartsAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken);
    Task<List<BrokerPart>> ListPartsForBrokersAsync(Guid accountId, IReadOnlyCollection<Guid> brokerIds, CancellationToken cancellationToken);
    Task<List<BrokerPart>> ListPartsBySubjectAsync(Guid accountId, BrokerPartSubjectType? subjectType, Guid? subjectId, CancellationToken cancellationToken);
    Task<BrokerPart?> GetPartAsync(Guid accountId, Guid brokerId, Guid partId, CancellationToken cancellationToken);
    Task AddPartAsync(BrokerPart part, CancellationToken cancellationToken);
    Task DeletePartAsync(BrokerPart part, CancellationToken cancellationToken);
    Task ReplacePartTargetsAsync(Guid partId, IReadOnlyList<BrokerPartTarget> targets, CancellationToken cancellationToken);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public interface IHoldingRepository
{
    Task<List<Holding>> ListByBrokerAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken);
    Task<Holding?> GetByIdAsync(Guid accountId, Guid brokerId, Guid holdingId, CancellationToken cancellationToken);
    Task AddAsync(Holding holding, CancellationToken cancellationToken);
    Task DeleteAsync(Holding holding, CancellationToken cancellationToken);
    Task AddTradeAsync(HoldingTrade trade, CancellationToken cancellationToken);
    Task<HoldingTrade?> GetTradeAsync(Guid accountId, Guid holdingId, Guid tradeId, CancellationToken cancellationToken);
    Task DeleteTradeAsync(HoldingTrade trade, CancellationToken cancellationToken);
    Task DetachPartAsync(Guid accountId, Guid partId, DateTime utcNow, CancellationToken cancellationToken);
    Task MoveBrokerHoldingsAsync(Guid accountId, Guid sourceBrokerId, Guid targetBrokerId, Guid? targetPartId, DateTime utcNow, CancellationToken cancellationToken);
    Task<List<ExchangeRate>> ListExchangeRatesAsync(Guid accountId, CancellationToken cancellationToken);
    Task<ExchangeRate?> GetExchangeRateAsync(Guid accountId, string currency, CancellationToken cancellationToken);
    Task AddExchangeRateAsync(ExchangeRate rate, CancellationToken cancellationToken);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>The list of securities that all accounts share.</summary>
public interface ISecurityRepository
{
    Task<List<Security>> ListByTickerAsync(string ticker, CancellationToken cancellationToken);

    /// <summary>Adds the ones not known yet. The list is only a help: a failure here never undoes what the person saved.</summary>
    Task AddMissingAsync(IReadOnlyList<Security> securities, CancellationToken cancellationToken);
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

    /// <summary>Of the broker import. Accounts charges its tokens, so the model needs a price in the <c>Ai:Prices</c> of Accounts.</summary>
    public string ImportModel { get; set; } = "claude-haiku-5-5";
    public int ImportMaxTokens { get; set; } = 20000;
    public int ImportTimeoutSeconds { get; set; } = 180;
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
