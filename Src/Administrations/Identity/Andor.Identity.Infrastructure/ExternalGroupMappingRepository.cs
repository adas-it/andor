using Andor.Identity.Application;
using Andor.Identity.Contracts;
using Andor.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Andor.Identity.Infrastructure;

public sealed class ExternalGroupMappingRepository(AppDbContext db) : IExternalGroupMappingRepository
{
    public async Task<IReadOnlyList<string>> AndorGroupsOfAsync(string provider, CancellationToken cancellationToken)
        => await db.ExternalGroupMappings.AsNoTracking()
            .Where(mapping => mapping.Provider == provider).Select(mapping => mapping.AndorGroup).ToListAsync(cancellationToken);

    public async Task SetEnabledAsync(string provider, bool enabled, CancellationToken cancellationToken)
    {
        var state = await db.ExternalProviderStates.FindAsync([provider], cancellationToken);
        if (state is null)
        {
            state = new ExternalProviderState { Provider = provider };
            db.ExternalProviderStates.Add(state);
        }

        state.Enabled = enabled;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ExternalGroupMappingResponse>> ListAsync(string provider, CancellationToken cancellationToken)
        => await db.ExternalGroupMappings.AsNoTracking()
            .Where(mapping => mapping.Provider == provider)
            .OrderBy(mapping => mapping.Priority).ThenBy(mapping => mapping.ExternalGroup)
            .Select(mapping => new ExternalGroupMappingResponse(mapping.Id, mapping.ExternalGroup, mapping.AndorGroup, mapping.Priority))
            .ToListAsync(cancellationToken);

    public Task<ExternalGroupMapping?> FindAsync(string provider, Guid id, CancellationToken cancellationToken)
        => db.ExternalGroupMappings.SingleOrDefaultAsync(item => item.Id == id && item.Provider == provider, cancellationToken);

    public Task<bool> ExistsAsync(string provider, string externalGroup, Guid exceptId, CancellationToken cancellationToken)
        => db.ExternalGroupMappings.AnyAsync(
            item => item.Provider == provider && item.ExternalGroup == externalGroup && item.Id != exceptId, cancellationToken);

    public async Task<bool> SaveAsync(ExternalGroupMapping mapping, bool isNew, CancellationToken cancellationToken)
    {
        if (isNew)
            db.ExternalGroupMappings.Add(mapping);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            return false;
        }
    }

    public async Task RemoveAsync(ExternalGroupMapping mapping, CancellationToken cancellationToken)
    {
        db.ExternalGroupMappings.Remove(mapping);
        await db.SaveChangesAsync(cancellationToken);
    }
}
