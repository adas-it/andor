using Andor.Identity.Application;
using Andor.Identity.Domain;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Andor.Identity.Infrastructure;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IIdentityDbContext, IDataProtectionKeyContext
{
    public DbSet<ApplicationUser> Users => Set<ApplicationUser>();

    /// <summary>Shared key ring: protects the TOTP secrets and the sign-in cookies across restarts and replicas.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<ExternalProviderState> ExternalProviderStates => Set<ExternalProviderState>();

    public DbSet<ExternalGroupMapping> ExternalGroupMappings => Set<ExternalGroupMapping>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(user =>
        {
            user.Property(u => u.FullName).HasMaxLength(256);
            user.Property(u => u.Email).HasMaxLength(254);
            user.Property(u => u.Description).HasMaxLength(1024);
            user.Property(u => u.SecurityStamp).HasMaxLength(64);
            user.Property(u => u.MfaSecret).HasMaxLength(1024);
            user.Property(u => u.MfaPendingSecret).HasMaxLength(1024);
            user.Property(u => u.ExternalProvider).HasMaxLength(64);
            user.Property(u => u.ExternalKey).HasMaxLength(64);
            user.HasIndex(u => u.ExternalKey).IsUnique().HasFilter("[ExternalKey] IS NOT NULL");
        });

        builder.Entity<ExternalProviderState>(state =>
        {
            state.HasKey(s => s.Provider);
            state.Property(s => s.Provider).HasMaxLength(64);
        });

        builder.Entity<ExternalGroupMapping>(mapping =>
        {
            mapping.Property(m => m.Provider).HasMaxLength(64);
            mapping.Property(m => m.ExternalGroup).HasMaxLength(256);
            mapping.Property(m => m.AndorGroup).HasMaxLength(128);
            mapping.HasIndex(m => new { m.Provider, m.ExternalGroup }).IsUnique();
        });

        builder.UseOpenIddict();
    }
}
