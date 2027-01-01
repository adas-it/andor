using System.Net.Mime;
using Andor.Assets.Application.Import;
using Andor.Assets.Contracts;
using Andor.Authentication.Jwt;
using Andor.Authorizations.Application;
using Andor.Authorizations.Domain;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Assets.RestApi;

/// <summary>"Importar arquivo" of a broker. The service checks the person's access to the account on every call.</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}/brokers/{brokerId:guid}")]
[Produces(MediaTypeNames.Application.Json)]
public sealed class BrokerImportsController(IBrokerImportService service, ICurrentUserService currentUser) : BaseController
{
    /// <summary>The empty Lemven template. <paramref name="lang"/>: pt-BR, en or es; <paramref name="format"/>: xlsx or csv.</summary>
    [HttpGet("imports/template")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Template([FromRoute] Guid accountId, [FromRoute] Guid brokerId, [FromQuery] string? lang,
        [FromQuery] string? format, CancellationToken cancellationToken)
    {
        var result = await service.TemplateAsync(accountId, brokerId, lang, format, cancellationToken);
        return result is { IsSuccess: true, Data: { } file } ? File(file.Content, file.ContentType, file.FileName) : Result(result);
    }

    /// <summary>Reads the files and returns their rows: a filled template by code, any other file with the AI. Nothing is saved.</summary>
    [HttpPost("imports/preview")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(BrokerImportLimits.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = BrokerImportLimits.MaxRequestBytes)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BrokerImportPreviewOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Preview([FromRoute] Guid accountId, [FromRoute] Guid brokerId, [FromForm] List<IFormFile> files,
        CancellationToken cancellationToken)
    {
        var read = new List<BrokerFile>(files.Count);
        foreach (var file in files)
        {
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, cancellationToken);
            read.Add(new BrokerFile(Path.GetFileName(file.FileName), file.ContentType ?? string.Empty, buffer.ToArray()));
        }

        return Result(await service.PreviewAsync(accountId, brokerId, read, cancellationToken));
    }

    /// <summary>Saves the rows the person reviewed.</summary>
    [HttpPost("imports")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BrokerImportOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Confirm([FromRoute] Guid accountId, [FromRoute] Guid brokerId, [FromBody] ConfirmBrokerImportInput input,
        CancellationToken cancellationToken)
        => Result(await service.ConfirmAsync(accountId, brokerId, input, currentUser.GetCurrentUser().UserId, cancellationToken));

    /// <summary>Removes everything that one import saved.</summary>
    [HttpDelete("imports/{importId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Undo([FromRoute] Guid accountId, [FromRoute] Guid brokerId, [FromRoute] Guid importId,
        CancellationToken cancellationToken)
        => Result(await service.UndoAsync(accountId, brokerId, importId, cancellationToken));

    [HttpDelete("activities/{activityId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteActivity([FromRoute] Guid accountId, [FromRoute] Guid brokerId, [FromRoute] Guid activityId,
        CancellationToken cancellationToken)
        => Result(await service.DeleteActivityAsync(accountId, brokerId, activityId, cancellationToken));

    /// <summary>Result of the sales, dividends, fees and cash of each year.</summary>
    [AllowMcpToken]
    [HttpGet("results")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BrokerResultsOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Results([FromRoute] Guid accountId, [FromRoute] Guid brokerId, CancellationToken cancellationToken)
        => Result(await service.ResultsAsync(accountId, brokerId, cancellationToken));
}
