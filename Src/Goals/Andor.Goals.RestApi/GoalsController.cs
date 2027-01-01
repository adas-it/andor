using System.Net.Mime;
using Andor.Authentication.Jwt;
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
    [AllowMcpToken]
    [HttpGet]
    [ProducesResponseType(typeof(GoalsSummaryOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListAsync(
        [FromRoute] Guid accountId,
        [FromQuery] bool includeCompleted = true,
        CancellationToken ct = default)
        => Answer(await service.ListAsync(accountId, includeCompleted, ct));

    [AllowMcpToken]
    [HttpGet("{goalId:guid}")]
    [ProducesResponseType(typeof(GoalDetailOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetByIdAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        CancellationToken ct = default)
        => Answer(await service.GetByIdAsync(accountId, goalId, ct));

    [AllowMcpToken(Changes = true)]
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

    [HttpPatch("{goalId:guid}/appearance")]
    [ProducesResponseType(typeof(GoalOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateAppearanceAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        [FromBody] UpdateGoalAppearanceRequest request,
        CancellationToken ct = default)
        => Answer(await service.UpdateAppearanceAsync(accountId, goalId, request, ct));

    [HttpPut("{goalId:guid}/cover")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(3 * 1024 * 1024)]
    [ProducesResponseType(typeof(GoalOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> UploadCoverAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        IFormFile? file,
        CancellationToken ct = default)
    {
        if (file is null || file.Length <= 0)
        {
            return BadRequest(new DefaultResponse<GoalOutput>
            {
                Errors = [new ErrorModel((int)GoalErrorCode.InvalidCover, "Cover file is required.", "file")]
            });
        }

        await using var stream = file.OpenReadStream();
        return Answer(await service.UploadCoverAsync(accountId, goalId, stream, file.ContentType ?? string.Empty, file.Length, ct));
    }

    [HttpGet("{goalId:guid}/cover")]
    public async Task<IActionResult> GetCoverAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        CancellationToken ct = default)
    {
        var result = await service.GetCoverAsync(accountId, goalId, ct);
        if (result.Errors is { Count: > 0 } || result.Data is null)
        {
            return Answer(result);
        }

        return File(result.Data.Content, result.Data.ContentType, result.Data.FileName);
    }

    [HttpDelete("{goalId:guid}/cover")]
    [ProducesResponseType(typeof(GoalOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteCoverAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        CancellationToken ct = default)
        => Answer(await service.DeleteCoverAsync(accountId, goalId, ct));

    [HttpPost("{goalId:guid}/notes")]
    [ProducesResponseType(typeof(GoalNoteOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> AddNoteAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        [FromBody] CreateGoalNoteRequest request,
        CancellationToken ct = default)
        => Answer(await service.AddNoteAsync(accountId, goalId, GetCurrentUserId(), request, ct));

    [HttpDelete("{goalId:guid}/notes/{noteId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteNoteAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        [FromRoute] Guid noteId,
        CancellationToken ct = default)
        => Answer(await service.DeleteNoteAsync(accountId, goalId, noteId, ct));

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
    {
        var userId = GetCurrentUserId();
        return Answer(await service.DeleteAsync(accountId, goalId, ct, userId == Guid.Empty ? null : userId));
    }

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

    [HttpGet("{goalId:guid}/workspace")]
    [ProducesResponseType(typeof(ProjectWorkspaceOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetWorkspaceAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        CancellationToken ct = default)
        => Answer(await service.GetWorkspaceAsync(accountId, goalId, ct));

    [HttpPost("{goalId:guid}/quotes")]
    [ProducesResponseType(typeof(ProjectQuoteOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> AddQuoteAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        [FromBody] UpsertProjectQuoteRequest request,
        CancellationToken ct = default)
        => Answer(await service.AddQuoteAsync(accountId, goalId, request, ct));

    [HttpPut("{goalId:guid}/quotes/{quoteId:guid}")]
    [ProducesResponseType(typeof(ProjectQuoteOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateQuoteAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        [FromRoute] Guid quoteId,
        [FromBody] UpsertProjectQuoteRequest request,
        CancellationToken ct = default)
        => Answer(await service.UpdateQuoteAsync(accountId, goalId, quoteId, request, ct));

    [HttpPost("{goalId:guid}/quotes/{quoteId:guid}/select")]
    [ProducesResponseType(typeof(ProjectQuoteOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> SelectQuoteAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        [FromRoute] Guid quoteId,
        [FromBody] SelectProjectQuoteRequest? request = null,
        CancellationToken ct = default)
        => Answer(await service.SelectQuoteAsync(accountId, goalId, quoteId, request, ct));

    [HttpDelete("{goalId:guid}/quotes/{quoteId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteQuoteAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        [FromRoute] Guid quoteId,
        CancellationToken ct = default)
        => Answer(await service.DeleteQuoteAsync(accountId, goalId, quoteId, ct));

    [HttpPost("{goalId:guid}/itinerary")]
    [ProducesResponseType(typeof(TripItineraryItemOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> AddItineraryItemAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        [FromBody] UpsertTripItineraryItemRequest request,
        CancellationToken ct = default)
        => Answer(await service.AddItineraryItemAsync(accountId, goalId, request, ct));

    [HttpPut("{goalId:guid}/itinerary/{itemId:guid}")]
    [ProducesResponseType(typeof(TripItineraryItemOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateItineraryItemAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        [FromRoute] Guid itemId,
        [FromBody] UpsertTripItineraryItemRequest request,
        CancellationToken ct = default)
        => Answer(await service.UpdateItineraryItemAsync(accountId, goalId, itemId, request, ct));

    [HttpDelete("{goalId:guid}/itinerary/{itemId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteItineraryItemAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        [FromRoute] Guid itemId,
        CancellationToken ct = default)
        => Answer(await service.DeleteItineraryItemAsync(accountId, goalId, itemId, ct));

    [HttpPost("{goalId:guid}/checklist")]
    [ProducesResponseType(typeof(ProjectChecklistItemOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> AddChecklistItemAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        [FromBody] UpsertProjectChecklistItemRequest request,
        CancellationToken ct = default)
        => Answer(await service.AddChecklistItemAsync(accountId, goalId, request, ct));

    [HttpPut("{goalId:guid}/checklist/{itemId:guid}")]
    [ProducesResponseType(typeof(ProjectChecklistItemOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateChecklistItemAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        [FromRoute] Guid itemId,
        [FromBody] UpsertProjectChecklistItemRequest request,
        CancellationToken ct = default)
        => Answer(await service.UpdateChecklistItemAsync(accountId, goalId, itemId, request, ct));

    [HttpPatch("{goalId:guid}/checklist/{itemId:guid}/toggle")]
    [ProducesResponseType(typeof(ProjectChecklistItemOutput), StatusCodes.Status200OK)]
    public async Task<IActionResult> ToggleChecklistItemAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        [FromRoute] Guid itemId,
        [FromBody] ToggleProjectChecklistItemRequest request,
        CancellationToken ct = default)
        => Answer(await service.ToggleChecklistItemAsync(accountId, goalId, itemId, request.IsDone, ct));

    [HttpDelete("{goalId:guid}/checklist/{itemId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteChecklistItemAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        [FromRoute] Guid itemId,
        CancellationToken ct = default)
        => Answer(await service.DeleteChecklistItemAsync(accountId, goalId, itemId, ct));

    private IActionResult Answer<T>(ApplicationResult<T> result) where T : class?
    {
        if (result.Errors is { Count: > 0 } errors)
        {
            var body = new DefaultResponse<T> { Data = result.Data, Errors = errors.ToList() };
            if (errors.Any(e => e.Code == (int)GoalErrorCode.Forbidden))
            {
                return StatusCode(StatusCodes.Status403Forbidden, body);
            }

            if (errors.Any(e => e.Code == (int)GoalErrorCode.NotFound
                || e.Code == (int)GoalErrorCode.NoteNotFound
                || e.Code == (int)GoalErrorCode.CoverNotFound
                || e.Code == (int)GoalErrorCode.QuoteNotFound
                || e.Code == (int)GoalErrorCode.ItineraryItemNotFound
                || e.Code == (int)GoalErrorCode.ChecklistItemNotFound))
            {
                return NotFound(body);
            }

            if (errors.Any(e => e.Code == (int)GoalErrorCode.ConcurrencyConflict))
            {
                return Conflict(body);
            }
        }

        return Result(result);
    }

    private Guid GetCurrentUserId()
    {
        var claim = User?.FindFirst("sub")?.Value
            ?? User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(claim, out var id) ? id : Guid.Empty;
    }
}
