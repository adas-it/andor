using Andor.Communications.Domain.PushDevices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Communications.Infrastructure.Config;

public class PushDeviceConfig : IEntityTypeConfiguration<PushDevice>
{
    public void Configure(EntityTypeBuilder<PushDevice> entity)
    {
        _ = entity.ToTable(nameof(PushDevice), "Communication");
        _ = entity.HasKey(k => k.Id);

        _ = entity.Property(k => k.Id)
            .HasConversion(id => id.Value, value => value);

        _ = entity.Property(k => k.RecipientId)
            .HasConversion(id => id.Value, value => value);

        _ = entity.Property(x => x.Endpoint).HasMaxLength(PushDevice.EndpointMaxLength).IsUnicode(false);
        _ = entity.Property(x => x.EndpointHash).HasMaxLength(64).IsUnicode(false);
        _ = entity.Property(x => x.P256dh).HasMaxLength(PushDevice.KeyMaxLength).IsUnicode(false);
        _ = entity.Property(x => x.Auth).HasMaxLength(PushDevice.KeyMaxLength).IsUnicode(false);

        _ = entity.HasIndex(x => x.EndpointHash).IsUnique();
        _ = entity.HasIndex(x => x.RecipientId);
    }
}
