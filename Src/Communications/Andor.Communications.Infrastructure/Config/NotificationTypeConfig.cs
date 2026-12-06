using Andor.Communications.Domain.Notifications;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Andor.Communications.Infrastructure.Config;

internal static class NotificationConverters
{
    public static readonly ValueConverter<NotificationChannel, int> Channel =
        new(c => c.Key, v => NotificationChannel.FromKey(v) ?? NotificationChannel.Undefined);

    /// <summary>Same conversion for a property declared nullable (a null model value never reaches the converter).</summary>
    public static readonly ValueConverter<NotificationChannel?, int> NullableChannel =
        new(c => c == null ? 0 : c.Key, v => NotificationChannel.FromKey(v) ?? NotificationChannel.Undefined);

    public static readonly ValueConverter<NotificationTemplateId, Guid> TemplateId = new(id => id.Value, v => v);

    public static readonly ValueConverter<RecipientId, Guid> RecipientId = new(id => id.Value, v => v);
}

public class NotificationTypeConfig : IEntityTypeConfiguration<NotificationType>
{
    public void Configure(EntityTypeBuilder<NotificationType> entity)
    {
        _ = entity.ToTable(nameof(NotificationType), "Communication");
        _ = entity.HasKey(k => k.Id);

        _ = entity.Property(k => k.Id)
            .HasConversion(id => id.Value, value => value)
            .ValueGeneratedNever();

        _ = entity.Property(k => k.Key).HasMaxLength(NotificationType.KeyMaxLength).IsRequired();
        _ = entity.HasIndex(k => k.Key).IsUnique();

        _ = entity.Property(k => k.Name).HasMaxLength(NotificationType.NameMaxLength).IsRequired();

        _ = entity.Property(k => k.Category)
            .HasConversion(c => c.Key, value => NotificationCategory.FromKey(value) ?? NotificationCategory.Undefined);

        _ = entity.Property(k => k.EnabledChannels).HasMaxLength(100).IsRequired();
        _ = entity.Property(k => k.PublishedVersion).HasDefaultValue(0);
        _ = entity.Property(k => k.PublishedAt);
        _ = entity.Property(k => k.DraftJson);
        _ = entity.Property(k => k.LastChangedBy).HasMaxLength(NotificationType.ChangedByMaxLength);
        _ = entity.Property(k => k.LastChangedAt);

        _ = entity.Property(x => x.CreatedAt);
        _ = entity.Property(x => x.UpdatedAt);

        _ = entity.HasMany(x => x.Templates)
            .WithOne(x => x.NotificationType)
            .HasForeignKey(x => x.NotificationTypeId)
            .OnDelete(DeleteBehavior.ClientCascade);

        _ = entity.HasMany(x => x.SelectionRules)
            .WithOne(x => x.NotificationType)
            .HasForeignKey(x => x.NotificationTypeId)
            .OnDelete(DeleteBehavior.ClientCascade);

        _ = entity.Ignore(x => x.Channels);
        _ = entity.Ignore(x => x.Events);
    }
}

public class NotificationTemplateConfig : IEntityTypeConfiguration<NotificationTemplate>
{
    public void Configure(EntityTypeBuilder<NotificationTemplate> entity)
    {
        _ = entity.ToTable(nameof(NotificationTemplate), "Communication");
        _ = entity.HasKey(k => k.Id);

        _ = entity.Property(k => k.Id)
            .HasConversion(id => id.Value, value => value)
            .ValueGeneratedNever();

        _ = entity.Property(k => k.NotificationTypeId)
            .HasConversion(id => id.Value, value => value);

        _ = entity.Property(x => x.Body);
        _ = entity.Property(x => x.PreviewText).HasMaxLength(NotificationTemplate.PreviewTextMaxLength);
        _ = entity.Property(x => x.ContentLanguage).HasMaxLength(NotificationTemplate.ContentLanguageMaxLength);
        _ = entity.Property(x => x.Variant).HasMaxLength(NotificationTemplate.VariantMaxLength);
        _ = entity.Property(x => x.Subject).HasMaxLength(NotificationTemplate.SubjectMaxLength);
        _ = entity.Property(x => x.IsDefault);

        _ = entity.Property(k => k.Channel).HasConversion(NotificationConverters.Channel);

        _ = entity.Property(x => x.CreatedAt);
    }
}

public class TemplateSelectionRuleConfig : IEntityTypeConfiguration<TemplateSelectionRule>
{
    public void Configure(EntityTypeBuilder<TemplateSelectionRule> entity)
    {
        _ = entity.ToTable(nameof(TemplateSelectionRule), "Communication");
        _ = entity.HasKey(k => k.Id);

        _ = entity.Property(k => k.Id)
            .HasConversion(id => id.Value, value => value)
            .ValueGeneratedNever();

        _ = entity.Property(k => k.NotificationTypeId)
            .HasConversion(id => id.Value, value => value);

        _ = entity.Property(x => x.Name).HasMaxLength(TemplateSelectionRule.NameMaxLength);
        _ = entity.Property(x => x.Variant).HasMaxLength(NotificationTemplate.VariantMaxLength);
        _ = entity.Property(x => x.Channel)
            .HasConversion(NotificationConverters.NullableChannel)
            .IsRequired(false);

        _ = entity.Property(x => x.CreatedAt);
    }
}

public class NotificationConfig : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> entity)
    {
        _ = entity.ToTable(nameof(Notification), "Communication");
        _ = entity.HasKey(k => k.Id);

        _ = entity.Property(k => k.Id)
            .HasConversion(id => id.Value, value => value)
            .ValueGeneratedNever();

        _ = entity.Property(k => k.NotificationTypeId)
            .HasConversion(id => id.Value, value => value);

        _ = entity.Property(k => k.TypeKey).HasMaxLength(NotificationType.KeyMaxLength);
        _ = entity.Property(k => k.RecipientId).HasConversion(NotificationConverters.RecipientId);
        _ = entity.Property(k => k.RecipientEmail).HasMaxLength(Notification.EmailMaxLength);
        _ = entity.Property(k => k.ContentLanguage).HasMaxLength(NotificationTemplate.ContentLanguageMaxLength);
        _ = entity.Property(k => k.RequestedVariant).HasMaxLength(NotificationTemplate.VariantMaxLength);
        _ = entity.Property(k => k.ValuesJson);
        _ = entity.Property(k => k.IsTest).HasDefaultValue(false);
        _ = entity.Property(k => k.TestContentJson);
        _ = entity.Property(k => k.IdempotencyKey).HasMaxLength(Notification.IdempotencyKeyMaxLength).IsRequired();
        _ = entity.Property(k => k.Trigger).HasMaxLength(Notification.TriggerMaxLength);
        _ = entity.Property(k => k.Status);
        _ = entity.Property(k => k.CreatedAt);
        _ = entity.Property(k => k.UpdatedAt);

        _ = entity.HasIndex(k => k.IdempotencyKey).IsUnique();
        _ = entity.HasIndex(k => k.CreatedAt);
        _ = entity.HasIndex(k => k.TypeKey);
        _ = entity.HasIndex(k => k.RecipientId);

        _ = entity.HasMany(x => x.Deliveries)
            .WithOne()
            .HasForeignKey(x => x.NotificationId)
            .OnDelete(DeleteBehavior.ClientCascade);

        _ = entity.Ignore(x => x.Values);
        _ = entity.Ignore(x => x.Events);
    }
}

public class NotificationDeliveryConfig : IEntityTypeConfiguration<NotificationDelivery>
{
    public void Configure(EntityTypeBuilder<NotificationDelivery> entity)
    {
        _ = entity.ToTable(nameof(NotificationDelivery), "Communication");
        _ = entity.HasKey(k => k.Id);

        _ = entity.Property(k => k.Id)
            .HasConversion(id => id.Value, value => value)
            .ValueGeneratedNever();

        _ = entity.Property(k => k.NotificationId)
            .HasConversion(id => id.Value, value => value);

        _ = entity.Property(k => k.Channel).HasConversion(NotificationConverters.Channel);
        _ = entity.Property(k => k.Status);
        _ = entity.Property(k => k.TemplateId).HasConversion(NotificationConverters.TemplateId);
        _ = entity.Property(k => k.Variant).HasMaxLength(NotificationTemplate.VariantMaxLength);
        _ = entity.Property(k => k.Attempts);
        _ = entity.Property(k => k.LastError).HasMaxLength(NotificationDelivery.LastErrorMaxLength);
        _ = entity.Property(k => k.SentAt);
        _ = entity.Property(k => k.UpdatedAt);

        _ = entity.HasIndex(k => new { k.NotificationId, k.Channel }).IsUnique();
    }
}
