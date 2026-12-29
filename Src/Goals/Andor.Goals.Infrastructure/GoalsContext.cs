using Andor.Foundation.Infrastructure;
using Andor.Foundation.Infrastructure.Encryption;
using Andor.Goals.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Andor.Goals.Infrastructure;

public sealed class GoalsContext(DbContextOptions<GoalsContext> options) : PrincipalContext(options)
{
    protected override string OutboxSchema => "GoalsOutbox";

    public DbSet<Goal> Goals => Set<Goal>();
    public DbSet<GoalFunding> GoalFundings => Set<GoalFunding>();
    public DbSet<GoalNote> GoalNotes => Set<GoalNote>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Goal>(entity =>
        {
            entity.ToTable("Goals");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Kind).IsRequired();
            entity.Property(x => x.TargetAmount).HasPrecision(18, 2).IsRequired();
            entity.Property(x => x.Notes).HasMaxLength(1000);
            entity.Property(x => x.TemplateKey).HasMaxLength(30);
            entity.Property(x => x.Color).HasMaxLength(7);
            entity.Property(x => x.CoverScene).HasDefaultValue((byte)0);
            entity.Property(x => x.CoverBlobName).HasMaxLength(300);
            entity.Property(x => x.Priority).HasDefaultValue((byte)3);
            entity.Property(x => x.IsFavorite).HasDefaultValue(false);
            entity.Property(x => x.DetailsJson)
                .HasConversion(FieldEncryption.Converter("Goals.Goals.DetailsJson"));
            entity.Property(x => x.RowVersion).IsRowVersion();
            entity.Property(x => x.CreatedAt).IsRequired();
            entity.Property(x => x.UpdatedAt).IsRequired();

            entity.HasMany(x => x.FundingAssets)
                .WithOne()
                .HasForeignKey(f => f.GoalId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Navigation(x => x.FundingAssets).UsePropertyAccessMode(PropertyAccessMode.Field);

            entity.HasMany(x => x.NotesList)
                .WithOne()
                .HasForeignKey(n => n.GoalId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Navigation(x => x.NotesList).UsePropertyAccessMode(PropertyAccessMode.Field);

            entity.HasIndex(x => new { x.AccountId, x.CompletedAt });
        });

        modelBuilder.Entity<GoalFunding>(entity =>
        {
            entity.ToTable("GoalFundings");
            entity.HasKey(x => new { x.GoalId, x.AssetId });
            entity.HasIndex(x => x.AssetId);
        });

        modelBuilder.Entity<GoalNote>(entity =>
        {
            entity.ToTable("GoalNotes");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.GoalId).IsRequired();
            entity.Property(x => x.UserId).IsRequired();
            entity.Property(x => x.Date).IsRequired();
            entity.Property(x => x.Text)
                .IsRequired()
                .HasConversion(FieldEncryption.Converter("Goals.GoalNotes.Text"));
            entity.Property(x => x.CreatedAt).IsRequired();
            entity.HasIndex(x => new { x.GoalId, x.Date });
        });
    }
}

public sealed class GoalsContextFactory : IDesignTimeDbContextFactory<GoalsContext>
{
    public GoalsContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<GoalsContext>();
        optionsBuilder.UseSqlServer("Server=localhost;Database=GoalsDesign;Trusted_Connection=True;TrustServerCertificate=True");
        return new GoalsContext(optionsBuilder.Options);
    }
}
