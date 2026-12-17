using System.Net.Mime;
using Andor.Assets.Application;
using Andor.Assets.Contracts;
using Andor.Assets.Domain;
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
    [HttpGet]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetsListOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(
        [FromRoute] Guid accountId,
        [FromQuery] bool includeArchived = false,
        [FromQuery] int? year = null,
        CancellationToken cancellationToken = default)
        => Answer(await service.ListAsync(accountId, includeArchived, year, cancellationToken));

    [HttpGet("{assetId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetById(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        [FromQuery] int? year = null,
        CancellationToken cancellationToken = default)
        => Answer(await service.GetByIdAsync(accountId, assetId, year, cancellationToken));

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
        => Answer(await service.DeleteAsync(accountId, assetId, cancellationToken));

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

    private IActionResult Answer<T>(ApplicationResult<T> result) where T : class?
    {
        if (result.Errors is { Count: > 0 } errors)
        {
            var body = new DefaultResponse<T> { Data = result.Data, Errors = errors.ToList() };
            if (errors.Any(e => e.Code == (int)AssetErrorCode.Forbidden))
            {
                return StatusCode(StatusCodes.Status403Forbidden, body);
            }

            if (errors.Any(e => e.Code == (int)AssetErrorCode.AssetNotFound))
            {
                return NotFound(body);
            }
        }

        return Result(result);
    }
}
