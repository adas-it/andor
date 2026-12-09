using Andor.Accounts.Domain.Accounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure.Config;

public sealed class AccountEventConfig : IEntityTypeConfiguration<AccountEvent>
{
    public void Configure(EntityTypeBuilder<AccountEvent> entity)
    {
        _ = entity.ToTable(nameof(AccountEvent), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.Kind).HasMaxLength(20).IsRequired();
        _ = entity.Property(x => x.Action).HasMaxLength(40).IsRequired();
        _ = entity.Property(x => x.Subject)
            .HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Accounts.AccountEvent.Subject"))
            .HasMaxLength(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.EncryptedLength(200));
        _ = entity.Property(x => x.Meta)
            .HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Accounts.AccountEvent.Meta"))
            .HasMaxLength(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.EncryptedLength(300));
        _ = entity.Property(x => x.RefType).HasMaxLength(30);
        _ = entity.Ignore(x => x.Diffs);
        _ = entity.HasIndex(x => new { x.AccountId, x.OccurredAt });
    }
}

public sealed class UpgradeRequestConfig : IEntityTypeConfiguration<UpgradeRequest>
{
    public void Configure(EntityTypeBuilder<UpgradeRequest> entity)
    {
        _ = entity.ToTable(nameof(UpgradeRequest), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.Reason).HasMaxLength(30).IsRequired();
        _ = entity.Property(x => x.PlanCode).HasMaxLength(40);
        _ = entity.HasIndex(x => new { x.AccountId, x.RequestedBy, x.Reason, x.CreatedAt });
    }
}
