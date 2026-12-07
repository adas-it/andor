using System.Net.Mime;
using Andor.Communications.Application.Notifications;
using Andor.Communications.Contracts.Requests;
using Microsoft.AspNetCore.RateLimiting;
using Andor.Authorizations.Domain;
using Andor.Communications.Application.Interfaces;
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
public class CommunicationsController(IMessageQueriesService messageQueriesService,
    ICurrentUserService currentUserService,
    IContactService contactService) : BaseController
{
    /// <summary>"Contact us": e-mails the team on behalf of the signed-in user.</summary>
    [HttpPost("contact")]
    [EnableRateLimiting(ContactRateLimits.Policy)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<NotificationAcceptedOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ContactAsync([FromBody] ContactInput input, CancellationToken cancellationToken)
        => Result(await contactService.SendAsync(input, currentUserService.GetCurrentUser().UserId, cancellationToken));

    // The push "inbox": the caller's own token decides whose messages come back, so there's no
    // separate scope check here beyond the class-level [Authorize].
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
