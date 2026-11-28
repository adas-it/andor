using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts.Entitlements;
using Andor.Accounts.Infrastructure.Context;
using Andor.Authorizations.Domain.Permissions;
using Andor.Foundation.Contracts.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Andor.Accounts.Infrastructure.Entitlements;

/// <summary>Reads and saves the role → permission matrix; every save is validated and audited (ADR-0010).</summary>
public sealed class AccountRolesService(AccountsContext context, PermissionService permissions, IMemoryCache cache,
    TimeProvider clock) : IAccountRolesService
{
    private static readonly ApplicationErrorCode InvalidRole = ApplicationErrorCode.New(16_010);
    private static readonly ApplicationErrorCode UnknownPermission = ApplicationErrorCode.New(16_011);

    public async Task<ApplicationResult<AccountRolesOutput?>> GetAsync(CancellationToken cancellationToken)
    {
        var roles = new List<AccountRoleOutput>();
        foreach (var role in AccountRoles.All)
        {
            var granted = await permissions.GetPermissionsAsync(role, cancellationToken);
            roles.Add(new AccountRoleOutput(role, AccountRoles.IsLocked(role),
                AccountPermissions.All.Select(p => p.Key).Where(granted.Contains).ToList()));
        }

        return ApplicationResult<AccountRolesOutput?>.Success(Data: new AccountRolesOutput(roles,
            AccountPermissions.All.Select(p => new PermissionDefinitionOutput(p.Key, p.Area, p.Action)).ToList()));
    }

    public async Task<ApplicationResult<AccountRolesOutput?>> UpdateAsync(string role, IReadOnlyList<string> requested,
        Guid actorId, string? actorName, CancellationToken cancellationToken)
    {
        var response = ApplicationResult<AccountRolesOutput?>.Success();
        role = (role ?? string.Empty).Trim().ToLowerInvariant();

        if (!AccountRoles.All.Contains(role) || AccountRoles.IsLocked(role))
        {
            return response.AddError(new ErrorModel(InvalidRole, "This role cannot be edited.", role));
        }

        var unknown = (requested ?? []).Where(p => !AccountPermissions.IsKnown(p)).ToList();
        if (unknown.Count > 0)
        {
            return response.AddError(new ErrorModel(UnknownPermission, "Unknown permission.", string.Join(", ", unknown)));
        }

        var target = requested!.ToHashSet(StringComparer.Ordinal);
        var current = await permissions.GetPermissionsAsync(role, cancellationToken);
        var added = target.Except(current).Order(StringComparer.Ordinal).ToList();
        var removed = current.Except(target).Order(StringComparer.Ordinal).ToList();

        if (added.Count + removed.Count > 0)
        {
            context.Set<AccountRoleChange>().Add(new AccountRoleChange
            {
                Id = Guid.NewGuid(),
                ChangedAt = clock.GetUtcNow().UtcDateTime,
                Role = role,
                ActorId = actorId,
                ActorName = actorName is { Length: > 128 } ? actorName[..128] : actorName,
                Added = string.Join(',', added),
                Removed = string.Join(',', removed),
            });

            // Same SaveChanges as the matrix change: the audit row and the change are committed together.
            await permissions.ReplaceAsync(role, target, cancellationToken);
            cache.Remove($"Accounts:Roles:{role}");
        }

        return await GetAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AccountRoleChangeOutput>> GetChangesAsync(int take, CancellationToken cancellationToken)
        => (await context.Set<AccountRoleChange>().AsNoTracking()
                .OrderByDescending(c => c.ChangedAt)
                .Take(Math.Clamp(take, 1, 200))
                .ToListAsync(cancellationToken))
            .Select(c => new AccountRoleChangeOutput(c.ChangedAt, c.Role, c.ActorId, c.ActorName,
                Split(c.Added), Split(c.Removed)))
            .ToList();

    private static IReadOnlyList<string> Split(string value) => value.Split(',', StringSplitOptions.RemoveEmptyEntries);
}
