using System.Text.Json;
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
    Task<ApplicationResult<AssetOutput?>> UpdateAppearanceAsync(Guid accountId, Guid assetId, AssetAppearanceInput input, CancellationToken cancellationToken);
    Task<ApplicationResult<AssetOutput?>> UploadCoverAsync(Guid accountId, Guid assetId, Stream content, string contentType, long sizeBytes, CancellationToken cancellationToken);
    Task<AssetAttachmentDownload?> DownloadCoverAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken);
    Task<ApplicationResult<AssetOutput?>> DeleteCoverAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken);
    Task<ApplicationResult<AssetNoteOutput?>> AddNoteAsync(Guid accountId, Guid assetId, Guid userId, AssetNoteInput input, CancellationToken cancellationToken);
    Task<ApplicationResult<object?>> DeleteNoteAsync(Guid accountId, Guid assetId, Guid noteId, CancellationToken cancellationToken);
    Task<ApplicationResult<AssetOutput?>> RecordValuationAsync(Guid accountId, Guid assetId, AssetValuationInput input, CancellationToken cancellationToken);
    Task<ApplicationResult<AssetOutput?>> ArchiveAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken);
    Task<ApplicationResult<AssetOutput?>> UnarchiveAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken);
    Task<ApplicationResult<object?>> DeleteAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken, Guid? userId = null);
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
        var financial = active.Where(x => x.Type != (int)AssetType.Person && x.Type != (int)AssetType.Pet).ToList();

        var totalGross = decimal.Round(financial.Sum(x => x.EstimatedValue), 2);
        var totalDebt = decimal.Round(financial.Sum(x => x.HasDebt ? (x.EffectiveDebtBalance ?? x.DebtBalance ?? 0m) : 0m), 2);
        var totalNet = decimal.Round(financial.Sum(x => x.NetValue), 2);
        var totalYearContrib = decimal.Round(financial.Sum(x => x.YearContributions), 2);

        var liquidity = new AssetsLiquiditySummary(
            Daily: decimal.Round(financial.Where(x => x.Liquidity == (int)AssetLiquidity.Daily).Sum(x => x.EstimatedValue), 2),
            Days30: decimal.Round(financial.Where(x => x.Liquidity == (int)AssetLiquidity.Days30).Sum(x => x.EstimatedValue), 2),
            Locked: decimal.Round(financial.Where(x => x.Liquidity == (int)AssetLiquidity.Locked).Sum(x => x.EstimatedValue), 2),
            Illiquid: decimal.Round(financial.Where(x => x.Liquidity == (int)AssetLiquidity.Illiquid).Sum(x => x.EstimatedValue), 2));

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

        var (detailsErr, detailsJson) = SerializeDetails(input.Details);
        if (detailsErr is not null)
        {
            return ApplicationResult<AssetOutput?>.Failure([detailsErr]);
        }

        var activeCount = await repository.CountActiveAsync(accountId, cancellationToken);
        var (result, asset) = Asset.Create(accountId, ToDetails(input, detailsJson, access.Currency), time.GetUtcNow().UtcDateTime, access.AssetsMax, activeCount);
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

        var (detailsErr, detailsJson) = SerializeDetails(input.Details);
        if (detailsErr is not null)
        {
            return ApplicationResult<AssetOutput?>.Failure([detailsErr]);
        }

        var result = asset.Update(ToDetails(input, detailsJson, access.Currency), time.GetUtcNow().UtcDateTime);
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

    public async Task<ApplicationResult<AssetOutput?>> UpdateAppearanceAsync(Guid accountId, Guid assetId, AssetAppearanceInput input, CancellationToken cancellationToken)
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

        var result = asset.UpdateAppearance(
            input.Color, input.CoverScene, input.Priority, input.IsFavorite, input.ResponsibleUserId, input.ClearResponsible, time.GetUtcNow().UtcDateTime);
        if (result.IsFailure)
        {
            return FromDomainFailure<AssetOutput?>(result);
        }

        await repository.SaveChangesAsync(cancellationToken);
        var summaries = await accounts.GetAssetMovementsAsync(accountId, time.GetUtcNow().Year, [(asset.Id, asset.ValueDate)], cancellationToken);
        return ApplicationResult<AssetOutput?>.Success(Data: ToOutput(asset, summaries.GetValueOrDefault(asset.Id)));
    }

    public async Task<ApplicationResult<AssetOutput?>> UploadCoverAsync(
        Guid accountId, Guid assetId, Stream content, string contentType, long sizeBytes, CancellationToken cancellationToken)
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

        if (sizeBytes <= 0 || sizeBytes > AssetCoverRules.MaxSizeBytes)
        {
            return ApplicationResult<AssetOutput?>.Failure(
                [new ErrorModel((int)AssetErrorCode.InvalidCover, "Cover must be between 1 byte and 2 MB.", "file")]);
        }

        var normalizedType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType.Trim().ToLowerInvariant();
        if (!AssetCoverRules.AllowedContentTypes.Contains(normalizedType))
        {
            return ApplicationResult<AssetOutput?>.Failure(
                [new ErrorModel((int)AssetErrorCode.InvalidCover, "Cover must be JPEG, PNG, or WebP.", "file")]);
        }

        var ext = normalizedType switch
        {
            "image/png" => ".png",
            "image/webp" => ".webp",
            _ => ".jpg",
        };
        var blobName = $"{accountId}/{assetId}/cover-{Guid.NewGuid()}{ext}";
        await attachmentStorage.UploadAsync(blobName, content, normalizedType, cancellationToken);

        if (!string.IsNullOrWhiteSpace(asset.CoverBlobName))
        {
            await attachmentStorage.DeleteAsync(asset.CoverBlobName, cancellationToken);
        }

        asset.SetCover(blobName, time.GetUtcNow().UtcDateTime);
        await repository.SaveChangesAsync(cancellationToken);
        return ApplicationResult<AssetOutput?>.Success(Data: ToOutput(asset, null));
    }

    public async Task<AssetAttachmentDownload?> DownloadCoverAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanView)
        {
            return null;
        }

        var asset = await repository.GetByIdAsync(accountId, assetId, cancellationToken);
        if (asset is null || string.IsNullOrWhiteSpace(asset.CoverBlobName))
        {
            return null;
        }

        var stream = await attachmentStorage.OpenReadAsync(asset.CoverBlobName, cancellationToken);
        if (stream is null)
        {
            return null;
        }

        var ext = Path.GetExtension(asset.CoverBlobName).ToLowerInvariant();
        var contentType = ext switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => "image/jpeg",
        };
        return new AssetAttachmentDownload(stream, contentType, $"cover{ext}");
    }

    public async Task<ApplicationResult<AssetOutput?>> DeleteCoverAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken)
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

        if (!string.IsNullOrWhiteSpace(asset.CoverBlobName))
        {
            await attachmentStorage.DeleteAsync(asset.CoverBlobName, cancellationToken);
            asset.SetCover(null, time.GetUtcNow().UtcDateTime);
            await repository.SaveChangesAsync(cancellationToken);
        }

        return ApplicationResult<AssetOutput?>.Success(Data: ToOutput(asset, null));
    }

    public async Task<ApplicationResult<AssetNoteOutput?>> AddNoteAsync(
        Guid accountId, Guid assetId, Guid userId, AssetNoteInput input, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<AssetNoteOutput?>();
        }

        var asset = await repository.GetByIdAsync(accountId, assetId, cancellationToken);
        if (asset is null)
        {
            return NotFound<AssetNoteOutput?>();
        }

        var (result, note) = AssetNote.Create(assetId, accountId, userId, input.Date, input.Text, time.GetUtcNow().UtcDateTime);
        if (result.IsFailure || note is null)
        {
            return FromDomainFailure<AssetNoteOutput?>(result);
        }

        await repository.AddNoteAsync(note, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);
        return ApplicationResult<AssetNoteOutput?>.Success(Data: new AssetNoteOutput(note.Id, note.UserId, note.Date, note.Text, note.CreatedAt));
    }

    public async Task<ApplicationResult<object?>> DeleteNoteAsync(Guid accountId, Guid assetId, Guid noteId, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<object?>();
        }

        var note = await repository.GetNoteAsync(accountId, assetId, noteId, cancellationToken);
        if (note is null)
        {
            return ApplicationResult<object?>.Failure(
                [new ErrorModel((int)AssetErrorCode.NoteNotFound, "Note not found.", "noteId")]);
        }

        await repository.DeleteNoteAsync(note, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);
        return ApplicationResult<object?>.Success(Data: new { deleted = true });
    }

    public async Task<ApplicationResult<object?>> DeleteAsync(Guid accountId, Guid assetId, CancellationToken cancellationToken, Guid? userId = null)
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

        if (!string.IsNullOrWhiteSpace(asset.CoverBlobName))
        {
            await attachmentStorage.DeleteAsync(asset.CoverBlobName, cancellationToken);
        }

        await repository.DeleteAsync(asset, cancellationToken);
        await repository.EnqueueAssetDeletedEventAsync(accountId, assetId, userId ?? Guid.Empty, time.GetUtcNow().UtcDateTime, cancellationToken);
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

    private static (ErrorModel? Error, string? Json) SerializeDetails(List<AssetDetailField>? details)
    {
        if (details is null)
        {
            return (null, null);
        }

        if (details.Count > 20)
        {
            return (new ErrorModel((int)AssetErrorCode.InvalidAsset, "At most 20 detail fields are allowed.", "details"), null);
        }

        var cleaned = new List<AssetDetailField>(details.Count);
        foreach (var item in details)
        {
            var label = item.Label?.Trim() ?? string.Empty;
            var value = item.Value?.Trim() ?? string.Empty;
            if (label.Length == 0 || label.Length > 60)
            {
                return (new ErrorModel((int)AssetErrorCode.InvalidAsset, "Detail label must be 1 to 60 characters.", "details"), null);
            }

            if (value.Length > 200)
            {
                return (new ErrorModel((int)AssetErrorCode.InvalidAsset, "Detail value must be at most 200 characters.", "details"), null);
            }

            cleaned.Add(new AssetDetailField(label, value));
        }

        return (null, cleaned.Count == 0 ? string.Empty : JsonSerializer.Serialize(cleaned));
    }

    private static List<AssetDetailField> DeserializeDetails(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<AssetDetailField>>(json) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static AssetDetails ToDetails(AssetInput input, string? detailsJson, string accountCurrency) => new(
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
        input.Notes,
        input.TemplateKey,
        input.Color,
        input.CoverScene,
        input.Priority,
        input.IsFavorite,
        input.ResponsibleUserId,
        string.IsNullOrWhiteSpace(input.Currency) ? accountCurrency : input.Currency,
        detailsJson);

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
                .ToList(),
            TemplateKey: asset.TemplateKey ?? Asset.DefaultTemplateKey(asset.Type),
            Color: asset.Color ?? Asset.DefaultColor(asset.Type),
            CoverScene: asset.CoverScene,
            HasCover: !string.IsNullOrWhiteSpace(asset.CoverBlobName),
            Priority: asset.Priority,
            IsFavorite: asset.IsFavorite,
            ResponsibleUserId: asset.ResponsibleUserId,
            Currency: asset.Currency,
            Details: DeserializeDetails(asset.DetailsJson),
            AssetNotes: asset.AssetNotes
                .OrderByDescending(n => n.Date)
                .ThenByDescending(n => n.CreatedAt)
                .Select(n => new AssetNoteOutput(n.Id, n.UserId, n.Date, n.Text, n.CreatedAt))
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
