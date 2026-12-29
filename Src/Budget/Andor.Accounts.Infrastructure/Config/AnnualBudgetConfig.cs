using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.AnnualBudgets;
using Andor.Accounts.Domain.AnnualBudgets.ValueObjects;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure.Config;

public class AnnualBudgetConfig : IEntityTypeConfiguration<AnnualBudget>
{
    public void Configure(EntityTypeBuilder<AnnualBudget> entity)
    {
        _ = entity.ToTable(nameof(AnnualBudget), "Accounts");
        _ = entity.HasKey(x => x.Id);

        _ = entity.Property(x => x.Id)
            .HasConversion(id => id.Value, value => AnnualBudgetId.Load(value));

        _ = entity.Property(x => x.AccountId)
            .HasConversion(id => id.Value, value => AccountId.Load(value));

        _ = entity.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => x.AccountId);

        _ = entity.HasIndex(x => new { x.AccountId, x.Year }).IsUnique();

        _ = entity.Property(x => x.Version).IsConcurrencyToken();

        _ = entity.HasMany(x => x.Lines)
            .WithOne()
            .HasForeignKey(x => x.AnnualBudgetId);

        _ = entity.Navigation(x => x.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);

        _ = entity.Ignore(x => x.Events);
    }
}

public class AnnualBudgetLineConfig : IEntityTypeConfiguration<AnnualBudgetLine>
{
    public void Configure(EntityTypeBuilder<AnnualBudgetLine> entity)
    {
        _ = entity.ToTable(nameof(AnnualBudgetLine), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();

        _ = entity.Property(x => x.AnnualBudgetId)
            .HasConversion(id => id.Value, value => AnnualBudgetId.Load(value));

        _ = entity.Property(x => x.SubCategoryId)
            .HasConversion(id => id.Value, value => SubCategoryId.Load(value));

        // No navigation: a subcategory deleted later (soft delete) must not hide the line through the query filter.
        _ = entity.HasOne<SubCategory>()
            .WithMany()
            .HasForeignKey(x => x.SubCategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        _ = entity.HasIndex(x => new { x.AnnualBudgetId, x.SubCategoryId }).IsUnique();

        foreach (var month in new[] { "M01", "M02", "M03", "M04", "M05", "M06", "M07", "M08", "M09", "M10", "M11", "M12" })
        {
            _ = entity.Property<decimal>(month).HasPrecision(18, 2);
        }

        _ = entity.Property(x => x.OpeningReserve).HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();

        _ = entity.Ignore(x => x.Amounts);
    }
}
