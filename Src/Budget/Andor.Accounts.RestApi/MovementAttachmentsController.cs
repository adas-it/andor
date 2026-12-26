using Andor.Accounts.Application.Movements;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Authorizations.Application;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Permissions;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Accounts.RestApi;

/// <summary>Invoice / receipt files of a movement (private storage; downloaded only through here).</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("v{version:apiVersion}/account/{accountId:guid}/financial-movement/{id:guid}/attachments")]
public class MovementAttachmentsController(IMovementAttachmentsService attachments, ICurrentUserService currentUserService) : BaseController
{
    [HttpPost]
    [Authorize(Policy = AccountOperations.TransactionsEdit)]
    [MapToApiVersion("1.0")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(FinancialMovementAttachment.MaxSizeBytes + 64 * 1024)]
    [ProducesResponseType(typeof(DefaultResponse<FinancialMovementOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Upload([FromRoute] Guid accountId, [FromRoute] Guid id, IFormFile file, [FromForm] string? kind,
        [FromForm] string? originDetail, CancellationToken cancellationToken)
    {
        await using var stream = file.OpenReadStream();
        // the only detail a client may state: the file was attached from Larito's chat
        var origin = new AttachmentOrigin(Request.IsFromMobile(),
            originDetail == FinancialMovementOriginDetails.LaritoChat ? FinancialMovementOriginDetails.LaritoChat : null);
        return Result(await attachments.UploadAsync(AccountId.Load(accountId), FinancialMovementId.Load(id), stream, file.FileName,
            file.ContentType, file.Length, kind, currentUserService.GetCurrentUser(), origin, cancellationToken));
    }

    [HttpGet("{attachmentId:guid}")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Download([FromRoute] Guid accountId, [FromRoute] Guid id, [FromRoute] Guid attachmentId,
        CancellationToken cancellationToken)
    {
        var download = await attachments.DownloadAsync(AccountId.Load(accountId), FinancialMovementId.Load(id), attachmentId,
            cancellationToken);
        return download is null ? NotFound() : File(download.Content, download.ContentType, download.FileName);
    }

    [HttpDelete("{attachmentId:guid}")]
    [Authorize(Policy = AccountOperations.TransactionsEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<FinancialMovementOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Remove([FromRoute] Guid accountId, [FromRoute] Guid id, [FromRoute] Guid attachmentId,
        CancellationToken cancellationToken)
        => Result(await attachments.RemoveAsync(AccountId.Load(accountId), FinancialMovementId.Load(id), attachmentId,
            currentUserService.GetCurrentUser(), cancellationToken));
}
