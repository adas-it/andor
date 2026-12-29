using System.Net.Mime;
using Andor.Authorizations.Domain;
using Andor.Communications.Application.Notifications;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Communications.RestApi;

/// <summary>Push notices on the caller's own devices.</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/push")]
[Produces(MediaTypeNames.Application.Json)]
public class PushController(IPushDeviceService push, ICurrentUserService currentUserService) : BaseController
{
    [HttpGet]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<PushSettingsOutput>), StatusCodes.Status200OK)]
    public IActionResult Get()
        => Result(ApplicationResult<PushSettingsOutput>.Success(Data: push.Settings()));

    [HttpPut("devices")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [RequestSizeLimit(8_192)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> RegisterAsync([FromBody] PushDeviceInput input, CancellationToken cancellationToken)
        => Result(await push.RegisterAsync(currentUserService.GetCurrentUser().UserId, input, cancellationToken));

    /// <summary>A POST because the address of a device does not fit in a URL.</summary>
    [HttpPost("devices/remove")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [RequestSizeLimit(8_192)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RemoveAsync([FromBody] PushDeviceRemovalInput input, CancellationToken cancellationToken)
    {
        await push.RemoveAsync(currentUserService.GetCurrentUser().UserId, input.Endpoint, cancellationToken);
        return Result(ApplicationResult<object>.Success());
    }
}
