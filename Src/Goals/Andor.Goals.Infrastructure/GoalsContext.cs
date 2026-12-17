using Andor.Goals.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Andor.Goals.Infrastructure;

public sealed class GoalsContext(DbContextOptions<GoalsContext> options) : DbContext(options)
{
    public DbSet<Goal> Goals => Set<Goal>();
    public DbSet<GoalFunding> GoalFundings => Set<GoalFunding>();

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
            entity.Property(x => x.CreatedAt).IsRequired();
            entity.Property(x => x.UpdatedAt).IsRequired();

            entity.HasMany(x => x.FundingAssets)
                .WithOne()
                .HasForeignKey(f => f.GoalId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Navigation(x => x.FundingAssets).UsePropertyAccessMode(PropertyAccessMode.Field);

            entity.HasIndex(x => new { x.AccountId, x.CompletedAt });
        });

        modelBuilder.Entity<GoalFunding>(entity =>
        {
            entity.ToTable("GoalFundings");
            entity.HasKey(x => new { x.GoalId, x.AssetId });
            entity.HasIndex(x => x.AssetId);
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
