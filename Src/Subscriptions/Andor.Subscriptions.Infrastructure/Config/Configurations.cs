using Andor.Subscriptions.Domain.Plans;
using Andor.Subscriptions.Domain.Subscriptions;
using Andor.Subscriptions.Domain.ValueObjects;
using Andor.Subscriptions.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Subscriptions.Infrastructure.Config;

public class PlanCatalogConfig : IEntityTypeConfiguration<PlanCatalog>
{
    public void Configure(EntityTypeBuilder<PlanCatalog> entity)
    {
        _ = entity.ToTable(nameof(PlanCatalog), SubscriptionsContext.Schema);
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).HasConversion(id => id.Value, value => PlanCatalogId.Load(value)).ValueGeneratedNever();

        // Two saves of the same loaded version: the second one fails in the database (other replicas included).
        _ = entity.Property(x => x.Version).IsConcurrencyToken();
        _ = entity.Property(x => x.UpdatedAt);
        _ = entity.Property(x => x.UpdatedBy).HasMaxLength(PlanChangeLogEntry.ActorNameMaxLength);

        _ = entity.HasMany(x => x.Plans).WithOne().HasForeignKey(x => x.CatalogId);
        _ = entity.Navigation(x => x.Plans).HasField("_plans").UsePropertyAccessMode(PropertyAccessMode.Field);

        _ = entity.HasMany(x => x.ChangeLog).WithOne().HasForeignKey(x => x.CatalogId);
        _ = entity.Navigation(x => x.ChangeLog).HasField("_changeLog").UsePropertyAccessMode(PropertyAccessMode.Field);

        _ = entity.Ignore(x => x.Events);
        _ = entity.Ignore(x => x.DefaultPlan);

        _ = entity.HasData(new { Id = PlanCatalog.DefaultId, Version = 1, UpdatedAt = SeedData.At, UpdatedBy = (string?)null });
    }
}

public class PlanConfig : IEntityTypeConfiguration<Plan>
{
    public void Configure(EntityTypeBuilder<Plan> entity)
    {
        _ = entity.ToTable(nameof(Plan), SubscriptionsContext.Schema);
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.CatalogId).HasConversion(id => id.Value, value => PlanCatalogId.Load(value));
        _ = entity.Property(x => x.Code).HasMaxLength(Plan.CodeMaxLength).IsRequired();
        _ = entity.HasIndex(x => x.Code).IsUnique();
        _ = entity.Property(x => x.Name).HasMaxLength(Plan.NameMaxLength).IsRequired();
        _ = entity.Property(x => x.Currency).HasMaxLength(3).IsRequired();

        _ = entity.HasMany(x => x.Prices).WithOne().HasForeignKey(x => x.PlanId);
        _ = entity.Navigation(x => x.Prices).HasField("_prices").UsePropertyAccessMode(PropertyAccessMode.Field);

        _ = entity.HasMany(x => x.Entitlements).WithOne().HasForeignKey(x => x.PlanId);
        _ = entity.Navigation(x => x.Entitlements).HasField("_entitlements").UsePropertyAccessMode(PropertyAccessMode.Field);

        _ = entity.Ignore(x => x.CurrentPrice);
        _ = entity.Ignore(x => x.CurrentYearlyPrice);

        _ = entity.HasData(SeedData.Plans.Select(p => new
        {
            p.Id,
            CatalogId = PlanCatalog.DefaultId,
            p.Code,
            p.Name,
            IsActive = true,
            p.IsDefault,
            p.SortOrder,
            Currency = SeedData.Currency,
        }));
    }
}

public class PlanPriceConfig : IEntityTypeConfiguration<PlanPrice>
{
    public void Configure(EntityTypeBuilder<PlanPrice> entity)
    {
        _ = entity.ToTable(nameof(PlanPrice), SubscriptionsContext.Schema);
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.Currency).HasMaxLength(3).IsRequired();
        _ = entity.Property(x => x.Interval).HasMaxLength(16).IsRequired();
        _ = entity.Property(x => x.ProviderPriceId).HasMaxLength(PlanPrice.ProviderPriceIdMaxLength);
        _ = entity.Property(x => x.AppleProductId).HasMaxLength(PlanPrice.StoreProductIdMaxLength);
        _ = entity.Property(x => x.GoogleProductId).HasMaxLength(PlanPrice.StoreProductIdMaxLength);
        _ = entity.HasIndex(x => new { x.PlanId, x.Interval, x.ValidTo });

        // A Stripe price sells exactly one local price (ADR-0010).
        _ = entity.HasIndex(x => x.ProviderPriceId).IsUnique().HasFilter("[ProviderPriceId] IS NOT NULL");

        _ = entity.HasData(SeedData.Plans.Select(p => new
        {
            Id = p.PriceId,
            PlanId = p.Id,
            Currency = SeedData.Currency,
            AmountMinor = p.PriceMinor,
            Interval = "month",
            ProviderPriceId = (string?)null,
            ValidFrom = SeedData.At,
            ValidTo = (DateTime?)null,
        }));
    }
}

public class PlanEntitlementConfig : IEntityTypeConfiguration<PlanEntitlement>
{
    public void Configure(EntityTypeBuilder<PlanEntitlement> entity)
    {
        _ = entity.ToTable(nameof(PlanEntitlement), SubscriptionsContext.Schema);
        _ = entity.HasKey(x => new { x.PlanId, x.Key });
        _ = entity.Property(x => x.Key).HasMaxLength(64);
        _ = entity.Ignore(x => x.Setting);

        // A feature has Enabled and no limit; a limit has no Enabled. Enforced in the database as well (ADR-0010).
        _ = entity.ToTable(table => table.HasCheckConstraint("CK_PlanEntitlement_Kind",
            "([Kind] = 1 AND [Enabled] IS NOT NULL AND [LimitValue] IS NULL AND [IsUnlimited] = 0) OR " +
            "([Kind] = 2 AND [Enabled] IS NULL AND ([IsUnlimited] = 1 OR [LimitValue] IS NOT NULL) AND ([LimitValue] IS NULL OR [LimitValue] >= 0))"));

        _ = entity.HasData(SeedData.Plans.SelectMany(p => p.Entitlements.Select(e => new
        {
            PlanId = p.Id,
            e.Key,
            Kind = e.Value.Kind,
            Enabled = e.Value.Kind == Authorizations.Domain.Entitlements.EntitlementKind.Feature ? e.Value.Enabled : (bool?)null,
            LimitValue = e.Value.Kind == Authorizations.Domain.Entitlements.EntitlementKind.Limit ? e.Value.Limit : null,
            IsUnlimited = e.Value.Unlimited,
        })));
    }
}

public class PlanChangeLogEntryConfig : IEntityTypeConfiguration<PlanChangeLogEntry>
{
    public void Configure(EntityTypeBuilder<PlanChangeLogEntry> entity)
    {
        _ = entity.ToTable(nameof(PlanChangeLogEntry), SubscriptionsContext.Schema);
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.CatalogId).HasConversion(id => id.Value, value => PlanCatalogId.Load(value));
        _ = entity.Property(x => x.ActorName).HasMaxLength(PlanChangeLogEntry.ActorNameMaxLength);
        _ = entity.Property(x => x.Summary).HasMaxLength(PlanChangeLogEntry.SummaryMaxLength).IsRequired();
        _ = entity.HasIndex(x => x.Version);
    }
}

public class SubscriptionConfig : IEntityTypeConfiguration<Subscription>
{
    public void Configure(EntityTypeBuilder<Subscription> entity)
    {
        _ = entity.ToTable(nameof(Subscription), SubscriptionsContext.Schema);
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).HasConversion(id => id.Value, value => SubscriptionId.Load(value)).ValueGeneratedNever();

        // One subscription per billing owner, also across replicas.
        _ = entity.HasIndex(x => x.UserId).IsUnique();
        _ = entity.HasIndex(x => x.ProviderSubscriptionId).IsUnique().HasFilter("[ProviderSubscriptionId] IS NOT NULL");

        _ = entity.Property(x => x.PlanCode).HasMaxLength(Plan.CodeMaxLength).IsRequired();
        _ = entity.Property(x => x.ProviderCustomerId).HasMaxLength(Subscription.ProviderIdMaxLength);
        _ = entity.Property(x => x.ProviderSubscriptionId).HasMaxLength(Subscription.ProviderSubscriptionIdMaxLength);
        _ = entity.Property(x => x.ProviderPriceId).HasMaxLength(Subscription.ProviderIdMaxLength);
        _ = entity.Property(x => x.UpdatedAt).IsConcurrencyToken();

        _ = entity.Ignore(x => x.Events);
    }
}
