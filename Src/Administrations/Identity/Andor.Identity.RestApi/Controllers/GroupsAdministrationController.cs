namespace Andor.Identity.RestApi.Controllers;

using Andor.Identity.Application;
using Andor.Identity.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using static OpenIddict.Abstractions.OpenIddictConstants;

/// <summary>
/// Groups and group membership. Changing membership is an administrator operation: the policy checks the token and
/// <see cref="UserGroupService"/> re-checks, in the database, that the caller is an active administrator right now.
/// </summary>
[ApiController]
[Route("v1")]
[Authorize(Policy = AdministrationApi.Policy)]
public sealed class GroupsAdministrationController(UserGroupService groups) : ControllerBase
{
    [HttpGet("groups")]
    public async Task<ActionResult<DefaultResponse<IReadOnlyList<GroupResponse>>>> List(CancellationToken cancellationToken)
    {
        IReadOnlyList<GroupResponse> items = (await groups.ListGroupsAsync(cancellationToken))
            .Select(group => new GroupResponse(group.Name, group.Description, group.IsSystem, groups.IsAdministratorGroup(group.Name)))
            .ToArray();
        return Ok(AdministrationApi.Envelope(items));
    }

    [HttpGet("users/{id:guid}/groups")]
    public async Task<IActionResult> UserGroups(Guid id, CancellationToken cancellationToken)
    {
        var memberships = await groups.GetMembershipsAsync(id, cancellationToken);
        if (memberships is null)
            return AdministrationApi.Failure(this, AccountResult.NotFound);

        return Ok(AdministrationApi.Envelope(new UserGroupsResponse(
            id,
            memberships.Select(item => new UserGroupMembershipResponse(item.Group, item.Source, item.AddedAt)).ToArray())));
    }

    [HttpPut("users/{id:guid}/groups/{group}")]
    public async Task<IActionResult> AddToGroup(Guid id, string group, CancellationToken cancellationToken)
        => AdministrationApi.NoContentOrFailure(
            this, await groups.AddAsync(ActorId(), id, group, cancellationToken));

    [HttpDelete("users/{id:guid}/groups/{group}")]
    public async Task<IActionResult> RemoveFromGroup(Guid id, string group, CancellationToken cancellationToken)
        => AdministrationApi.NoContentOrFailure(
            this, await groups.RemoveAsync(ActorId(), id, group, cancellationToken));

    private Guid ActorId() => AdministrationApi.ActorId(User);
}
