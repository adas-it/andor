using Andor.Accounts.Domain.Members;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure.Config;

public class MemberProfileConfig : IEntityTypeConfiguration<MemberProfile>
{
    public void Configure(EntityTypeBuilder<MemberProfile> entity)
    {
        _ = entity.ToTable(nameof(MemberProfile), "Accounts");
        _ = entity.Property(x => x.Email).HasMaxLength(254);
        _ = entity.HasKey(x => x.UserId);
        _ = entity.Property(x => x.UserId).ValueGeneratedNever();
        _ = entity.Property(x => x.Name).HasMaxLength(120);
        _ = entity.Property(x => x.Initials).HasMaxLength(4);
    }
}
