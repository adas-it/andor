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
    public DbSet<ProjectQuote> ProjectQuotes => Set<ProjectQuote>();
    public DbSet<TripItineraryItem> TripItineraryItems => Set<TripItineraryItem>();
    public DbSet<ProjectChecklistItem> ProjectChecklistItems => Set<ProjectChecklistItem>();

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

        modelBuilder.Entity<ProjectQuote>(entity =>
        {
            entity.ToTable("ProjectQuotes");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.GoalId).IsRequired();
            entity.Property(x => x.GroupName).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Provider).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Amount).HasPrecision(18, 2).IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(3);
            entity.Property(x => x.ConvertedAmount).HasPrecision(18, 2);
            entity.Property(x => x.Url).HasMaxLength(500);
            entity.Property(x => x.Pros).HasMaxLength(500);
            entity.Property(x => x.Cons).HasMaxLength(500);
            entity.Property(x => x.BookingCode).HasMaxLength(80);
            entity.Property(x => x.MetadataJson).HasMaxLength(2000);
            entity.HasOne<Goal>().WithMany().HasForeignKey(x => x.GoalId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(x => new { x.AccountId, x.GoalId, x.GroupName });
        });

        modelBuilder.Entity<TripItineraryItem>(entity =>
        {
            entity.ToTable("TripItineraryItems");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.GoalId).IsRequired();
            entity.Property(x => x.StartTime).HasMaxLength(5);
            entity.Property(x => x.Title).HasMaxLength(160).IsRequired();
            entity.Property(x => x.LocationName).HasMaxLength(160);
            entity.Property(x => x.MapUrl).HasMaxLength(500);
            entity.Property(x => x.Notes).HasMaxLength(1000);
            entity.Property(x => x.EstimatedAmount).HasPrecision(18, 2);
            entity.Property(x => x.Currency).HasMaxLength(3);
            entity.Property(x => x.BookingCode).HasMaxLength(80);
            entity.HasOne<Goal>().WithMany().HasForeignKey(x => x.GoalId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(x => new { x.AccountId, x.GoalId, x.DayNumber, x.SortOrder });
        });

        modelBuilder.Entity<ProjectChecklistItem>(entity =>
        {
            entity.ToTable("ProjectChecklistItems");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.GoalId).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(160).IsRequired();
            entity.Property(x => x.AssigneeName).HasMaxLength(80);
            entity.HasOne<Goal>().WithMany().HasForeignKey(x => x.GoalId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(x => new { x.AccountId, x.GoalId, x.Category, x.SortOrder });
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
