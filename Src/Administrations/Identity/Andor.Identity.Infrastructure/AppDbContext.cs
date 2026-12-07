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

    public DbSet<IdentityGroup> Groups => Set<IdentityGroup>();

    public DbSet<UserGroup> UserGroups => Set<UserGroup>();

    public DbSet<ExternalProviderDefinition> ExternalProviderDefinitions => Set<ExternalProviderDefinition>();

    public DbSet<ExternalProviderState> ExternalProviderStates => Set<ExternalProviderState>();

    public DbSet<ExternalGroupMapping> ExternalGroupMappings => Set<ExternalGroupMapping>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<ApplicationUser>(user =>
        {
            user.Property(u => u.FullName).HasMaxLength(256);
            user.Property(u => u.Email).HasMaxLength(254);
            user.Property(u => u.Description).HasMaxLength(1024);
            user.Property(u => u.SecurityStamp).HasMaxLength(64);
            user.Property(u => u.PasswordHash).IsRequired(false);
            user.Property(u => u.PasswordSetupTicketHash).HasMaxLength(64);
            user.Property(u => u.PasswordResetTicketHash).HasMaxLength(64);
            user.Property(u => u.MfaSecret).HasMaxLength(1024);
            user.Property(u => u.MfaPendingSecret).HasMaxLength(1024);
            user.Property(u => u.ExternalProvider).HasMaxLength(64);
            user.Property(u => u.ExternalKey).HasMaxLength(64);
            user.HasIndex(u => u.ExternalKey).IsUnique().HasFilter("[ExternalKey] IS NOT NULL");
        });

        modelBuilder.Entity<IdentityGroup>(group =>
        {
            group.HasKey(g => g.Name);
            group.Property(g => g.Name).HasMaxLength(128);
            group.Property(g => g.Description).HasMaxLength(512);
        });

        modelBuilder.Entity<UserGroup>(membership =>
        {
            membership.HasKey(m => new { m.UserId, m.Group });
            membership.Property(m => m.Group).HasMaxLength(128);
            membership.Property(m => m.Source).HasMaxLength(128);
            membership.HasIndex(m => m.Group);
            membership.HasOne<ApplicationUser>()
                .WithMany(u => u.Memberships)
                .HasForeignKey(m => m.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ExternalProviderDefinition>(provider =>
        {
            provider.HasKey(p => p.Key);
            provider.Property(p => p.Key).HasMaxLength(64);
            provider.Property(p => p.Name).IsRequired().HasMaxLength(128);
            provider.Property(p => p.Authority).IsRequired().HasMaxLength(512);
            provider.Property(p => p.ClientId).IsRequired().HasMaxLength(256);
            provider.Property(p => p.ProtectedClientSecret).IsRequired().HasMaxLength(2048);
            provider.Property(p => p.GroupClaim).IsRequired().HasMaxLength(64);
        });

        modelBuilder.Entity<ExternalProviderState>(state =>
        {
            state.HasKey(s => s.Provider);
            state.Property(s => s.Provider).HasMaxLength(64);
        });

        modelBuilder.Entity<ExternalGroupMapping>(mapping =>
        {
            mapping.Property(m => m.Provider).HasMaxLength(64);
            mapping.Property(m => m.ExternalGroup).HasMaxLength(256);
            mapping.Property(m => m.AndorGroup).HasMaxLength(128);
            mapping.HasIndex(m => new { m.Provider, m.ExternalGroup }).IsUnique();
        });

        modelBuilder.Entity<AuditEntry>(entry =>
        {
            entry.HasKey(e => e.Id);
            entry.Property(e => e.Category).IsRequired().HasMaxLength(64);
            entry.Property(e => e.Action).IsRequired().HasMaxLength(64);
            entry.Property(e => e.Outcome).IsRequired().HasMaxLength(16);
            entry.Property(e => e.ActorName).HasMaxLength(256);
            entry.Property(e => e.TargetType).HasMaxLength(64);
            entry.Property(e => e.TargetId).HasMaxLength(128);
            entry.Property(e => e.TargetName).HasMaxLength(256);
            entry.Property(e => e.Details).HasMaxLength(512);
            entry.HasIndex(e => e.OccurredAt);
            entry.HasIndex(e => new { e.Category, e.OccurredAt });
        });

        modelBuilder.UseOpenIddict();
    }
}
