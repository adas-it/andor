using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure.Config;

public class AccountCategoryConfig : IEntityTypeConfiguration<AccountCategory>
{
    public void Configure(EntityTypeBuilder<AccountCategory> entity)
    {
        _ = entity.Property(x => x.IsActive).HasDefaultValue(true);
        _ = entity.ToTable(nameof(AccountCategory), "Accounts");
        _ = entity.Property(x => x.DisplayName).HasMaxLength(70);
        _ = entity.Property(x => x.Avatar).HasMaxLength(64);
        _ = entity.Property(x => x.Color).HasMaxLength(7);
        _ = entity.Ignore(x => x.EffectiveName);
        _ = entity.Ignore(x => x.EffectiveAvatar);
        _ = entity.Ignore(x => x.EffectiveColor);

        _ = entity.HasKey(x => new { x.AccountId, x.CategoryId });

        _ = entity.Navigation(x => x.Category).AutoInclude();

        _ = entity.Property(k => k.AccountId)
            .HasConversion(id => id.Value, value => AccountId.Load(value));

        _ = entity.Property(k => k.CategoryId)
            .HasConversion(id => id.Value, value => CategoryId.Load(value));

        _ = entity.HasOne(x => x.Category)
            .WithMany()
            .HasForeignKey(x => x.CategoryId);
    }
}
