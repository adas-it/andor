using Andor.Assets.Contracts;
using Andor.Assets.Domain;
using Andor.Foundation.Contracts.Results;

namespace Andor.Assets.Application;

public interface IAssetsService
{
    Task<ApplicationResult<AssetsListOutput?>> ListAsync(Guid accountId, bool includeArchived, int? year, CancellationToken cancellationToken);
    Task<ApplicationResult<AssetOutput?>> GetByIdAsync(Guid accountId, Guid assetId, int? year, CancellationToken cancellationToken);
    Task<ApplicationResult<AssetOutput?>> CreateAsync(Guid accountId, AssetInput input, CancellationToken cancellationToken);
    Task<ApplicationResult<AssetOutput?>> UpdateAsync(Guid accountId, Guid assetId, AssetInput input, CancellationToken cancellationToken);
    Task<ApplicationResult<AssetOutput?>> RecordValuationAsync(Guid accountId, Guid assetId, AssetValuationInput input, CancellationToken cancellationToken);
    Task<ApplicationResult<AssetOutput?>> ArchiveAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken);
    Task<ApplicationResult<AssetOutput?>> UnarchiveAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken);
    Task<ApplicationResult<object?>> DeleteAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken);
    Task<ApplicationResult<List<AssetBatchItemOutput>?>> GetBatchAsync(Guid accountId, AssetsBatchInput input, CancellationToken cancellationToken);
    Task<ApplicationResult<AssetsUsageOutput?>> GetUsageAsync(Guid accountId, CancellationToken cancellationToken);
    Task<ApplicationResult<AssetAttachmentOutput?>> UploadAttachmentAsync(
        Guid accountId, Guid assetId, Stream content, string fileName, string contentType, long sizeBytes, int kind, Guid userId, CancellationToken cancellationToken, int? kindVersion = null);
    Task<AssetAttachmentDownload?> DownloadAttachmentAsync(
        Guid accountId, Guid assetId, Guid attachmentId, CancellationToken cancellationToken);
    Task<ApplicationResult<object?>> DeleteAttachmentAsync(
        Guid accountId, Guid assetId, Guid attachmentId, CancellationToken cancellationToken);
    Task<ApplicationResult<AssetDocumentExtractionOutput?>> ExtractAttachmentAsync(
        Guid accountId, Guid assetId, Guid attachmentId, CancellationToken cancellationToken);
}

public sealed class AssetsService(
    IAssetRepository repository,
    IAccountsGateway accounts,
    IAssetAttachmentStorage attachmentStorage,
    IAssetDocumentExtractor documentExtractor,
    TimeProvider time) : IAssetsService
{
    public async Task<ApplicationResult<AssetsListOutput?>> ListAsync(Guid accountId, bool includeArchived, int? year, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanView)
        {
            return Forbidden<AssetsListOutput?>();
        }

        var targetYear = year ?? time.GetUtcNow().Year;
        var items = await repository.ListByAccountAsync(accountId, includeArchived, cancellationToken);
        var summaries = await accounts.GetAssetMovementsAsync(
            accountId, targetYear, items.Select(x => (x.Id, x.ValueDate)).ToList(), cancellationToken);

        var outputs = items.Select(a => ToOutput(a, summaries.GetValueOrDefault(a.Id))).ToList();
        var active = outputs.Where(x => !x.Archived).ToList();

        var totalGross = decimal.Round(active.Sum(x => x.EstimatedValue), 2);
        var totalDebt = decimal.Round(active.Sum(x => x.HasDebt ? (x.EffectiveDebtBalance ?? x.DebtBalance ?? 0m) : 0m), 2);
        var totalNet = decimal.Round(active.Sum(x => x.NetValue), 2);
        var totalYearContrib = decimal.Round(active.Sum(x => x.YearContributions), 2);

        var liquidity = new AssetsLiquiditySummary(
            Daily: decimal.Round(active.Where(x => x.Liquidity == (int)AssetLiquidity.Daily).Sum(x => x.EstimatedValue), 2),
            Days30: decimal.Round(active.Where(x => x.Liquidity == (int)AssetLiquidity.Days30).Sum(x => x.EstimatedValue), 2),
            Locked: decimal.Round(active.Where(x => x.Liquidity == (int)AssetLiquidity.Locked).Sum(x => x.EstimatedValue), 2),
            Illiquid: decimal.Round(active.Where(x => x.Liquidity == (int)AssetLiquidity.Illiquid).Sum(x => x.EstimatedValue), 2));

        var activeCount = includeArchived ? active.Count : outputs.Count;
        return ApplicationResult<AssetsListOutput?>.Success(Data: new AssetsListOutput(
            totalGross, totalDebt, totalNet, totalYearContrib, liquidity, activeCount, access.AssetsMax, outputs));
    }

    public async Task<ApplicationResult<AssetOutput?>> GetByIdAsync(Guid accountId, Guid assetId, int? year, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanView)
        {
            return Forbidden<AssetOutput?>();
        }

        var asset = await repository.GetByIdAsync(accountId, assetId, cancellationToken);
        if (asset is null)
        {
            return NotFound<AssetOutput?>();
        }

        var targetYear = year ?? time.GetUtcNow().Year;
        var summaries = await accounts.GetAssetMovementsAsync(accountId, targetYear, [(asset.Id, asset.ValueDate)], cancellationToken);
        return ApplicationResult<AssetOutput?>.Success(Data: ToOutput(asset, summaries.GetValueOrDefault(asset.Id)));
    }

    public async Task<ApplicationResult<AssetOutput?>> CreateAsync(Guid accountId, AssetInput input, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<AssetOutput?>();
        }

        var activeCount = await repository.CountActiveAsync(accountId, cancellationToken);
        var (result, asset) = Asset.Create(accountId, ToDetails(input), time.GetUtcNow().UtcDateTime, access.AssetsMax, activeCount);
        if (result.IsFailure || asset is null)
        {
            return FromDomainFailure<AssetOutput?>(result);
        }

        await repository.AddAsync(asset, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);
        return ApplicationResult<AssetOutput?>.Success(Data: ToOutput(asset, null));
    }

    public async Task<ApplicationResult<AssetOutput?>> UpdateAsync(Guid accountId, Guid assetId, AssetInput input, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<AssetOutput?>();
        }

        var asset = await repository.GetByIdAsync(accountId, assetId, cancellationToken);
        if (asset is null)
        {
            return NotFound<AssetOutput?>();
        }

        var result = asset.Update(ToDetails(input), time.GetUtcNow().UtcDateTime);
        if (result.IsFailure)
        {
            return FromDomainFailure<AssetOutput?>(result);
        }

        await repository.SaveChangesAsync(cancellationToken);
        var summaries = await accounts.GetAssetMovementsAsync(accountId, time.GetUtcNow().Year, [(asset.Id, asset.ValueDate)], cancellationToken);
        return ApplicationResult<AssetOutput?>.Success(Data: ToOutput(asset, summaries.GetValueOrDefault(asset.Id)));
    }

    public async Task<ApplicationResult<AssetOutput?>> RecordValuationAsync(Guid accountId, Guid assetId, AssetValuationInput input, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<AssetOutput?>();
        }

        var asset = await repository.GetByIdAsync(accountId, assetId, cancellationToken);
        if (asset is null)
        {
            return NotFound<AssetOutput?>();
        }

        var (result, _) = asset.RecordValuation(input.Date, input.Value, time.GetUtcNow().UtcDateTime);
        if (result.IsFailure)
        {
            return FromDomainFailure<AssetOutput?>(result);
        }

        await repository.SaveChangesAsync(cancellationToken);
        var summaries = await accounts.GetAssetMovementsAsync(accountId, time.GetUtcNow().Year, [(asset.Id, asset.ValueDate)], cancellationToken);
        return ApplicationResult<AssetOutput?>.Success(Data: ToOutput(asset, summaries.GetValueOrDefault(asset.Id)));
    }

    public async Task<ApplicationResult<AssetOutput?>> ArchiveAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<AssetOutput?>();
        }

        var asset = await repository.GetByIdAsync(accountId, assetId, cancellationToken);
        if (asset is null)
        {
            return NotFound<AssetOutput?>();
        }

        asset.Archive(time.GetUtcNow().UtcDateTime);
        await repository.SaveChangesAsync(cancellationToken);
        return ApplicationResult<AssetOutput?>.Success(Data: ToOutput(asset, null));
    }

    public async Task<ApplicationResult<AssetOutput?>> UnarchiveAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<AssetOutput?>();
        }

        var asset = await repository.GetByIdAsync(accountId, assetId, cancellationToken);
        if (asset is null)
        {
            return NotFound<AssetOutput?>();
        }

        var activeCount = await repository.CountActiveAsync(accountId, cancellationToken);
        var result = asset.Unarchive(time.GetUtcNow().UtcDateTime, access.AssetsMax, activeCount);
        if (result.IsFailure)
        {
            return FromDomainFailure<AssetOutput?>(result);
        }

        await repository.SaveChangesAsync(cancellationToken);
        return ApplicationResult<AssetOutput?>.Success(Data: ToOutput(asset, null));
    }

    public async Task<ApplicationResult<object?>> DeleteAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<object?>();
        }

        var asset = await repository.GetByIdAsync(accountId, assetId, cancellationToken);
        if (asset is null)
        {
            return NotFound<object?>();
        }

        await repository.DeleteAsync(asset, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);
        return ApplicationResult<object?>.Success(Data: new { deleted = true });
    }

    public async Task<ApplicationResult<List<AssetBatchItemOutput>?>> GetBatchAsync(Guid accountId, AssetsBatchInput input, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanView)
        {
            return Forbidden<List<AssetBatchItemOutput>?>();
        }

        var ids = (input.Ids ?? []).Distinct().Take(100).ToList();
        var items = await repository.GetByIdsAsync(accountId, ids, cancellationToken);
        var summaries = await accounts.GetAssetMovementsAsync(
            accountId, time.GetUtcNow().Year, items.Select(x => (x.Id, x.ValueDate)).ToList(), cancellationToken);

        var output = items.Select(a =>
        {
            var s = summaries.GetValueOrDefault(a.Id);
            var sum = s?.SumSinceValueDate ?? 0m;
            var debtPaid = s?.DebtPaymentsSinceValueDate ?? 0m;
            return new AssetBatchItemOutput(
                a.Id, a.Name, (int)a.Type, a.CurrentValue,
                a.ComputeEstimatedValue(sum), a.ComputeNetValue(sum, debtPaid),
                a.ComputeEffectiveDebtBalance(debtPaid), a.Archived);
        }).ToList();

        return ApplicationResult<List<AssetBatchItemOutput>?>.Success(Data: output);
    }

    public async Task<ApplicationResult<AssetsUsageOutput?>> GetUsageAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanView)
        {
            return Forbidden<AssetsUsageOutput?>();
        }

        var count = await repository.CountActiveAsync(accountId, cancellationToken);
        return ApplicationResult<AssetsUsageOutput?>.Success(Data: new AssetsUsageOutput(count));
    }

    public async Task<ApplicationResult<AssetAttachmentOutput?>> UploadAttachmentAsync(
        Guid accountId, Guid assetId, Stream content, string fileName, string contentType, long sizeBytes, int kind, Guid userId, CancellationToken cancellationToken, int? kindVersion = null)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<AssetAttachmentOutput?>();
        }

        var asset = await repository.GetByIdAsync(accountId, assetId, cancellationToken);
        if (asset is null)
        {
            return NotFound<AssetAttachmentOutput?>();
        }

        if (sizeBytes <= 0 || sizeBytes > AssetAttachment.MaxSizeBytes)
        {
            return ApplicationResult<AssetAttachmentOutput?>.Failure(
                [new ErrorModel((int)AssetErrorCode.InvalidAttachment, "File must be between 1 byte and 10 MB.", "file")]);
        }

        var normalizedType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType.Trim().ToLowerInvariant();
        if (!AssetAttachment.AllowedContentTypes.Contains(normalizedType))
        {
            return ApplicationResult<AssetAttachmentOutput?>.Failure(
                [new ErrorModel((int)AssetErrorCode.InvalidAttachment, "Only PDF, PNG, JPEG, and HEIC files are allowed.", "file")]);
        }

        var normalizedKind = kindVersion == 2
            ? kind
            : kind switch
            {
                (int)AssetAttachmentKind.Insurance => (int)AssetAttachmentKind.Invoice,
                (int)AssetAttachmentKind.Invoice => (int)AssetAttachmentKind.Insurance,
                _ => kind,
            };

        var attachmentKind = Enum.IsDefined(typeof(AssetAttachmentKind), normalizedKind)
            ? (AssetAttachmentKind)normalizedKind
            : AssetAttachmentKind.Other;
        var id = Guid.NewGuid();
        var ext = Path.GetExtension(fileName);
        var blobName = $"{accountId}/{assetId}/{id}{ext}";

        await attachmentStorage.UploadAsync(blobName, content, normalizedType, cancellationToken);

        var attachment = AssetAttachment.Create(
            id, assetId, accountId, attachmentKind, fileName, normalizedType, sizeBytes, blobName, userId, time.GetUtcNow().UtcDateTime);
        await repository.AddAttachmentAsync(attachment, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);

        return ApplicationResult<AssetAttachmentOutput?>.Success(Data: ToAttachmentOutput(attachment));
    }

    public async Task<AssetAttachmentDownload?> DownloadAttachmentAsync(
        Guid accountId, Guid assetId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanView)
        {
            return null;
        }

        var attachment = await repository.GetAttachmentAsync(accountId, assetId, attachmentId, cancellationToken);
        if (attachment is null)
        {
            return null;
        }

        var stream = await attachmentStorage.OpenReadAsync(attachment.BlobName, cancellationToken);
        return stream is null ? null : new AssetAttachmentDownload(stream, attachment.ContentType, attachment.FileName);
    }

    public async Task<ApplicationResult<object?>> DeleteAttachmentAsync(
        Guid accountId, Guid assetId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<object?>();
        }

        var attachment = await repository.GetAttachmentAsync(accountId, assetId, attachmentId, cancellationToken);
        if (attachment is null)
        {
            return ApplicationResult<object?>.Failure(
                [new ErrorModel((int)AssetErrorCode.AttachmentNotFound, "Attachment not found.", "attachmentId")]);
        }

        await attachmentStorage.DeleteAsync(attachment.BlobName, cancellationToken);
        await repository.DeleteAttachmentAsync(attachment, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);
        return ApplicationResult<object?>.Success(Data: new { deleted = true });
    }

    public async Task<ApplicationResult<AssetDocumentExtractionOutput?>> ExtractAttachmentAsync(
        Guid accountId, Guid assetId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<AssetDocumentExtractionOutput?>();
        }

        if (!documentExtractor.IsConfigured)
        {
            return ApplicationResult<AssetDocumentExtractionOutput?>.Failure(
                [new ErrorModel((int)AssetErrorCode.AiNotConfigured, "AI document extraction is not configured.", "ai")]);
        }

        var asset = await repository.GetByIdAsync(accountId, assetId, cancellationToken);
        if (asset is null)
        {
            return NotFound<AssetDocumentExtractionOutput?>();
        }

        var attachment = await repository.GetAttachmentAsync(accountId, assetId, attachmentId, cancellationToken);
        if (attachment is null)
        {
            return ApplicationResult<AssetDocumentExtractionOutput?>.Failure(
                [new ErrorModel((int)AssetErrorCode.AttachmentNotFound, "Attachment not found.", "attachmentId")]);
        }

        await using var stream = await attachmentStorage.OpenReadAsync(attachment.BlobName, cancellationToken);
        if (stream is null)
        {
            return ApplicationResult<AssetDocumentExtractionOutput?>.Failure(
                [new ErrorModel((int)AssetErrorCode.AttachmentNotFound, "Attachment content not found.", "attachmentId")]);
        }

        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        var extraction = await documentExtractor.ExtractAsync(
            buffer.ToArray(), attachment.ContentType, asset.Name, access.Currency, cancellationToken);

        return extraction.Status switch
        {
            AssetExtractionStatus.Ok when extraction.Data is not null =>
                ApplicationResult<AssetDocumentExtractionOutput?>.Success(Data: extraction.Data),
            AssetExtractionStatus.NotConfigured =>
                ApplicationResult<AssetDocumentExtractionOutput?>.Failure(
                    [new ErrorModel((int)AssetErrorCode.AiNotConfigured, "AI document extraction is not configured.", "ai")]),
            _ =>
                ApplicationResult<AssetDocumentExtractionOutput?>.Failure(
                    [new ErrorModel((int)AssetErrorCode.AiUnavailable, "Could not extract data from this document.", "ai")]),
        };
    }

    private static AssetDetails ToDetails(AssetInput input) => new(
        input.Name ?? string.Empty,
        (AssetType)input.Type,
        input.Subtype,
        input.CurrentValue,
        input.ValueDate,
        input.MonthlyReturnRate,
        (AssetLiquidity)input.Liquidity,
        input.Institution,
        input.PurchaseValue,
        input.PurchaseDate,
        input.HasDebt,
        input.DebtBalance,
        input.DebtMonthlyPayment,
        input.DebtEndDate,
        input.Notes);

    private static AssetOutput ToOutput(Asset asset, AssetMovementSummary? summary)
    {
        var since = summary?.SumSinceValueDate ?? 0m;
        var debtPaid = summary?.DebtPaymentsSinceValueDate ?? 0m;
        return new AssetOutput(
            asset.Id,
            asset.AccountId,
            asset.Name,
            (int)asset.Type,
            asset.Subtype,
            asset.CurrentValue,
            asset.ValueDate,
            asset.ComputeEstimatedValue(since),
            asset.ComputeNetValue(since, debtPaid),
            summary?.YearTotal ?? 0m,
            summary?.MovementCount ?? 0,
            asset.MonthlyReturnRate,
            (int)asset.Liquidity,
            asset.Institution,
            asset.PurchaseValue,
            asset.PurchaseDate,
            asset.HasDebt,
            asset.DebtBalance,
            asset.DebtMonthlyPayment,
            asset.DebtEndDate,
            asset.Notes,
            asset.Archived,
            asset.CreatedAt,
            asset.UpdatedAt,
            asset.Valuations
                .OrderByDescending(v => v.Date)
                .ThenByDescending(v => v.CreatedAt)
                .Select(v => new AssetValuationOutput(v.Id, v.Date, v.Value, v.CreatedAt))
                .ToList(),
            EffectiveDebtBalance: asset.ComputeEffectiveDebtBalance(debtPaid),
            YearExpenses: summary?.YearExpenses ?? 0m,
            AcquisitionTotal: summary?.AcquisitionTotal ?? 0m,
            LoanDisbursementTotal: summary?.LoanDisbursementTotal ?? 0m,
            Attachments: asset.Attachments
                .OrderByDescending(a => a.UploadedAt)
                .Select(ToAttachmentOutput)
                .ToList());
    }

    private static AssetAttachmentOutput ToAttachmentOutput(AssetAttachment a)
        => new(a.Id, (int)a.Kind, a.FileName, a.ContentType, a.SizeBytes, a.UploadedAt);

    private static ApplicationResult<T> Forbidden<T>() where T : class?
        => ApplicationResult<T>.Failure([new ErrorModel((int)AssetErrorCode.Forbidden, "Access denied.", "accountId")]);

    private static ApplicationResult<T> NotFound<T>() where T : class?
        => ApplicationResult<T>.Failure([new ErrorModel((int)AssetErrorCode.AssetNotFound, "Asset not found.", "assetId")]);

    private static ApplicationResult<T> FromDomainFailure<T>(Andor.Foundation.Domain.ValuesObjects.DomainResult result) where T : class?
        => ApplicationResult<T>.Failure(
            result.Errors.Select(e => new ErrorModel((int)e.Error, e.Message, e.FieldName)).ToList());
}
