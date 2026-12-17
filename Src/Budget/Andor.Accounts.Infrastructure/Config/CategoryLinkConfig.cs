using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.CategoryLinks;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure.Config;

public sealed class CategoryLinkConfig : IEntityTypeConfiguration<CategoryLink>
{
    public void Configure(EntityTypeBuilder<CategoryLink> entity)
    {
        _ = entity.ToTable(nameof(CategoryLink), "Accounts");
        _ = entity.HasKey(x => x.Id);

        _ = entity.Property(x => x.AccountId)
            .HasConversion(id => id.Value, value => AccountId.Load(value))
            .IsRequired();

        _ = entity.Property(x => x.SubCategoryId)
            .HasConversion(id => id.Value, value => SubCategoryId.Load(value))
            .IsRequired();

        _ = entity.Property(x => x.AssetId);
        _ = entity.Property(x => x.GoalId);
        _ = entity.Property(x => x.PlannedMonthlyAmount).HasPrecision(18, 2);

        _ = entity.HasIndex(x => new { x.AccountId, x.SubCategoryId });
        _ = entity.HasIndex(x => new { x.AccountId, x.AssetId }).HasFilter("[AssetId] IS NOT NULL");
        _ = entity.HasIndex(x => new { x.AccountId, x.GoalId }).HasFilter("[GoalId] IS NOT NULL");
    }
}
