using System.Text.Json;
using Andor.ConfigVault.Domain;
using Andor.ConfigVault.Domain.Events;
using Andor.Foundation.Infrastructure;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Andor.ConfigVault.Infrastructure;

/// <summary>
/// Vault persistence on <see cref="PrincipalContext"/>: domain events raised by the aggregates (audit) are written to
/// <c>ConfigVault.OutboxMessages</c> in the same transaction and relayed to Azure Service Bus by the OutboxDispatcher.
/// The vault's own connection string (<c>ConnectionStrings:configvault</c>) stays outside the vault.
/// </summary>
public sealed class VaultContext(DbContextOptions<VaultContext> options) : PrincipalContext(options)
{
    public const string Schema = "ConfigVault";
    public const string ConnectionStringName = "configvault";

    protected override string OutboxSchema => Schema;

    public DbSet<VaultSecret> Secrets => Set<VaultSecret>();

    public DbSet<VaultSecretVersion> Versions => Set<VaultSecretVersion>();

    public DbSet<VaultCredential> Credentials => Set<VaultCredential>();

    public DbSet<VaultState> State => Set<VaultState>();

    public DbSet<VaultSentAlert> SentAlerts => Set<VaultSentAlert>();

    public static void Configure(DbContextOptionsBuilder options, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Never enable sensitive-data logging here: parameters include ciphertext and token hashes.
        options.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", Schema));
    }

    /// <summary>Same Outbox row shape as domain events, for audits that have no aggregate change.</summary>
    public void EnqueueAudit(VaultAuditEvent auditEvent)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);

        OutboxMessages.Add(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            OccurredOn = DateTimeOffset.UtcNow,
            Type = typeof(VaultAuditEvent).AssemblyQualifiedName!,
            Content = JsonSerializer.Serialize(auditEvent),
        });
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<VaultSecret>(b =>
        {
            b.ToTable("Secrets", Schema);
            b.HasKey(s => s.Id);
            b.Property(s => s.Id).HasConversion(id => id.Value, value => VaultSecretId.Load(value)).ValueGeneratedNever();
            b.Property(s => s.Name).HasMaxLength(VaultNames.MaxNameLength).IsRequired();
            b.HasIndex(s => s.Name).IsUnique();
            b.Property(s => s.CurrentVersionId).IsConcurrencyToken();
            b.Property(s => s.UpdatedBy).HasMaxLength(256);
            b.Ignore(s => s.Events);
            b.OwnsMany(s => s.Assignments, a =>
            {
                a.ToTable("Assignments", Schema);
                a.WithOwner().HasForeignKey("SecretId");
                a.HasKey("SecretId", nameof(VaultAssignment.Service));
                a.Property(x => x.Service).HasMaxLength(VaultNames.MaxNameLength);
                a.Property(x => x.SecretName).HasMaxLength(VaultNames.MaxNameLength);
                a.Property(x => x.ConfigurationKey).HasMaxLength(VaultNames.MaxKeyLength);
                // A service never receives two secrets under the same key.
                a.HasIndex(x => new { x.Service, x.ConfigurationKey }).IsUnique();
            });
            b.Navigation(s => s.Assignments).UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<VaultSecretVersion>(b =>
        {
            b.ToTable("SecretVersions", Schema);
            b.HasKey(v => v.Id);
            b.Property(v => v.Id).ValueGeneratedNever();
            b.Property(v => v.SecretId).HasConversion(id => id.Value, value => VaultSecretId.Load(value));
            b.Property(v => v.ProtectedValue).IsRequired();
            b.Property(v => v.CreatedBy).HasMaxLength(256);
            b.HasOne<VaultSecret>().WithMany().HasForeignKey(v => v.SecretId);
        });

        modelBuilder.Entity<VaultCredential>(b =>
        {
            b.ToTable("Credentials", Schema);
            b.HasKey(c => c.Id);
            b.Property(c => c.Id).HasConversion(id => id.Value, value => VaultCredentialId.Load(value)).ValueGeneratedNever();
            b.Property(c => c.Service).HasMaxLength(VaultNames.MaxNameLength).IsRequired();
            b.Property(c => c.TokenHash).HasMaxLength(32).IsRequired();
            b.Property(c => c.IssuedBy).HasMaxLength(256);
            b.Property(c => c.Revision).IsConcurrencyToken();
            b.HasIndex(c => c.Service);
            b.Ignore(c => c.Events);
        });

        modelBuilder.Entity<VaultSentAlert>(b =>
        {
            b.ToTable("SentAlerts", Schema);
            b.HasKey(a => a.Key);
            b.Property(a => a.Key).HasMaxLength(300);
        });

        modelBuilder.Entity<VaultState>(b =>
        {
            b.ToTable("State", Schema);
            b.HasKey(s => s.Id);
            b.Property(s => s.Id).ValueGeneratedNever();
            b.Property(s => s.Revision).IsConcurrencyToken();
            b.HasData(new VaultState { Id = VaultState.SingletonId, Revision = Guid.Empty });
        });
    }
}

/// <summary>An expiry warning that was already e-mailed, so it is not sent again.</summary>
public sealed class VaultSentAlert
{
    public string Key { get; set; } = "";

    public DateTime SentAt { get; set; }
}

/// <summary>Single row holding the optimistic-concurrency revision of the management view.</summary>
public sealed class VaultState
{
    public const int SingletonId = 1;

    public int Id { get; set; }

    public Guid Revision { get; set; }
}

/// <summary>Used by <c>dotnet ef</c> only.</summary>
internal sealed class VaultContextDesignTimeFactory : IDesignTimeDbContextFactory<VaultContext>
{
    public VaultContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<VaultContext>();
        VaultContext.Configure(options, "Server=(localdb)\\MSSQLLocalDB;Database=AndorConfigVault;Trusted_Connection=True");
        return new VaultContext(options.Options);
    }
}
