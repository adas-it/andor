using Andor.Foundation.Domain.ValuesObjects;
using Andor.Foundation.Infrastructure;
using Andor.Onboarding.Domain;
using Andor.Onboarding.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Onboarding.Infrastructure.Config;

public class SignupRequestConfig : IEntityTypeConfiguration<SignupRequest>
{
    public void Configure(EntityTypeBuilder<SignupRequest> entity)
    {
        _ = entity.ToTable(nameof(SignupRequest), "Onboarding");
        _ = entity.HasKey(k => k.Id);

        _ = entity.Property(k => k.Id)
            .HasConversion(id => id.Value, value => value);

        _ = entity.Property(k => k.Name)
            .HasConversion(Converters.GetNameConverter())
            .HasMaxLength(Name.MaxLength);

        _ = entity.Property(x => x.Email)
            .HasConversion(Converters.GetEmailConverter())
            .HasMaxLength(Email.MaxLength);

        _ = entity.Property(x => x.VerificationCode)
            .HasConversion(
                code => code.Value,
                value => VerificationCode.Load(value))
            .HasMaxLength(10);
        _ = entity.Property(x => x.CodeExpiresAt);
        _ = entity.Property(x => x.FailedAttempts);
        _ = entity.Property(x => x.CodeWindowStartedAt);
        _ = entity.Property(x => x.CodesInWindow);
        _ = entity.Property(x => x.IsVerified);
        _ = entity.Property(x => x.CreatedAt);

        // Existing rows are self sign-ups: the migration back-fills them with "self".
        _ = entity.Property(x => x.Origin)
            .HasMaxLength(16)
            .IsUnicode(false);
        _ = entity.Property(x => x.InviteId);

        _ = entity.Ignore(x => x.Events);

        _ = entity.Ignore(x => x.PreferredLanguageId);
    }
}
