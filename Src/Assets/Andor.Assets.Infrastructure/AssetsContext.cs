using Andor.Assets.Domain;
using Andor.Foundation.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Andor.Assets.Infrastructure;

public sealed class AssetsContextFactory : IDesignTimeDbContextFactory<AssetsContext>
{
    public AssetsContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<AssetsContext>();
        optionsBuilder.UseSqlServer("Server=.;Database=andor_assets;Trusted_Connection=True;");
        return new AssetsContext(optionsBuilder.Options);
    }
}

public sealed class AssetsContext(DbContextOptions<AssetsContext> options) : PrincipalContext(options)
{
    protected override string OutboxSchema => "AssetsOutbox";

    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<AssetValuation> AssetValuations => Set<AssetValuation>();
    public DbSet<AssetAttachment> AssetAttachments => Set<AssetAttachment>();
    public DbSet<AssetNote> AssetNotes => Set<AssetNote>();
    public DbSet<BrokerEntry> BrokerEntries => Set<BrokerEntry>();
    public DbSet<BrokerPart> BrokerParts => Set<BrokerPart>();
    public DbSet<BrokerPartTarget> BrokerPartTargets => Set<BrokerPartTarget>();
    public DbSet<Holding> Holdings => Set<Holding>();
    public DbSet<HoldingTrade> HoldingTrades => Set<HoldingTrade>();
    public DbSet<BrokerActivity> BrokerActivities => Set<BrokerActivity>();
    public DbSet<BrokerImport> BrokerImports => Set<BrokerImport>();
    public DbSet<Security> Securities => Set<Security>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Asset>(entity =>
        {
            entity.ToTable("Assets", "Assets");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Subtype).HasMaxLength(80);
            entity.Property(x => x.Institution).HasMaxLength(120);
            entity.Property(x => x.Notes).HasMaxLength(2000);
            entity.Property(x => x.CurrentValue).HasPrecision(18, 2);
            entity.Property(x => x.MonthlyReturnRate).HasPrecision(8, 4);
            entity.Property(x => x.PurchaseValue).HasPrecision(18, 2);
            entity.Property(x => x.DebtBalance).HasPrecision(18, 2);
            entity.Property(x => x.DebtMonthlyPayment).HasPrecision(18, 2);
            entity.Property(x => x.TemplateKey).HasMaxLength(30);
            entity.Property(x => x.Color).HasMaxLength(7);
            entity.Property(x => x.CoverScene).HasDefaultValue((byte)0);
            entity.Property(x => x.CoverBlobName).HasMaxLength(300);
            entity.Property(x => x.Priority).HasDefaultValue((byte)3);
            entity.Property(x => x.IsFavorite).HasDefaultValue(false);
            entity.Property(x => x.Currency).HasMaxLength(3);
            entity.Property(x => x.BrokerCountry).HasMaxLength(2);
            entity.Property(x => x.DetailsJson)
                .HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Assets.Assets.DetailsJson"));
            entity.Property(x => x.RowVersion).IsRowVersion();

            entity.HasIndex(x => new { x.AccountId, x.Archived });
            entity.HasMany(x => x.Valuations)
                .WithOne()
                .HasForeignKey(v => v.AssetId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(x => x.Valuations).UsePropertyAccessMode(PropertyAccessMode.Field);

            entity.HasMany(x => x.Attachments)
                .WithOne()
                .HasForeignKey(a => a.AssetId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(x => x.Attachments).UsePropertyAccessMode(PropertyAccessMode.Field);

            entity.HasMany(x => x.AssetNotes)
                .WithOne()
                .HasForeignKey(n => n.AssetId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(x => x.AssetNotes).HasField("_notes").UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<AssetNote>(entity =>
        {
            entity.ToTable("AssetNotes", "Assets");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.AssetId).IsRequired();
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.UserId).IsRequired();
            entity.Property(x => x.Text)
                .IsRequired()
                .HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Assets.AssetNotes.Text"));
            entity.HasIndex(x => new { x.AccountId, x.AssetId, x.Date });
        });

        modelBuilder.Entity<AssetValuation>(entity =>
        {
            entity.ToTable("AssetValuations", "Assets");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.AssetId).IsRequired();
            entity.Property(x => x.Value).HasPrecision(18, 2);
            entity.HasIndex(x => new { x.AssetId, x.Date });
        });

        modelBuilder.Entity<AssetAttachment>(entity =>
        {
            entity.ToTable("AssetAttachments", "Assets");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.AssetId).IsRequired();
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.FileName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.ContentType).HasMaxLength(100).IsRequired();
            entity.Property(x => x.BlobName).HasMaxLength(300).IsRequired();
            entity.HasIndex(x => new { x.AccountId, x.AssetId });
        });

        modelBuilder.Entity<BrokerEntry>(entity =>
        {
            entity.ToTable("BrokerEntries", "Assets");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.BrokerId).IsRequired();
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.Property(x => x.Note).HasMaxLength(300);
            entity.HasIndex(x => new { x.AccountId, x.BrokerId, x.Date });
            entity.HasIndex(x => x.MovementId);
            entity.HasOne<Asset>()
                .WithMany()
                .HasForeignKey(x => x.BrokerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BrokerPart>(entity =>
        {
            entity.ToTable("BrokerParts", "Assets");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.BrokerId).IsRequired();
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Color).HasMaxLength(7);
            entity.Property(x => x.Value).HasPrecision(18, 2);
            entity.HasIndex(x => new { x.AccountId, x.BrokerId });
            entity.HasIndex(x => new { x.AccountId, x.SubjectType, x.SubjectId });
            entity.HasOne<Asset>()
                .WithMany()
                .HasForeignKey(x => x.BrokerId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(x => x.Targets)
                .WithOne()
                .HasForeignKey(t => t.PartId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(x => x.Targets).HasField("_targets").UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<BrokerPartTarget>(entity =>
        {
            entity.ToTable("BrokerPartTargets", "Assets");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.PartId).IsRequired();
            entity.Property(x => x.BrokerId).IsRequired();
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.BucketKey).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Label).HasMaxLength(60).IsRequired();
            entity.Property(x => x.TargetPercent).HasPrecision(6, 2);
            entity.Property(x => x.CurrentPercent).HasPrecision(6, 2);
            entity.Property(x => x.Color).HasMaxLength(7);
            entity.HasIndex(x => x.PartId);
        });

        modelBuilder.Entity<Holding>(entity =>
        {
            entity.ToTable("Holdings", "Assets");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.BrokerId).IsRequired();
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.Ticker).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.ClassKey).HasMaxLength(30).IsRequired();
            entity.Property(x => x.Isin).HasMaxLength(Holding.MaxIsinLength);
            entity.Property(x => x.TaxCountry).HasMaxLength(2);
            entity.Property(x => x.TaxCode).HasMaxLength(3);
            entity.Property(x => x.Price).HasPrecision(18, 6);
            entity.HasIndex(x => new { x.AccountId, x.BrokerId });
            entity.HasIndex(x => new { x.AccountId, x.PartId });
            entity.HasOne<Asset>()
                .WithMany()
                .HasForeignKey(x => x.BrokerId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(x => x.Trades)
                .WithOne()
                .HasForeignKey(t => t.HoldingId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(x => x.Trades).HasField("_trades").UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<HoldingTrade>(entity =>
        {
            entity.ToTable("HoldingTrades", "Assets");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.HoldingId).IsRequired();
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.Quantity).HasPrecision(28, HoldingTrade.QuantityDecimals);
            entity.Property(x => x.Price).HasPrecision(28, HoldingTrade.PriceDecimals);
            entity.Property(x => x.Fees).HasPrecision(18, 2);
            entity.Property(x => x.ReportedResult).HasPrecision(18, 2);
            entity.Property(x => x.ImportKey).HasMaxLength(HoldingTrade.MaxImportKeyLength);
            entity.HasIndex(x => new { x.HoldingId, x.Date });
            entity.HasIndex(x => new { x.HoldingId, x.ImportKey }).IsUnique().HasFilter("[ImportKey] IS NOT NULL");
            entity.HasIndex(x => new { x.AccountId, x.ImportId });
        });

        modelBuilder.Entity<BrokerActivity>(entity =>
        {
            entity.ToTable("BrokerActivities", "Assets");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.Property(x => x.Ticker).HasMaxLength(Holding.MaxTickerLength);
            entity.Property(x => x.Name).HasMaxLength(Holding.MaxNameLength);
            entity.Property(x => x.ImportKey).HasMaxLength(HoldingTrade.MaxImportKeyLength).IsRequired();
            entity.Property(x => x.Isin).HasMaxLength(Holding.MaxIsinLength);
            entity.Property(x => x.GrossAmount).HasPrecision(18, 2);
            entity.Property(x => x.ForeignTax).HasPrecision(18, 2);
            entity.Property(x => x.PortugueseTax).HasPrecision(18, 2);
            entity.Property(x => x.TaxNote).HasMaxLength(BrokerActivity.MaxTaxNoteLength);
            entity.Property(x => x.PayerTaxId).HasMaxLength(BrokerActivity.PayerTaxIdLength);
            entity.Property(x => x.TaxCountry).HasMaxLength(2);
            entity.Property(x => x.TaxCode).HasMaxLength(3);
            entity.HasIndex(x => new { x.BrokerId, x.ImportKey }).IsUnique();
            entity.HasIndex(x => new { x.AccountId, x.BrokerId, x.Date });
            entity.HasOne<Asset>()
                .WithMany()
                .HasForeignKey(x => x.BrokerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BrokerImport>(entity =>
        {
            entity.ToTable("BrokerImports", "Assets");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.FileNames).HasMaxLength(BrokerImport.MaxFileNamesLength).IsRequired();
            entity.HasIndex(x => new { x.AccountId, x.BrokerId });
            entity.HasOne<Asset>()
                .WithMany()
                .HasForeignKey(x => x.BrokerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Security>(entity =>
        {
            entity.ToTable("Securities", "Assets");
            entity.HasKey(x => x.Isin);
            entity.Property(x => x.Isin).HasMaxLength(Holding.MaxIsinLength);
            entity.Property(x => x.Ticker).HasMaxLength(Security.MaxTickerLength).IsRequired();
            entity.Property(x => x.Country).HasMaxLength(2);
            entity.Property(x => x.TaxCode).HasMaxLength(3).IsRequired();
            entity.HasIndex(x => x.Ticker);
        });

        modelBuilder.Entity<ExchangeRate>(entity =>
        {
            entity.ToTable("ExchangeRates", "Assets");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.AccountId).IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            entity.Property(x => x.UnitsPerAccountUnit).HasPrecision(18, 6);
            entity.HasIndex(x => new { x.AccountId, x.Currency }).IsUnique();
        });
    }
}
