using System.Security.Claims;
using System.Net.Mime;
using Andor.Assets.Application;
using Andor.Assets.Contracts;
using Andor.Authorizations.Application;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Assets.RestApi;

[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}/brokers")]
[Produces(MediaTypeNames.Application.Json)]
public sealed class BrokersController(IBrokersService service) : BaseController
{
    [HttpGet]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<List<BrokerSummaryOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromRoute] Guid accountId, CancellationToken cancellationToken)
        => Result(await service.ListAsync(accountId, cancellationToken));

    [HttpGet("{brokerId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BrokerDetailOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromRoute] Guid accountId, [FromRoute] Guid brokerId, CancellationToken cancellationToken)
        => Result(await service.GetAsync(accountId, brokerId, ResolveUserId(), cancellationToken));

    [HttpPost("{brokerId:guid}/balance")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BrokerDetailOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateBalance(
        [FromRoute] Guid accountId,
        [FromRoute] Guid brokerId,
        [FromBody] UpdateBrokerBalanceInput input,
        CancellationToken cancellationToken)
        => Result(await service.UpdateBalanceAsync(accountId, brokerId, input, ResolveUserId(), cancellationToken));

    [HttpPost("{brokerId:guid}/transfers")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BrokerDetailOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateTransfer(
        [FromRoute] Guid accountId,
        [FromRoute] Guid brokerId,
        [FromBody] BrokerTransferInput input,
        CancellationToken cancellationToken)
        => Result(await service.CreateTransferAsync(accountId, brokerId, input, ResolveUserId(), cancellationToken));

    [HttpPut("{brokerId:guid}/transfers/{entryId:guid}")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BrokerDetailOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateTransfer(
        [FromRoute] Guid accountId,
        [FromRoute] Guid brokerId,
        [FromRoute] Guid entryId,
        [FromBody] BrokerTransferInput input,
        CancellationToken cancellationToken)
        => Result(await service.UpdateTransferAsync(accountId, brokerId, entryId, input, ResolveUserId(), cancellationToken));

    [HttpDelete("{brokerId:guid}/transfers/{entryId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BrokerDetailOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteTransfer(
        [FromRoute] Guid accountId,
        [FromRoute] Guid brokerId,
        [FromRoute] Guid entryId,
        CancellationToken cancellationToken)
        => Result(await service.DeleteTransferAsync(accountId, brokerId, entryId, ResolveUserId(), cancellationToken));

    [HttpPost("{brokerId:guid}/parts")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BrokerPartOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreatePart(
        [FromRoute] Guid accountId,
        [FromRoute] Guid brokerId,
        [FromBody] CreateBrokerPartInput input,
        CancellationToken cancellationToken)
        => Result(await service.CreatePartAsync(accountId, brokerId, input, ResolveUserId(), cancellationToken));

    [HttpPut("{brokerId:guid}/parts/{partId:guid}")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BrokerPartOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdatePart(
        [FromRoute] Guid accountId,
        [FromRoute] Guid brokerId,
        [FromRoute] Guid partId,
        [FromBody] UpdateBrokerPartInput input,
        CancellationToken cancellationToken)
        => Result(await service.UpdatePartAsync(accountId, brokerId, partId, input, ResolveUserId(), cancellationToken));

    [HttpDelete("{brokerId:guid}/parts/{partId:guid}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BrokerDetailOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeletePart(
        [FromRoute] Guid accountId,
        [FromRoute] Guid brokerId,
        [FromRoute] Guid partId,
        CancellationToken cancellationToken)
        => Result(await service.DeletePartAsync(accountId, brokerId, partId, ResolveUserId(), cancellationToken));

    [HttpPut("{brokerId:guid}/parts/values")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BrokerDetailOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdatePartValues(
        [FromRoute] Guid accountId,
        [FromRoute] Guid brokerId,
        [FromBody] UpdateBrokerPartValuesInput input,
        CancellationToken cancellationToken)
        => Result(await service.UpdatePartValuesAsync(accountId, brokerId, input, ResolveUserId(), cancellationToken));

    [HttpPut("{brokerId:guid}/parts/{partId:guid}/targets")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BrokerPartOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SavePartTargets(
        [FromRoute] Guid accountId,
        [FromRoute] Guid brokerId,
        [FromRoute] Guid partId,
        [FromBody] SaveBrokerPartTargetsInput input,
        CancellationToken cancellationToken)
        => Result(await service.SavePartTargetsAsync(accountId, brokerId, partId, input, ResolveUserId(), cancellationToken));

    [HttpPost("{brokerId:guid}/merge")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BrokerDetailOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Merge(
        [FromRoute] Guid accountId,
        [FromRoute] Guid brokerId,
        [FromBody] MergeBrokerInput input,
        CancellationToken cancellationToken)
        => Result(await service.MergeAsync(accountId, brokerId, input, ResolveUserId(), cancellationToken));

    [HttpGet("~/v{version:apiVersion}/account/{accountId:guid}/parts/by-subject")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<List<BrokerPartBySubjectOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> PartsBySubject(
        [FromRoute] Guid accountId,
        [FromQuery] int? subjectType = null,
        [FromQuery] Guid? subjectId = null,
        CancellationToken cancellationToken = default)
        => Result(await service.ListPartsBySubjectAsync(accountId, subjectType, subjectId, cancellationToken));

    private Guid ResolveUserId()
    {
        if (User is null) return Guid.Empty;
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }
}
