using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure.Config;

public class AccountSubCategoryConfig : IEntityTypeConfiguration<AccountSubCategory>
{
    public void Configure(EntityTypeBuilder<AccountSubCategory> entity)
    {
        _ = entity.Property(x => x.IsActive).HasDefaultValue(true);
        _ = entity.ToTable(nameof(AccountSubCategory), "Accounts");
        _ = entity.Property(x => x.DisplayName).HasMaxLength(70);
        _ = entity.Property(x => x.DefaultPaymentMethodId)
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value.Value,
                value => value == null ? (Andor.Accounts.Domain.PaymentMethods.ValueObjects.PaymentMethodId?)null
                    : Andor.Accounts.Domain.PaymentMethods.ValueObjects.PaymentMethodId.Load(value.Value));
        _ = entity.Property(x => x.HasDefaultPaymentMethodOverride).HasDefaultValue(false);
        _ = entity.Ignore(x => x.EffectiveName);
        _ = entity.Ignore(x => x.EffectiveDefaultPaymentMethodId);

        _ = entity.HasKey(x => new { x.AccountId, x.SubCategoryId });

        _ = entity.Navigation(x => x.SubCategory).AutoInclude();

        _ = entity.Property(k => k.AccountId)
            .HasConversion(id => id.Value, value => AccountId.Load(value));

        _ = entity.Property(k => k.SubCategoryId)
            .HasConversion(id => id.Value, value => SubCategoryId.Load(value));

        _ = entity.HasOne(x => x.SubCategory)
            .WithMany()
            .HasForeignKey(x => x.SubCategoryId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
