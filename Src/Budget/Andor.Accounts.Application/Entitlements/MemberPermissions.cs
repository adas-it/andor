using Andor.Authorizations.Application;

namespace Andor.Accounts.Application.Entitlements;

/// <summary>
/// Role permissions checked inside a use case (a part of a response depends on a second permission, like the dashboard's
/// budget block). The endpoint policies stay the primary check.
/// </summary>
public interface IMemberPermissions
{
    Task<bool> HasAsync(Guid accountId, Guid userId, string permission, CancellationToken cancellationToken);

    /// <summary>The caller's place in the account, or null when not a member.</summary>
    Task<AccountAccess?> AccessAsync(Guid accountId, Guid userId, CancellationToken cancellationToken);
}

public sealed class MemberPermissions(IAccountAccessResolver access, IPermissionService permissions) : IMemberPermissions
{
    public async Task<bool> HasAsync(Guid accountId, Guid userId, string permission, CancellationToken cancellationToken)
        => await access.ResolveAsync(accountId, userId, cancellationToken) is { } member &&
           await permissions.HasPermissionAsync(member.Role, permission, cancellationToken);

    public Task<AccountAccess?> AccessAsync(Guid accountId, Guid userId, CancellationToken cancellationToken)
        => access.ResolveAsync(accountId, userId, cancellationToken);
}
