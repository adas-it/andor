using Andor.Authorizations.Domain;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Andor.Users.Application;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Users.RestApi;

/// <summary>The caller's own picture. There is no user id in the route: it always comes from the token.</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/users/me/avatar")]
public class AvatarController(IAvatarService avatars, ICurrentUserService currentUserService) : BaseController
{
    private Guid UserId => currentUserService.GetCurrentUser().UserId;

    /// <summary>204 when there is no picture. <c>size=thumb</c> gives the small one.</summary>
    [HttpGet]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> GetAsync([FromQuery] string? size, CancellationToken cancellationToken)
    {
        if (UserId == Guid.Empty)
        {
            return Unauthorized();
        }

        var picture = await avatars.GetAsync(UserId, size == "thumb", cancellationToken);
        Response.Headers.CacheControl = "private, no-cache";
        return picture is null ? NoContent() : File(picture, "image/jpeg");
    }

    [HttpPut]
    [MapToApiVersion("1.0")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(AvatarService.MaxBytes + (64 * 1024))]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> UploadAsync(IFormFile file, CancellationToken cancellationToken)
    {
        if (UserId == Guid.Empty)
        {
            return Unauthorized();
        }

        await using var content = file.OpenReadStream();
        return await avatars.UploadAsync(UserId, content, file.Length, cancellationToken) switch
        {
            AvatarUpload.Saved => NoContent(),
            AvatarUpload.TooLarge => StatusCode(StatusCodes.Status413PayloadTooLarge),
            AvatarUpload.NotAnImage => Result(ApplicationResult<object>.Success().AddError(Errors.Validation().ChangeInnerMessage("not_an_image"))),
            _ => StatusCode(StatusCodes.Status503ServiceUnavailable),
        };
    }

    [HttpDelete]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RemoveAsync(CancellationToken cancellationToken)
    {
        if (UserId == Guid.Empty)
        {
            return Unauthorized();
        }

        await avatars.RemoveAsync(UserId, cancellationToken);
        return NoContent();
    }
}
