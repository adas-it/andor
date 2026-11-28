namespace Andor.Identity.Contracts;

/// <param name="IsAdministrator">Membership grants administration (<c>Identity:Accounts:AdministratorGroups</c>).</param>
public sealed record GroupResponse(string Name, string? Description, bool IsSystem, bool IsAdministrator = false);

public sealed record UserGroupMembershipResponse(string Group, string Source, DateTime AddedAt);

public sealed record UserGroupsResponse(Guid UserId, IReadOnlyList<UserGroupMembershipResponse> Groups);
