using Andor.Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Andor.Identity.Application;

/// <summary>Persistence port for the identity store; implemented by the Infrastructure AppDbContext.</summary>
public interface IIdentityDbContext
{
    DbSet<ApplicationUser> Users { get; }

    DbSet<ExternalProviderState> ExternalProviderStates { get; }

    DbSet<ExternalGroupMapping> ExternalGroupMappings { get; }

    DatabaseFacade Database { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
