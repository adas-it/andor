using Andor.Identity.Contracts;
using Andor.Identity.Domain;

namespace Andor.Identity.Application;

/// <summary>Persistence port for the external provider state and the external group mappings.</summary>
public interface IExternalGroupMappingRepository
{
    Task<IReadOnlyList<string>> AndorGroupsOfAsync(string provider, CancellationToken cancellationToken);

    Task SetEnabledAsync(string provider, bool enabled, CancellationToken cancellationToken);

    Task<IReadOnlyList<ExternalGroupMappingResponse>> ListAsync(string provider, CancellationToken cancellationToken);

    Task<ExternalGroupMapping?> FindAsync(string provider, Guid id, CancellationToken cancellationToken);

    Task<bool> ExistsAsync(string provider, string externalGroup, Guid exceptId, CancellationToken cancellationToken);

    /// <summary>Stores the mapping; <c>false</c> when the store rejects it as a duplicate.</summary>
    Task<bool> SaveAsync(ExternalGroupMapping mapping, bool isNew, CancellationToken cancellationToken);

    Task RemoveAsync(ExternalGroupMapping mapping, CancellationToken cancellationToken);
}

/// <summary>The rules for the group mappings of an external provider. Every change revokes the provider's sessions.</summary>
public sealed class ExternalGroupMappingService(
    IExternalGroupMappingRepository repository,
    AccountService accounts,
    UserGroupService groups,
    ExternalSignInService externalSignIn)
{
    public async Task<bool> MapsAdministratorGroupAsync(string provider, CancellationToken cancellationToken)
        => (await repository.AndorGroupsOfAsync(provider, cancellationToken)).Any(accounts.Options.IsAdministratorGroup);

    public async Task SetEnabledAsync(string provider, bool enabled, CancellationToken cancellationToken)
    {
        await repository.SetEnabledAsync(provider, enabled, cancellationToken);
        if (!enabled)
            await externalSignIn.RevokeSessionsAsync(provider, cancellationToken);
    }

    public Task<IReadOnlyList<ExternalGroupMappingResponse>> ListAsync(string provider, CancellationToken cancellationToken)
        => repository.ListAsync(provider, cancellationToken);

    public Task<ExternalGroupMapping?> FindAsync(string provider, Guid id, CancellationToken cancellationToken)
        => repository.FindAsync(provider, id, cancellationToken);

    public async Task<AccountResult> SaveAsync(
        ExternalGroupMapping mapping, string externalGroup, string andorGroup, int priority, bool isNew, Guid actorId,
        CancellationToken cancellationToken)
    {
        externalGroup = externalGroup.Trim();
        andorGroup = andorGroup.Trim();
        if (externalGroup.Length == 0 || andorGroup.Length == 0
            || !(await accounts.GetGroupsAsync(cancellationToken)).Contains(andorGroup, StringComparer.Ordinal))
            return AccountResult.Invalid([AccountErrors.InvalidMappingGroup]);

        // A mapping to an administrator group grants administration to whoever the provider puts in the external
        // group, so only a DB-verified administrator may create or move one (including away from an existing one).
        if ((accounts.Options.IsAdministratorGroup(andorGroup) || accounts.Options.IsAdministratorGroup(mapping.AndorGroup))
            && !await groups.IsAdministratorAsync(actorId, cancellationToken))
            return new AccountResult(AccountOutcome.Forbidden, [AccountErrors.GroupManagementForbidden]);

        if (await repository.ExistsAsync(mapping.Provider, externalGroup, mapping.Id, cancellationToken))
            return AccountResult.Conflict(AccountErrors.DuplicateMapping);

        mapping.ExternalGroup = externalGroup;
        mapping.AndorGroup = andorGroup;
        mapping.Priority = priority;
        if (!await repository.SaveAsync(mapping, isNew, cancellationToken))
            return AccountResult.Conflict(AccountErrors.DuplicateMapping);

        await externalSignIn.RevokeSessionsAsync(mapping.Provider, cancellationToken);
        return AccountResult.Ok;
    }

    public async Task<AccountResult> DeleteAsync(ExternalGroupMapping mapping, Guid actorId, CancellationToken cancellationToken)
    {
        if (accounts.Options.IsAdministratorGroup(mapping.AndorGroup) && !await groups.IsAdministratorAsync(actorId, cancellationToken))
            return new AccountResult(AccountOutcome.Forbidden, [AccountErrors.GroupManagementForbidden]);

        await repository.RemoveAsync(mapping, cancellationToken);
        await externalSignIn.RevokeSessionsAsync(mapping.Provider, cancellationToken);
        return AccountResult.Ok;
    }
}
