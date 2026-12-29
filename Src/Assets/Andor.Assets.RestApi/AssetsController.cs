using System.Net.Mime;
using Andor.Assets.Application;
using Andor.Assets.Contracts;
using Andor.Assets.Domain;
using Andor.Authentication.Jwt;
using Andor.Foundation.Api;
using Andor.Foundation.Application;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Assets.RestApi;

[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}/assets")]
[Produces(MediaTypeNames.Application.Json)]
[Consumes(MediaTypeNames.Application.Json)]
public sealed class AssetsController(IAssetsService service) : BaseController
{
    [AllowMcpToken]
    [HttpGet]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetsListOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(
        [FromRoute] Guid accountId,
        [FromQuery] bool includeArchived = false,
        [FromQuery] int? year = null,
        CancellationToken cancellationToken = default)
        => Answer(await service.ListAsync(accountId, includeArchived, year, cancellationToken));

    [AllowMcpToken]
    [HttpGet("{assetId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetById(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        [FromQuery] int? year = null,
        CancellationToken cancellationToken = default)
        => Answer(await service.GetByIdAsync(accountId, assetId, year, cancellationToken));

    [AllowMcpToken(Changes = true)]
    [HttpPost]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Create(
        [FromRoute] Guid accountId,
        [FromBody] AssetInput input,
        CancellationToken cancellationToken = default)
        => Answer(await service.CreateAsync(accountId, input, cancellationToken));

    [HttpPut("{assetId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        [FromBody] AssetInput input,
        CancellationToken cancellationToken = default)
        => Answer(await service.UpdateAsync(accountId, assetId, input, cancellationToken));

    [AllowMcpToken(Changes = true)]
    [HttpPost("{assetId:guid}/valuations")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RecordValuation(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        [FromBody] AssetValuationInput input,
        CancellationToken cancellationToken = default)
        => Answer(await service.RecordValuationAsync(accountId, assetId, input, cancellationToken));

    [HttpPost("{assetId:guid}/archive")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Archive(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        CancellationToken cancellationToken = default)
        => Answer(await service.ArchiveAsync(accountId, assetId, cancellationToken));

    [HttpPost("{assetId:guid}/unarchive")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Unarchive(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        CancellationToken cancellationToken = default)
        => Answer(await service.UnarchiveAsync(accountId, assetId, cancellationToken));

    [HttpDelete("{assetId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Delete(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        CancellationToken cancellationToken = default)
        => Answer(await service.DeleteAsync(accountId, assetId, cancellationToken, ResolveUserId()));

    [HttpPatch("{assetId:guid}/appearance")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateAppearance(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        [FromBody] AssetAppearanceInput input,
        CancellationToken cancellationToken = default)
        => Answer(await service.UpdateAppearanceAsync(accountId, assetId, input, cancellationToken));

    [HttpPut("{assetId:guid}/cover")]
    [MapToApiVersion("1.0")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(AssetCoverRules.MaxSizeBytes + 64 * 1024)]
    [ProducesResponseType(typeof(DefaultResponse<AssetOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UploadCover(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        IFormFile file,
        CancellationToken cancellationToken = default)
    {
        await using var stream = file.OpenReadStream();
        return Answer(await service.UploadCoverAsync(accountId, assetId, stream, file.ContentType, file.Length, cancellationToken));
    }

    [HttpGet("{assetId:guid}/cover")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DownloadCover(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        CancellationToken cancellationToken = default)
    {
        var download = await service.DownloadCoverAsync(accountId, assetId, cancellationToken);
        return download is null ? NotFound() : File(download.Content, download.ContentType, download.FileName);
    }

    [HttpDelete("{assetId:guid}/cover")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteCover(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        CancellationToken cancellationToken = default)
        => Answer(await service.DeleteCoverAsync(accountId, assetId, cancellationToken));

    [HttpPost("{assetId:guid}/notes")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetNoteOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AddNote(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        [FromBody] AssetNoteInput input,
        CancellationToken cancellationToken = default)
        => Answer(await service.AddNoteAsync(accountId, assetId, ResolveUserId(), input, cancellationToken));

    [HttpDelete("{assetId:guid}/notes/{noteId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteNote(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        [FromRoute] Guid noteId,
        CancellationToken cancellationToken = default)
        => Answer(await service.DeleteNoteAsync(accountId, assetId, noteId, cancellationToken));

    private Guid ResolveUserId()
    {
        var sub = User?.FindFirst("sub")?.Value ?? User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(sub, out var parsed) ? parsed : Guid.Empty;
    }

    [AllowMcpToken]
    [HttpPost("batch")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<List<AssetBatchItemOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Batch(
        [FromRoute] Guid accountId,
        [FromBody] AssetsBatchInput input,
        CancellationToken cancellationToken = default)
        => Answer(await service.GetBatchAsync(accountId, input, cancellationToken));

    [HttpGet("usage")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetsUsageOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Usage(
        [FromRoute] Guid accountId,
        CancellationToken cancellationToken = default)
        => Answer(await service.GetUsageAsync(accountId, cancellationToken));

    [HttpPost("{assetId:guid}/attachments")]
    [MapToApiVersion("1.0")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(AssetAttachment.MaxSizeBytes + 64 * 1024)]
    [ProducesResponseType(typeof(DefaultResponse<AssetAttachmentOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UploadAttachment(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        IFormFile file,
        [FromForm] int kind = (int)AssetAttachmentKind.Other,
        [FromForm] int? kindVersion = null,
        CancellationToken cancellationToken = default)
    {
        await using var stream = file.OpenReadStream();
        var sub = User.FindFirst("sub")?.Value ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        var userId = Guid.TryParse(sub, out var parsed) ? parsed : Guid.Empty;
        return Answer(await service.UploadAttachmentAsync(
            accountId, assetId, stream, file.FileName, file.ContentType, file.Length, kind, userId, cancellationToken, kindVersion));
    }

    [HttpGet("{assetId:guid}/attachments/{attachmentId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DownloadAttachment(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        [FromRoute] Guid attachmentId,
        CancellationToken cancellationToken = default)
    {
        var download = await service.DownloadAttachmentAsync(accountId, assetId, attachmentId, cancellationToken);
        return download is null ? NotFound() : File(download.Content, download.ContentType, download.FileName);
    }

    [HttpDelete("{assetId:guid}/attachments/{attachmentId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteAttachment(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        [FromRoute] Guid attachmentId,
        CancellationToken cancellationToken = default)
        => Answer(await service.DeleteAttachmentAsync(accountId, assetId, attachmentId, cancellationToken));

    [HttpPost("{assetId:guid}/attachments/{attachmentId:guid}/extract")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetDocumentExtractionOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ExtractAttachment(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        [FromRoute] Guid attachmentId,
        CancellationToken cancellationToken = default)
        => Answer(await service.ExtractAttachmentAsync(accountId, assetId, attachmentId, cancellationToken));

    private IActionResult Answer<T>(ApplicationResult<T> result) where T : class?
    {
        if (result.Errors is { Count: > 0 } errors)
        {
            var body = new DefaultResponse<T> { Data = result.Data, Errors = errors.ToList() };
            if (errors.Any(e => e.Code == (int)AssetErrorCode.Forbidden))
            {
                return StatusCode(StatusCodes.Status403Forbidden, body);
            }

            if (errors.Any(e => e.Code == (int)AssetErrorCode.AssetNotFound || e.Code == (int)AssetErrorCode.AttachmentNotFound))
            {
                return NotFound(body);
            }
        }

        return Result(result);
    }
}
