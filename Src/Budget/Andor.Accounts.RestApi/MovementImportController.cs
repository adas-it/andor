using Andor.Accounts.Application.Import;
using Andor.Accounts.Contracts.FinancialMovements.Import;
using Andor.Accounts.Domain.Accounts.ValueObjects;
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

/// <summary>"Importar movimentos": template of the account, preview (nothing saved) and the all-or-nothing import.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("v{version:apiVersion}/account/{accountId:guid}/financial-movement/import")]
public class MovementImportController(IMovementImportService imports, ICurrentUserService currentUserService) : BaseController
{
    /// <summary><c>format</c>: xlsx (default) | csv. <c>lang</c>: pt-BR | en | es; absent → Accept-Language, then pt-BR.</summary>
    [HttpGet("template")]
    [Authorize(Policy = AccountOperations.TransactionsCreate)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Template([FromRoute] Guid accountId, [FromQuery] string? format, [FromQuery] string? lang,
        CancellationToken cancellationToken)
    {
        var result = await imports.TemplateAsync(AccountId.Load(accountId), lang ?? Request.Headers.AcceptLanguage.ToString(), format,
            cancellationToken);
        return result.Data is { } file ? File(file.Content, file.ContentType, file.FileName) : Result(result);
    }

    [HttpPost("preview")]
    [Authorize(Policy = AccountOperations.TransactionsCreate)]
    [MapToApiVersion("1.0")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ISpreadsheetReader.MaxSizeBytes + 256 * 1024)]
    [ProducesResponseType(typeof(DefaultResponse<ImportPreviewOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Preview([FromRoute] Guid accountId, IFormFile file, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);
        return Result(await imports.PreviewAsync(AccountId.Load(accountId), buffer.ToArray(), file.FileName, cancellationToken));
    }

    /// <summary>
    /// "Importar de PDF" in the list: a bank/card statement (PDF or image) read by the AI into the same preview as a
    /// spreadsheet (<c>Source = statement</c>). Counts one AI import; nothing is saved.
    /// </summary>
    [HttpPost("statement-preview")]
    [Authorize(Policy = AccountOperations.TransactionsCreate)]
    [MapToApiVersion("1.0")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(Andor.Accounts.Application.Ai.AiDraftService.MaxSizeBytes + 64 * 1024)]
    [ProducesResponseType(typeof(DefaultResponse<ImportPreviewOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> StatementPreview([FromRoute] Guid accountId, IFormFile file, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);
        var document = new Andor.Accounts.Application.Ai.DocumentFile(buffer.ToArray(), file.ContentType ?? string.Empty, file.FileName);
        return Result(await imports.PreviewStatementAsync(AccountId.Load(accountId), document, currentUserService.GetCurrentUser(),
            cancellationToken));
    }

    [HttpPost]
    [Authorize(Policy = AccountOperations.TransactionsCreate)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ImportResultOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<ImportResultOutput>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Import([FromRoute] Guid accountId, [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromBody] ImportMovementsInput input, CancellationToken cancellationToken)
        => Result(await imports.ImportAsync(AccountId.Load(accountId), idempotencyKey, input, currentUserService.GetCurrentUser(),
            cancellationToken));
}
