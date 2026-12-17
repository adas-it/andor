using System.Net.Mime;
using Andor.Foundation.Api;
using Andor.Foundation.Application;
using Andor.Foundation.Contracts.Results;
using Andor.Goals.Application;
using Andor.Goals.Contracts;
using Andor.Goals.Domain;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Goals.RestApi;

[ApiController]
[ApiVersion("1.0")]
[Route("v{version:apiVersion}/account/{accountId:guid}/goals")]
[Authorize]
[Produces(MediaTypeNames.Application.Json)]
[Consumes(MediaTypeNames.Application.Json)]
public sealed class GoalsController(IGoalsService service) : BaseController
{
    [HttpGet]
    [ProducesResponseType(typeof(GoalsSummaryOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListAsync(
        [FromRoute] Guid accountId,
        [FromQuery] bool includeCompleted = true,
        CancellationToken ct = default)
        => Answer(await service.ListAsync(accountId, includeCompleted, ct));

    [HttpGet("{goalId:guid}")]
    [ProducesResponseType(typeof(GoalDetailOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetByIdAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        CancellationToken ct = default)
        => Answer(await service.GetByIdAsync(accountId, goalId, ct));

    [HttpPost]
    [ProducesResponseType(typeof(GoalOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateAsync(
        [FromRoute] Guid accountId,
        [FromBody] CreateGoalRequest request,
        CancellationToken ct = default)
        => Answer(await service.CreateAsync(request with { AccountId = accountId }, ct));

    [HttpPut("{goalId:guid}")]
    [ProducesResponseType(typeof(GoalOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        [FromBody] UpdateGoalRequest request,
        CancellationToken ct = default)
        => Answer(await service.UpdateAsync(goalId, request with { AccountId = accountId }, ct));

    [HttpPost("{goalId:guid}/complete")]
    [ProducesResponseType(typeof(GoalOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> CompleteAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        CancellationToken ct = default)
        => Answer(await service.CompleteAsync(accountId, goalId, ct));

    [HttpPost("{goalId:guid}/reopen")]
    [ProducesResponseType(typeof(GoalOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> ReopenAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        CancellationToken ct = default)
        => Answer(await service.ReopenAsync(accountId, goalId, ct));

    [HttpDelete("{goalId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        CancellationToken ct = default)
        => Answer(await service.DeleteAsync(accountId, goalId, ct));

    [HttpPost("batch")]
    [ProducesResponseType(typeof(IReadOnlyCollection<GoalBatchItemOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> BatchLookupAsync(
        [FromRoute] Guid accountId,
        [FromBody] GoalBatchLookupRequest request,
        CancellationToken ct = default)
        => Answer(await service.BatchLookupAsync(request with { AccountId = accountId }, ct));

    [HttpGet("usage")]
    [ProducesResponseType(typeof(GoalsUsageOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUsageAsync(
        [FromRoute] Guid accountId,
        CancellationToken ct = default)
        => Answer(await service.GetUsageAsync(accountId, ct));

    private IActionResult Answer<T>(ApplicationResult<T> result) where T : class?
    {
        if (result.Errors is { Count: > 0 } errors)
        {
            var body = new DefaultResponse<T> { Data = result.Data, Errors = errors.ToList() };
            if (errors.Any(e => e.Code == (int)GoalErrorCode.Forbidden))
            {
                return StatusCode(StatusCodes.Status403Forbidden, body);
            }

            if (errors.Any(e => e.Code == (int)GoalErrorCode.NotFound))
            {
                return NotFound(body);
            }
        }

        return Result(result);
    }
}
