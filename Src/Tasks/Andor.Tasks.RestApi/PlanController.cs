using System.Net.Mime;
using System.Security.Claims;
using Andor.Authentication.Jwt;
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
[Route("v{version:apiVersion}/account/{accountId:guid}/plan")]
[Authorize]
[Produces(MediaTypeNames.Application.Json)]
[Consumes(MediaTypeNames.Application.Json)]
public sealed class PlanController(ITasksService service) : BaseController
{
    [AllowMcpToken]
    [HttpGet("summaries")]
    [ProducesResponseType(typeof(IReadOnlyList<PlanSummaryOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSummariesAsync(
        [FromRoute] Guid accountId,
        [FromQuery] int? subjectType = null,
        [FromQuery] string? ids = null,
        [FromQuery] DateOnly? today = null,
        CancellationToken ct = default)
    {
        IReadOnlyList<Guid>? parsedIds = null;
        if (!string.IsNullOrWhiteSpace(ids))
        {
            parsedIds = ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => Guid.TryParse(s, out var g) ? g : Guid.Empty)
                .Where(g => g != Guid.Empty)
                .ToList();
        }

        return Answer(await service.GetPlanSummariesAsync(accountId, subjectType, parsedIds, today, ct));
    }

    [HttpGet("calendar")]
    [ProducesResponseType(typeof(IReadOnlyList<PlanCalendarMonthOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetCalendarAsync(
        [FromRoute] Guid accountId,
        [FromQuery] int months = 12,
        [FromQuery] DateOnly? today = null,
        CancellationToken ct = default)
        => Answer(await service.GetPlanCalendarAsync(accountId, months, today, ct));

    [HttpPost("{subjectType:int}/{subjectId:guid}/reservations")]
    [ProducesResponseType(typeof(PlanSummaryOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> AddReservationAsync(
        [FromRoute] Guid accountId,
        [FromRoute] int subjectType,
        [FromRoute] Guid subjectId,
        [FromBody] CreateReservationRequest request,
        [FromQuery] DateOnly? today = null,
        CancellationToken ct = default)
        => Answer(await service.AddReservationAsync(accountId, subjectType, subjectId, request, ResolveUserId(), today, ct));

    [HttpGet("templates")]
    [ProducesResponseType(typeof(IReadOnlyList<PlanTemplateOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListTemplatesAsync(
        [FromRoute] Guid accountId,
        CancellationToken ct = default)
        => Answer(await service.ListTemplatesAsync(accountId, ct));

    [HttpPost("templates")]
    [ProducesResponseType(typeof(PlanTemplateOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateTemplateAsync(
        [FromRoute] Guid accountId,
        [FromBody] CreatePlanTemplateRequest request,
        CancellationToken ct = default)
        => Answer(await service.CreateTemplateAsync(accountId, request, ct));

    [HttpDelete("templates/{templateId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteTemplateAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid templateId,
        CancellationToken ct = default)
        => Answer(await service.DeleteTemplateAsync(accountId, templateId, ct));

    private Guid ResolveUserId()
    {
        if (User is null)
        {
            return Guid.Empty;
        }

        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }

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
