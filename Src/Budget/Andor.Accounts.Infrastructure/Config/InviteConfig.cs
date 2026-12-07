using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Invites;
using Andor.Accounts.Domain.Invites.ValueObjects;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Users.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Foundation.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure.Config;

public class InviteConfig : IEntityTypeConfiguration<Invite>
{
    public void Configure(EntityTypeBuilder<Invite> entity)
    {
        _ = entity.ToTable(nameof(Invite), "Accounts");
        _ = entity.HasKey(k => k.Id);

        _ = entity.Property(k => k.Id)
            .HasConversion(id => id.Value, value => InviteId.Load(value));

        _ = entity.Property(k => k.AccountId)
            .HasConversion(id => id.Value, value => AccountId.Load(value));

        _ = entity.Property(k => k.UserId)
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value.Value,
                value => value == null ? (UserId?)null : UserId.Load(value.Value));

        _ = entity.Property(k => k.Email)
            .HasConversion(Converters.GetNullableEmailConverter())
            .HasMaxLength(Email.MaxLength);

        _ = entity.Property(k => k.Permission)
            .HasConversion(id => id.Key, value => PermissionType.GetByKey<PermissionType>(value));

        _ = entity.Property(k => k.IsActive);
        _ = entity.Property(k => k.IsAccepted);
        _ = entity.Property(k => k.CreatedAt);
        _ = entity.Property(k => k.ExpiresAt);

        // Only the SHA-256 of the e-mail link's token; looked up by the anonymous invite preview.
        _ = entity.Property(k => k.TokenHash)
            .HasMaxLength(Invite.TokenHashLength)
            .IsUnicode(false);
        _ = entity.HasIndex(k => k.TokenHash)
            .IsUnique()
            .HasFilter("[TokenHash] IS NOT NULL");
    }
}
