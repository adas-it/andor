using System.Net.Mime;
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
    ICurrentUserService currentUserService) : BaseController
{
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
