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

[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/[controller]")]
[Produces(MediaTypeNames.Application.Json)]
[Consumes(MediaTypeNames.Application.Json)]
public class CommunicationsController(IRequestCommunicationService requestCommunicationService,
    IMessageQueriesService messageQueriesService,
    ICurrentUserService currentUserService) : BaseController
{
    /// <summary>
    /// Legacy route kept for existing callers: creates a notification type (formerly a "rule")
    /// with its templates. New callers should use <c>POST v1/notification-types</c>.
    /// </summary>
    [HttpPost("rules")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<RuleOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateRuleAsync([FromBody] CreateRuleInput input,
        CancellationToken cancellationToken)
    {
        var output = await requestCommunicationService.CreateRuleAsync(input,
            currentUserService.GetCurrentUser(), cancellationToken);

        return Result<RuleOutput?>(output);
    }

    /// <summary>
    /// Legacy synchronous send: delivers immediately and answers 204 on success. New callers
    /// should use <c>POST v1/notifications</c>.
    /// </summary>
    [HttpPost("notifications")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SendNotificationAsync([FromBody] SendNotificationInput input,
        CancellationToken cancellationToken)
    {
        var output = await requestCommunicationService.SendAsync(input, null, cancellationToken);

        return Result<object?>(output);
    }

    // The push "inbox": the caller's own token decides whose messages come back, so there's no
    // separate scope check here beyond the class-level [Authorize] — this is an end-user route,
    // not a service-to-service one like the two above.
    [HttpGet("messages")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<IReadOnlyList<MessageOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMessagesAsync(CancellationToken cancellationToken)
    {
        var output = await messageQueriesService.GetByRecipientAsync(
            currentUserService.GetCurrentUser().UserId, cancellationToken);

        return Result(output);
    }
}
