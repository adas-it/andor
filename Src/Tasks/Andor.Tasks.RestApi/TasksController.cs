using System.Net.Mime;
using Andor.Foundation.Api;
using Andor.Foundation.Application;
using Andor.Foundation.Contracts.Results;
using Andor.Tasks.Application;
using Andor.Tasks.Contracts;
using Andor.Tasks.Domain;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Tasks.RestApi;

[ApiController]
[ApiVersion("1.0")]
[Route("v{version:apiVersion}/account/{accountId:guid}/tasks")]
[Authorize]
[Produces(MediaTypeNames.Application.Json)]
[Consumes(MediaTypeNames.Application.Json)]
public sealed class TasksController(ITasksService service) : BaseController
{
    [HttpGet]
    [ProducesResponseType(typeof(TasksSummaryOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListAsync(
        [FromRoute] Guid accountId,
        [FromQuery] string? status = null,
        [FromQuery] Guid? assetId = null,
        [FromQuery] Guid? goalId = null,
        CancellationToken ct = default)
        => Answer(await service.ListAsync(accountId, status, assetId, goalId, ct));

    [HttpGet("{taskId:guid}")]
    [ProducesResponseType(typeof(PlanningTaskOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetByIdAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid taskId,
        CancellationToken ct = default)
        => Answer(await service.GetByIdAsync(accountId, taskId, ct));

    [HttpPost]
    [ProducesResponseType(typeof(PlanningTaskOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateAsync(
        [FromRoute] Guid accountId,
        [FromBody] CreateTaskRequest request,
        CancellationToken ct = default)
        => Answer(await service.CreateAsync(request with { AccountId = accountId }, ct));

    [HttpPut("{taskId:guid}")]
    [ProducesResponseType(typeof(PlanningTaskOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid taskId,
        [FromBody] UpdateTaskRequest request,
        CancellationToken ct = default)
        => Answer(await service.UpdateAsync(taskId, request with { AccountId = accountId }, ct));

    /// <summary>Links the task to an existing movement (null removes the link); the task is not completed.</summary>
    [HttpPut("{taskId:guid}/movement")]
    [ProducesResponseType(typeof(PlanningTaskOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> LinkMovementAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid taskId,
        [FromBody] LinkTaskMovementRequest request,
        CancellationToken ct = default)
        => Answer(await service.LinkMovementAsync(accountId, taskId, request.MovementId, ct));

    [HttpPost("{taskId:guid}/complete")]
    [ProducesResponseType(typeof(PlanningTaskOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> CompleteAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid taskId,
        CancellationToken ct = default)
        => Answer(await service.CompleteAsync(accountId, taskId, ct));

    [HttpPost("{taskId:guid}/reopen")]
    [ProducesResponseType(typeof(PlanningTaskOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> ReopenAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid taskId,
        CancellationToken ct = default)
        => Answer(await service.ReopenAsync(accountId, taskId, ct));

    [HttpDelete("{taskId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid taskId,
        CancellationToken ct = default)
        => Answer(await service.DeleteAsync(accountId, taskId, ct));

    [HttpGet("usage")]
    [ProducesResponseType(typeof(TasksUsageOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUsageAsync(
        [FromRoute] Guid accountId,
        CancellationToken ct = default)
        => Answer(await service.GetUsageAsync(accountId, ct));

    private IActionResult Answer<T>(ApplicationResult<T> result) where T : class?
    {
        if (result.Errors is { Count: > 0 } errors)
        {
            var body = new DefaultResponse<T> { Data = result.Data, Errors = errors.ToList() };
            if (errors.Any(e => e.Code == (int)TaskErrorCode.Forbidden))
            {
                return StatusCode(StatusCodes.Status403Forbidden, body);
            }

            if (errors.Any(e => e.Code == (int)TaskErrorCode.NotFound))
            {
                return NotFound(body);
            }
        }

        return Result(result);
    }
}
