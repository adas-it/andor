using Andor.Configurations.Domain;
using Andor.Configurations.Domain.Repositories;
using Andor.Configurations.Domain.ValueObjects;
using Andor.Configurations.Infrastructure.Context;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.EntityFrameworkCore;

namespace Andor.Configurations.Infrastructure;

public class CommandsConfigurationRepository(ConfigurationContext context) : ICommandsConfigurationRepository
{
    protected readonly DbSet<Configuration> DbSet = context.Set<Configuration>();

    public Task<Configuration?> GetByIdAsync(ConfigurationId id, CancellationToken cancellationToken)
    {
        var entity = DbSet.FirstOrDefault(x => x.Id == id);

        return Task.FromResult<Configuration?>(entity);
    }

    public async Task PersistAsync(Configuration entity, CancellationToken cancellationToken)
    {
        context.Upsert<Configuration, ConfigurationId>(entity);

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<List<Configuration>> GetByNameAndStatesAsync(Name name, ConfigurationState[] states,
        CancellationToken cancellationToken)
    {
        var normalized = name.Value.ToLowerInvariant().Trim();

        var sameName = await DbSet
            .AsNoTracking()
            .Where(x => !x.IsDeleted && x.Name == (Name)normalized)
            .ToListAsync(cancellationToken);

        return states.Length == 0
            ? sameName
            : sameName.Where(x => states.Contains(x.State)).ToList();
    }
}
