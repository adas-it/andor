using System.ComponentModel.DataAnnotations;
using Andor.Authorizations.Domain;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Andor.Users.Application;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Users.RestApi;

public sealed record ThumbSharingBody(bool PublicThumb);

public sealed record ThumbSearchBody([Required, EmailAddress, MaxLength(255)] string Email);

/// <summary>The optional public thumbnail. Signed-in users only; 204 whenever there is nothing to show.</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/users")]
public class PublicThumbController(IPublicThumbService thumbs, ICurrentUserService currentUserService) : BaseController
{
    private Guid UserId => currentUserService.GetCurrentUser().UserId;

    [HttpGet("me/avatar/sharing")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ThumbSharingBody>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSharingAsync(CancellationToken cancellationToken)
        => Result(ApplicationResult<ThumbSharingBody>.Success(Data: new ThumbSharingBody(await thumbs.IsPublicAsync(UserId, cancellationToken))));

    [HttpPut("me/avatar/sharing")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> SetSharingAsync([FromBody] ThumbSharingBody body, CancellationToken cancellationToken)
    {
        await thumbs.SetPublicAsync(UserId, body.PublicThumb, cancellationToken);
        return NoContent();
    }

    [HttpGet("{userId:guid}/avatar/thumb")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> GetAsync([FromRoute] Guid userId, CancellationToken cancellationToken)
        => Picture(await thumbs.GetAsync(userId, cancellationToken));

    /// <summary>A POST so that the e-mail does not end up in addresses and logs.</summary>
    [HttpPost("avatar/search")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SearchAsync([FromBody] ThumbSearchBody body, CancellationToken cancellationToken)
        => UserId == Guid.Empty
            ? Unauthorized()
            : Picture(await thumbs.SearchAsync(UserId, body.Email.Trim(), cancellationToken));

    private IActionResult Picture(byte[]? picture)
    {
        Response.Headers.CacheControl = "private, no-cache";
        return picture is null ? NoContent() : File(picture, "image/jpeg");
    }
}
