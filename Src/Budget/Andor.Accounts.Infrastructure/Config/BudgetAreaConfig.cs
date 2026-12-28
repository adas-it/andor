using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.BudgetAreas;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Foundation.Infrastructure.Encryption;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure.Config;

public class BudgetAreaConfig : IEntityTypeConfiguration<BudgetArea>
{
    public void Configure(EntityTypeBuilder<BudgetArea> entity)
    {
        _ = entity.ToTable(nameof(BudgetArea), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();

        _ = entity.Property(x => x.AccountId)
            .HasConversion(id => id.Value, value => AccountId.Load(value));

        _ = entity.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => x.AccountId);

        _ = entity.Property(x => x.Name)
            .HasConversion(FieldEncryption.Converter("Accounts.BudgetArea.Name"))
            .HasMaxLength(FieldEncryption.EncryptedLength(BudgetAreaPlan.MaxNameLength))
            .IsRequired();
        _ = entity.Property(x => x.Color).HasMaxLength(7).IsRequired();
        _ = entity.Property(x => x.Percent).HasPrecision(3 + BudgetAreaPlan.PercentDecimals, BudgetAreaPlan.PercentDecimals);
        _ = entity.HasIndex(x => x.AccountId);

        _ = entity.HasMany(x => x.SubCategories)
            .WithOne()
            .HasForeignKey(x => x.BudgetAreaId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = entity.Navigation(x => x.SubCategories).HasField("_subCategories").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public class BudgetAreaSubCategoryConfig : IEntityTypeConfiguration<BudgetAreaSubCategory>
{
    public void Configure(EntityTypeBuilder<BudgetAreaSubCategory> entity)
    {
        _ = entity.ToTable(nameof(BudgetAreaSubCategory), "Accounts");
        _ = entity.HasKey(x => new { x.BudgetAreaId, x.SubCategoryId });

        _ = entity.Property(x => x.AccountId)
            .HasConversion(id => id.Value, value => AccountId.Load(value));

        _ = entity.Property(x => x.SubCategoryId)
            .HasConversion(id => id.Value, value => SubCategoryId.Load(value));

        // No navigation: a subcategory deleted later (soft delete) must not hide the link through the query filter.
        _ = entity.HasOne<SubCategory>()
            .WithMany()
            .HasForeignKey(x => x.SubCategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        // A subcategory counts in one area of its account.
        _ = entity.HasIndex(x => new { x.AccountId, x.SubCategoryId }).IsUnique();
    }
}
