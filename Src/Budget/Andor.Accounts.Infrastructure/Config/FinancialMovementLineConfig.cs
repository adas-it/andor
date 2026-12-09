using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure.Config;

public class FinancialMovementLineConfig : IEntityTypeConfiguration<FinancialMovementLine>
{
    public void Configure(EntityTypeBuilder<FinancialMovementLine> entity)
    {
        _ = entity.ToTable(nameof(FinancialMovementLine), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();

        _ = entity.Property(x => x.FinancialMovementId)
            .HasConversion(id => id.Value, value => FinancialMovementId.Load(value));

        _ = entity.Property(x => x.SubCategoryId)
            .HasConversion(id => id.Value, value => SubCategoryId.Load(value));

        _ = entity.HasOne(x => x.SubCategory)
            .WithMany()
            .HasForeignKey(x => x.SubCategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        _ = entity.Navigation(x => x.SubCategory).AutoInclude();

        _ = entity.Property(x => x.Value).HasPrecision(18, 2);

        _ = entity.Property(x => x.Description)
            .HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Accounts.FinancialMovementLine.Description"))
            .HasMaxLength(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.EncryptedLength(250));

        // The lines of the movements read by the dashboard and the budget actuals: subcategory and value without a key lookup.
        _ = entity.HasIndex(x => x.FinancialMovementId).IncludeProperties(x => new { x.SubCategoryId, x.Value });
    }
}
