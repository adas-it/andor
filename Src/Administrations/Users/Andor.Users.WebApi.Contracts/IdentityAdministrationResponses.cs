namespace Andor.Users.WebApi.Contracts;

public sealed record UsersListResponse(
    IReadOnlyList<UserListItemResponse> Items,
    int TotalCount,
    int Page,
    int PageSize,
    UsersListSummaryResponse Summary,
    IReadOnlyList<UsersListGroupResponse> Groups,
    UsersListPasswordPolicyResponse PasswordPolicy);

public sealed record UserListItemResponse(
    Guid Id,
    string FullName,
    string UserName,
    string? Email,
    string Source,
    string GroupId,
    string GroupName,
    string Status,
    DateTime? LastSignIn);

public sealed record UsersListSummaryResponse(
    int Users,
    int Active,
    int MustChangePassword,
    int DisabledOrLocked);

public sealed record UsersListGroupResponse(string Id, string Name);

public sealed record UsersListPasswordPolicyResponse(int? MinimumPasswordLength, bool RequireStrongPassword);

public sealed record CreateLocalUserResponse(
    Guid Id,
    string FullName,
    string UserName,
    string Email,
    string GroupId,
    bool Enabled,
    bool MustChangePassword);

public sealed record ClientApplicationsResponse(IReadOnlyList<ClientApplicationResponse> Items);

public sealed record ClientApplicationResponse(
    string ClientId,
    string DisplayName,
    string ClientType,
    string? ApplicationType,
    IReadOnlyList<string> GrantTypes,
    IReadOnlyList<string> Scopes,
    IReadOnlyList<string> RedirectUris,
    IReadOnlyList<string> PostLogoutRedirectUris,
    string? Audience,
    bool UsesPkce);

