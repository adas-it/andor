using Andor.Identity.Domain;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Andor.Identity.Application;

/// <summary>A group with its description, as listed by the administration API.</summary>
public sealed record GroupInfo(string Name, string? Description, bool IsSystem);

/// <summary>A membership of an account, as listed by the administration API.</summary>
public sealed record MembershipInfo(string Group, string Source, DateTime AddedAt);

/// <summary>
/// Groups of the identity context: startup seed, membership queries and the administrator-only operations that
/// change membership. Authorization decisions about who may change membership are taken against the database,
/// never against the claims of the caller's (possibly stale) token.
/// </summary>
public sealed class UserGroupService(
    IIdentityDbContext db, IOptions<AccountOptions> options, TimeProvider timeProvider, AuditTrail? audit = null)
{
    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    private AccountOptions Options => options.Value;

    /// <summary>True when membership of <paramref name="group"/> grants administration.</summary>
    public bool IsAdministratorGroup(string? group) => Options.IsAdministratorGroup(group);

    /// <summary>
    /// Idempotent startup seed: creates the <c>Admin</c> and <c>Users</c> groups when missing, merges the former
    /// administrator groups into <c>Admin</c>, makes every account a member of <c>Users</c> and migrates the former
    /// single group of existing accounts into memberships.
    /// </summary>
    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var existing = await db.Groups.Select(group => group.Name).ToListAsync(cancellationToken);
        var known = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);

        void EnsureGroup(string name, string? description, bool isSystem)
        {
            if (known.Add(name))
                db.Groups.Add(new IdentityGroup { Name = name, Description = description, IsSystem = isSystem });
        }

        EnsureGroup(IdentityGroups.Admin, "Platform administrators.", isSystem: true);
        EnsureGroup(IdentityGroups.Users, "Default group of every account.", isSystem: true);
        foreach (var configured in Options.Groups.Where(name => !string.IsNullOrWhiteSpace(name)
                     && !IdentityGroups.LegacyAdministrators.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase)))
            EnsureGroup(configured.Trim(), null, isSystem: false);

        await MergeLegacyAdministratorGroupsAsync(cancellationToken);

        var pending = await db.Users
            .Include(user => user.Memberships)
            .Where(user => !user.Memberships.Any(membership => membership.Group == IdentityGroups.Users))
            .ToListAsync(cancellationToken);

        var now = UtcNow;
        foreach (var user in pending)
        {
            if (string.Equals(user.Group, IdentityGroups.LegacyUser, StringComparison.OrdinalIgnoreCase))
                user.Group = IdentityGroups.Users;

            _ = user.AddMembership(IdentityGroups.Users, UserGroupSources.System, now);

            if (!string.Equals(user.Group, IdentityGroups.Users, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(user.Group))
            {
                EnsureGroup(user.Group, "Migrated from the former single group.", isSystem: false);
                _ = user.AddMembership(user.Group, UserGroupSources.Legacy, now);
            }
        }

        try
        {
            _ = await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another instance seeded concurrently; the seed is idempotent, so the next start completes whatever is left.
        }
    }

    /// <summary>
    /// Moves every member of a former administrator group ("Administrador", "Administrador Senior") to <c>Admin</c>,
    /// points external group mappings at <c>Admin</c> and deletes the former groups. Nobody loses administration.
    /// </summary>
    private async Task MergeLegacyAdministratorGroupsAsync(CancellationToken cancellationToken)
    {
        var legacy = IdentityGroups.LegacyAdministrators.ToArray();
        var now = UtcNow;

        var users = await db.Users
            .Include(user => user.Memberships)
            .Where(user => legacy.Contains(user.Group) || user.Memberships.Any(membership => legacy.Contains(membership.Group)))
            .ToListAsync(cancellationToken);

        foreach (var user in users)
        {
            if (legacy.Contains(user.Group, StringComparer.OrdinalIgnoreCase))
                user.Group = IdentityGroups.Admin;

            foreach (var membership in user.Memberships
                         .Where(membership => legacy.Contains(membership.Group, StringComparer.OrdinalIgnoreCase)).ToArray())
            {
                _ = user.Memberships.Remove(membership);
                _ = db.UserGroups.Remove(membership);
            }

            // Only accounts already migrated to memberships; the others get Admin from their primary group below.
            if (user.Memberships.Count > 0)
                _ = user.AddMembership(IdentityGroups.Admin, UserGroupSources.Legacy, now);
        }

        var mappings = await db.ExternalGroupMappings
            .Where(mapping => legacy.Contains(mapping.AndorGroup))
            .ToListAsync(cancellationToken);
        foreach (var mapping in mappings)
            mapping.AndorGroup = IdentityGroups.Admin;

        db.Groups.RemoveRange(await db.Groups.Where(group => legacy.Contains(group.Name)).ToListAsync(cancellationToken));
    }

    /// <summary>Every group name that exists: persisted, configured or already assigned.</summary>
    public async Task<IReadOnlyList<GroupInfo>> ListGroupsAsync(CancellationToken cancellationToken)
        => await db.Groups.AsNoTracking()
            .OrderBy(group => group.Name)
            .Select(group => new GroupInfo(group.Name, group.Description, group.IsSystem))
            .ToListAsync(cancellationToken);

    /// <summary>The groups of an account (primary group included); empty for an unknown account.</summary>
    public async Task<IReadOnlyList<string>> GetGroupNamesAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().Include(item => item.Memberships)
            .SingleOrDefaultAsync(item => item.Id == userId, cancellationToken);
        return user?.GroupNames ?? [];
    }

    /// <summary>Memberships with their source, or null when the account does not exist.</summary>
    public async Task<IReadOnlyList<MembershipInfo>?> GetMembershipsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().Include(item => item.Memberships)
            .SingleOrDefaultAsync(item => item.Id == userId, cancellationToken);
        return user?.Memberships
            .OrderBy(membership => membership.Group, StringComparer.OrdinalIgnoreCase)
            .Select(membership => new MembershipInfo(membership.Group, membership.Source, membership.AddedAt))
            .ToArray();
    }

    /// <summary>True when the account exists, is active and belongs to an administrator group right now.</summary>
    public async Task<bool> IsAdministratorAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
            return false;

        var user = await db.Users.AsNoTracking().Include(item => item.Memberships)
            .SingleOrDefaultAsync(item => item.Id == userId, cancellationToken);
        return user is { Enabled: true } && !user.IsLockedOut(UtcNow) && Options.IsAdministrator(user);
    }

    /// <summary>Adds the account to a group. Only an administrator (checked in the database) may call it; nobody changes their own groups.</summary>
    public async Task<AccountResult> AddAsync(Guid actorId, Guid userId, string group, CancellationToken cancellationToken)
    {
        var result = await AddCoreAsync(actorId, userId, group, cancellationToken);
        await AuditAsync(AuditActions.GroupMemberAdded, actorId, userId, group, result, cancellationToken);
        return result;
    }

    private async Task<AccountResult> AddCoreAsync(Guid actorId, Guid userId, string group, CancellationToken cancellationToken)
    {
        var guard = await GuardAsync(actorId, userId, cancellationToken);
        if (guard is not null)
            return guard;

        group = group?.Trim() ?? "";
        var known = await db.Groups.SingleOrDefaultAsync(item => item.Name == group, cancellationToken);
        if (known is null)
            return AccountResult.Invalid([AccountErrors.InvalidGroup]);

        var user = await db.Users.Include(item => item.Memberships)
            .SingleOrDefaultAsync(item => item.Id == userId, cancellationToken);
        if (user is null)
            return AccountResult.NotFound;

        if (!user.AddMembership(known.Name, UserGroupSources.Administrator, UtcNow))
            return AccountResult.Ok;

        // Ends the browser sessions so the next authorization reads the new groups.
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(cancellationToken);
        return AccountResult.Ok;
    }

    /// <summary>Removes the account from a group, never from <c>Users</c> and never leaving the platform without an active administrator.</summary>
    public async Task<AccountResult> RemoveAsync(Guid actorId, Guid userId, string group, CancellationToken cancellationToken)
    {
        var result = await RemoveCoreAsync(actorId, userId, group, cancellationToken);
        await AuditAsync(AuditActions.GroupMemberRemoved, actorId, userId, group, result, cancellationToken);
        return result;
    }

    private async Task<AccountResult> RemoveCoreAsync(Guid actorId, Guid userId, string group, CancellationToken cancellationToken)
    {
        var guard = await GuardAsync(actorId, userId, cancellationToken);
        if (guard is not null)
            return guard;

        group = group?.Trim() ?? "";
        if (string.Equals(group, IdentityGroups.Users, StringComparison.OrdinalIgnoreCase))
            return AccountResult.Conflict(AccountErrors.DefaultGroupRequired);

        var user = await db.Users.Include(item => item.Memberships)
            .SingleOrDefaultAsync(item => item.Id == userId, cancellationToken);
        if (user is null)
            return AccountResult.NotFound;

        var membership = user.Memberships.FirstOrDefault(
            item => string.Equals(item.Group, group, StringComparison.OrdinalIgnoreCase));
        if (membership is null)
            return AccountResult.Ok;

        if (user.Enabled && Options.IsAdministratorGroup(membership.Group))
        {
            // Would the account still be an administrator through another group once this membership is gone?
            var remaining = user.Memberships.Where(item => item != membership).Select(item => item.Group).ToList();
            if (!string.Equals(user.Group, membership.Group, StringComparison.OrdinalIgnoreCase))
                remaining.Add(user.Group);
            if (!remaining.Any(Options.IsAdministratorGroup)
                && !await Administrators.AnyOtherActiveAsync(db, Options, user.Id, cancellationToken))
                return AccountResult.Conflict(AccountErrors.LastActiveAdministrator);
        }

        _ = user.Memberships.Remove(membership);
        db.UserGroups.Remove(membership);
        if (string.Equals(user.Group, membership.Group, StringComparison.OrdinalIgnoreCase))
            user.Group = user.Memberships.Select(item => item.Group).FirstOrDefault(
                name => !Options.IsAdministratorGroup(name)) ?? IdentityGroups.Users;

        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(cancellationToken);
        return AccountResult.Ok;
    }

    /// <summary>Every attempt is audited, including denied ones such as a user trying to add themselves to <c>Admin</c>.</summary>
    private Task AuditAsync(
        string action, Guid actorId, Guid userId, string group, AccountResult result, CancellationToken cancellationToken)
        => audit is null
            ? Task.CompletedTask
            : audit.RecordResultAsync(
                AuditCategories.Group, action, result, actorId,
                targetType: "user", targetId: userId.ToString("D"), details: $"group={group?.Trim()}",
                cancellationToken: cancellationToken);

    private async Task<AccountResult?> GuardAsync(Guid actorId, Guid userId, CancellationToken cancellationToken)
    {
        if (!await IsAdministratorAsync(actorId, cancellationToken))
            return new AccountResult(AccountOutcome.Forbidden, [AccountErrors.GroupManagementForbidden]);

        return actorId == userId ? AccountResult.Conflict(AccountErrors.CannotChangeOwnGroups) : null;
    }
}

/// <summary>Queries shared by the services that must never leave the platform without an active administrator.</summary>
internal static class Administrators
{
    public static Task<bool> AnyOtherActiveAsync(
        IIdentityDbContext db, AccountOptions options, Guid exceptUserId, CancellationToken cancellationToken)
    {
        var groups = options.AdministratorGroups;
        return db.Users.AnyAsync(
            other => other.Id != exceptUserId
                && other.Enabled
                && (groups.Contains(other.Group) || other.Memberships.Any(membership => groups.Contains(membership.Group))),
            cancellationToken);
    }
}

/// <summary>Reads and writes the group claims of tokens and sessions.</summary>
public static class GroupClaims
{
    /// <summary>True when the principal carries any of <paramref name="groups"/> as a <c>groups</c> or role claim.</summary>
    public static bool IsInAnyGroup(ClaimsPrincipal principal, IEnumerable<string> groups)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(groups);
        var wanted = groups.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return principal.Claims
            .Where(claim => claim.Type is IdentityGroups.ClaimType or Claims.Role or ClaimTypes.Role)
            .Any(claim => wanted.Contains(claim.Value));
    }

    /// <summary>Replaces the role and <c>groups</c> claims of <paramref name="identity"/> with <paramref name="groups"/>.</summary>
    public static void Replace(ClaimsIdentity identity, IEnumerable<string> groups, params string[] destinations)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(groups);
        foreach (var claim in identity.Claims
                     .Where(claim => claim.Type is IdentityGroups.ClaimType or Claims.Role).ToArray())
            identity.RemoveClaim(claim);

        foreach (var group in groups.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var type in new[] { Claims.Role, IdentityGroups.ClaimType })
            {
                var claim = new Claim(type, group);
                if (destinations.Length > 0)
                    _ = claim.SetDestinations(destinations);
                identity.AddClaim(claim);
            }
        }
    }
}
