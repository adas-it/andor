using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Authorizations.Application;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Application.Commands;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Movements;

/// <summary>Private file storage of the attachments (Azure Blob in production). Never exposes the container.</summary>
public interface IAttachmentStorage
{
    Task UploadAsync(string blobName, Stream content, string contentType, CancellationToken cancellationToken);

    /// <summary>Null when the blob does not exist.</summary>
    Task<Stream?> OpenReadAsync(string blobName, CancellationToken cancellationToken);

    Task DeleteAsync(string blobName, CancellationToken cancellationToken);
}

public interface IAttachmentQueries
{
    Task<FinancialMovementAttachment?> GetAsync(AccountId accountId, Guid attachmentId, CancellationToken cancellationToken);

    /// <summary>Bytes used by all the accounts of a billing owner (the <c>attachments.storage.mb</c> quota is theirs).</summary>
    Task<long> UsedBytesAsync(Guid billingOwnerId, CancellationToken cancellationToken);
}

public record AddMovementAttachmentCommand(
    AccountId Id,
    FinancialMovementId FinancialMovementId,
    AttachmentKind Kind,
    string FileName,
    string ContentType,
    long SizeBytes,
    string BlobName,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>
{
    public Guid AttachmentId { get; init; } = Guid.NewGuid();
    public bool Mobile { get; init; }

    /// <summary>One of <see cref="FinancialMovementOriginDetails"/>, or null for the movement screen.</summary>
    public string? OriginDetail { get; init; }
}

public record RemoveMovementAttachmentCommand(
    AccountId Id,
    FinancialMovementId FinancialMovementId,
    Guid AttachmentId,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;

public record RealizeMovementByReceiptCommand(
    AccountId Id,
    FinancialMovementId FinancialMovementId,
    string FileName,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;

/// <summary>Where an upload came from, for the history: the app and, when it was not the movement screen, the detail.</summary>
public sealed record AttachmentOrigin(bool Mobile, string? Detail = null);

public sealed record AttachmentDownload(Stream Content, string ContentType, string FileName);

public interface IMovementAttachmentsService
{
    Task<ApplicationResult<FinancialMovementOutput?>> UploadAsync(AccountId accountId, FinancialMovementId movementId, Stream content,
        string fileName, string contentType, long sizeBytes, string? kind, ApplicationUser user, AttachmentOrigin origin, CancellationToken cancellationToken);

    Task<ApplicationResult<FinancialMovementOutput?>> RemoveAsync(AccountId accountId, FinancialMovementId movementId, Guid attachmentId,
        ApplicationUser user, CancellationToken cancellationToken);

    Task<AttachmentDownload?> DownloadAsync(AccountId accountId, FinancialMovementId movementId, Guid attachmentId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Upload: type and size, the billing owner's <c>attachments.storage.mb</c>, the blob, then the actor (row + history +
/// automatic status). A refused command removes the blob it had just written.
/// </summary>
public class MovementAttachmentsService(
    IAttachmentStorage storage,
    IAttachmentQueries queries,
    IEntitlementService entitlements,
    Interfaces.IAccountQueriesRepository accounts,
    IFinancialMovementCommandsService movements) : IMovementAttachmentsService
{
    private static ApplicationResult<FinancialMovementOutput?> Fail(ErrorModel error)
        => ApplicationResult<FinancialMovementOutput?>.Failure([error]);

    public async Task<ApplicationResult<FinancialMovementOutput?>> UploadAsync(AccountId accountId, FinancialMovementId movementId,
        Stream content, string fileName, string contentType, long sizeBytes, string? kind, ApplicationUser user, AttachmentOrigin origin,
        CancellationToken cancellationToken)
    {
        if (!FinancialMovementAttachment.Accepts(contentType, sizeBytes))
        {
            return Fail(Contracts.Accounts.Responses.AccountErrors.AttachmentInvalid());
        }

        var account = await accounts.GetPartialAsync(accountId, Interfaces.AccountParts.None, cancellationToken);
        if (account is null)
        {
            return Fail(Contracts.Accounts.Responses.AccountErrors.AccountNotFound());
        }

        var limit = (await entitlements.GetForBillingOwnerAsync(account.BillingOwnerUserId, cancellationToken))
            .EnforceableLimit(EntitlementCatalog.Limits.AttachmentsStorageMb);
        if (limit is { Max: { } maxMb })
        {
            var used = await queries.UsedBytesAsync(account.BillingOwnerUserId, cancellationToken);
            if (used + sizeBytes > maxMb * 1024L * 1024L)
            {
                return Fail(Contracts.Accounts.Responses.AccountErrors.AttachmentQuota(Math.Round(used / 1048576m, 1), maxMb,
                    Math.Round(sizeBytes / 1048576m, 1)));
            }
        }

        var blobName = $"{accountId}/{movementId}/{Guid.NewGuid():N}{Path.GetExtension(fileName)}";
        await storage.UploadAsync(blobName, content, contentType, cancellationToken);

        var command = new AddMovementAttachmentCommand(accountId, movementId, FinancialMovementAttachment.ParseKind(kind), fileName,
            contentType, sizeBytes, blobName, user, cancellationToken) { Mobile = origin.Mobile, OriginDetail = origin.Detail };
        var result = await movements.RunAttachmentAsync(command);
        if (result.IsFailure)
        {
            await storage.DeleteAsync(blobName, CancellationToken.None);
        }

        return result;
    }

    public async Task<ApplicationResult<FinancialMovementOutput?>> RemoveAsync(AccountId accountId, FinancialMovementId movementId,
        Guid attachmentId, ApplicationUser user, CancellationToken cancellationToken)
    {
        var attachment = await queries.GetAsync(accountId, attachmentId, cancellationToken);
        if (attachment is null || attachment.FinancialMovementId != movementId.Value)
        {
            return Fail(Contracts.Accounts.Responses.AccountErrors.AttachmentNotFound());
        }

        var result = await movements.RunAttachmentAsync(new RemoveMovementAttachmentCommand(accountId, movementId, attachmentId, user,
            cancellationToken));
        if (result.IsSuccess)
        {
            await storage.DeleteAsync(attachment.BlobName, cancellationToken);
        }

        return result;
    }

    public async Task<AttachmentDownload?> DownloadAsync(AccountId accountId, FinancialMovementId movementId, Guid attachmentId,
        CancellationToken cancellationToken)
    {
        var attachment = await queries.GetAsync(accountId, attachmentId, cancellationToken);
        if (attachment is null || attachment.FinancialMovementId != movementId.Value)
        {
            return null;
        }

        var stream = await storage.OpenReadAsync(attachment.BlobName, cancellationToken);
        return stream is null ? null : new AttachmentDownload(stream, attachment.ContentType, attachment.FileName);
    }
}
