using Andor.Accounts.Domain.FinancialMovements;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure.Config;

public class FinancialMovementEventConfig : IEntityTypeConfiguration<FinancialMovementEvent>
{
    public void Configure(EntityTypeBuilder<FinancialMovementEvent> entity)
    {
        _ = entity.ToTable(nameof(FinancialMovementEvent), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.Action).HasConversion<int>();
        _ = entity.Property(x => x.Origin).HasConversion<int>();
        _ = entity.Property(x => x.OriginDetail)
            .HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Accounts.FinancialMovementEvent.OriginDetail"))
            .HasMaxLength(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.EncryptedLength(260));
        _ = entity.Property(x => x.FileName)
            .HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Accounts.FinancialMovementEvent.FileName"))
            .HasMaxLength(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.EncryptedLength(200));
        _ = entity.Property(x => x.DiffsJson).HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Accounts.FinancialMovementEvent.DiffsJson")).IsRequired();
        _ = entity.Property(x => x.BeforeJson).HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Accounts.FinancialMovementEvent.BeforeJson"));
        _ = entity.Ignore(x => x.Diffs);
        _ = entity.Ignore(x => x.Before);
        _ = entity.HasIndex(x => new { x.FinancialMovementId, x.OccurredAt });
        // The account's recent changes of one kind (usage and notices).
        _ = entity.HasIndex(x => new { x.AccountId, x.Action, x.OccurredAt });
    }
}

public class FinancialMovementAttachmentConfig : IEntityTypeConfiguration<FinancialMovementAttachment>
{
    public void Configure(EntityTypeBuilder<FinancialMovementAttachment> entity)
    {
        _ = entity.ToTable(nameof(FinancialMovementAttachment), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.Kind).HasConversion<int>();
        _ = entity.Property(x => x.FileName)
            .HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Accounts.FinancialMovementAttachment.FileName"))
            .HasMaxLength(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.EncryptedLength(200))
            .IsRequired();
        _ = entity.Property(x => x.ContentType).HasMaxLength(100).IsRequired();
        _ = entity.Property(x => x.BlobName).HasMaxLength(300).IsRequired();
        _ = entity.HasIndex(x => x.FinancialMovementId);
        _ = entity.HasIndex(x => x.AccountId);
    }
}
