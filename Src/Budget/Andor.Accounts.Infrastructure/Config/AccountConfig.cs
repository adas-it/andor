using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Currencies.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Foundation.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Andor.Accounts.Infrastructure.Config;

public class AccountConfig : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> entity)
    {
        // history entries waiting for the save (saved by the repository, not a navigation)

        _ = entity.ToTable(nameof(Account), "Accounts");
        _ = entity.HasKey(k => k.Id);

        _ = entity.Property(k => k.Id)
            .HasConversion(id => id.Value, value => AccountId.Load(value));

        _ = entity.Property(k => k.Name)
            .HasConversion(Converters.GetNameConverter())
            .HasMaxLength(Name.MaxLength);

        _ = entity.Property(k => k.Description)
            .HasConversion(Converters.GetNullableDescriptionConverter())
            .HasMaxLength(Description.MaxLength);

        _ = entity.Property(k => k.IsDeleted);

        _ = entity.Property(k => k.Country).HasMaxLength(Countries.CodeLength).IsRequired();

        _ = entity.Ignore(k => k.ModifiedCategoryIds);
        _ = entity.Ignore(k => k.ModifiedSubCategoryIds);
        _ = entity.Ignore(k => k.ModifiedPaymentMethodIds);

        _ = entity.Property(k => k.OpeningBalance).HasPrecision(18, 2);

        _ = entity.Property(k => k.StartYear)
            .HasConversion(new ValueConverter<Year?, int?>(
                year => year.HasValue ? year.Value.Value : null,
                value => value.HasValue ? Year.Load(value.Value) : null));

        _ = entity.Property(k => k.StartMonth)
            .HasConversion(new ValueConverter<Month?, int?>(
                month => month.HasValue ? month.Value.Value : null,
                value => value.HasValue ? Month.Load(value.Value) : null));

        // Who pays for the budget (ADR-0010); indexed to count a billing owner's budgets.
        _ = entity.Property(k => k.BillingOwnerUserId);
        _ = entity.HasIndex(k => k.BillingOwnerUserId);

        _ = entity.Property<CurrencyId>("CurrencyId")
            .HasConversion(id => id.Value, value => CurrencyId.Load(value));

        _ = entity.HasOne(x => x.Currency)
            .WithMany()
            .HasForeignKey("CurrencyId")
            .IsRequired();
        _ = entity.Navigation(x => x.Currency).AutoInclude();

        _ = entity.HasMany(x => x.Categories)
            .WithOne(x => x.Account!)
            .HasForeignKey(x => x.AccountId);
        _ = entity.Navigation(x => x.Categories)
            .UsePropertyAccessMode(PropertyAccessMode.Field)
            .AutoInclude();

        _ = entity.HasMany(x => x.SubCategories)
            .WithOne(x => x.Account)
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.Restrict);
        _ = entity.Navigation(x => x.SubCategories)
            .UsePropertyAccessMode(PropertyAccessMode.Field)
            .AutoInclude();

        _ = entity.HasMany(x => x.PaymentMethods)
            .WithOne(x => x.Account)
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.Restrict);
        _ = entity.Navigation(x => x.PaymentMethods)
            .UsePropertyAccessMode(PropertyAccessMode.Field)
            .AutoInclude();

        _ = entity.HasMany(x => x.Members)
            .WithOne(x => x.Account)
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        _ = entity.Navigation(x => x.Members)
            .UsePropertyAccessMode(PropertyAccessMode.Field)
            .AutoInclude();

        _ = entity.HasMany(x => x.Invites)
            .WithOne()
            .HasForeignKey(x => x.AccountId);
        _ = entity.Navigation(x => x.Invites)
            .UsePropertyAccessMode(PropertyAccessMode.Field)
            .AutoInclude();

        _ = entity.Ignore(x => x.Events);
    }
}
