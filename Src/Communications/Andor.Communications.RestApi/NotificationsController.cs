using System.Net.Mime;
using Andor.Authorizations.Domain;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Communications.RestApi;

/// <summary>
/// The single entry point for logical notifications: one request is resolved into one delivery
/// per enabled channel (email, push, in_app), each rendered from its own template.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Route("v{version:apiVersion}/notifications")]
[Produces(MediaTypeNames.Application.Json)]
public class NotificationsController(
    INotificationRequestService requestService,
    INotificationCommandsService commandsService,
    INotificationQueriesService queriesService,
    ICurrentUserService currentUserService) : BaseController
{
    [HttpPost]
    [Authorize(Policy = CommunicationPolicies.Send)]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<NotificationAcceptedOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RequestAsync([FromBody] RequestNotificationInput input,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.IdempotencyKey) && !string.IsNullOrWhiteSpace(idempotencyKey))
        {
            input = input with { IdempotencyKey = idempotencyKey };
        }

        var output = await requestService.RequestAsync(input, currentUserService.GetCurrentUser().UserId, cancellationToken);

        return Result(output);
    }

    [HttpGet]
    [Authorize(Policy = CommunicationPolicies.Admin)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<NotificationListOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SearchAsync([FromQuery] NotificationSearchInput input,
        CancellationToken cancellationToken)
        => Result(await queriesService.SearchAsync(input, cancellationToken));

    [HttpGet("{id:guid}")]
    [Authorize(Policy = CommunicationPolicies.Admin)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<NotificationOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAsync(Guid id, CancellationToken cancellationToken)
        => Result(await queriesService.GetAsync(id, cancellationToken));

    [HttpPost("{id:guid}/retry")]
    [Authorize(Policy = CommunicationPolicies.Admin)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<NotificationOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RetryAsync(Guid id, CancellationToken cancellationToken)
        => Result(await commandsService.RetryAsync(id, currentUserService.GetCurrentUser().UserId, cancellationToken));
}
