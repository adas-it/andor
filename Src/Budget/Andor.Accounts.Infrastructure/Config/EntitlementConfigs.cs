using Andor.Accounts.Application.Entitlements;
using Andor.Authorizations.Domain.Permissions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure.Config;

public class BillingOwnerSubscriptionConfig : IEntityTypeConfiguration<BillingOwnerSubscription>
{
    public void Configure(EntityTypeBuilder<BillingOwnerSubscription> entity)
    {
        _ = entity.ToTable(nameof(BillingOwnerSubscription), "Accounts");
        _ = entity.HasKey(x => x.UserId);
        _ = entity.Property(x => x.UserId).ValueGeneratedNever();
        _ = entity.Property(x => x.PlanCode).HasMaxLength(32).IsRequired();
        _ = entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
    }
}

public class PlanEntitlementsSnapshotConfig : IEntityTypeConfiguration<PlanEntitlementsSnapshot>
{
    public void Configure(EntityTypeBuilder<PlanEntitlementsSnapshot> entity)
    {
        _ = entity.ToTable(nameof(PlanEntitlementsSnapshot), "Accounts");
        _ = entity.HasKey(x => x.PlanCode);
        _ = entity.Property(x => x.PlanCode).HasMaxLength(32);
        _ = entity.Property(x => x.Name).HasMaxLength(64).IsRequired();
        _ = entity.Property(x => x.FeaturesJson).IsRequired();
        _ = entity.Property(x => x.LimitsJson).IsRequired();
    }
}

public class AccountRolePermissionConfig : IEntityTypeConfiguration<AccountRolePermission>
{
    public void Configure(EntityTypeBuilder<AccountRolePermission> entity)
    {
        _ = entity.ToTable(nameof(AccountRolePermission), "Accounts");
        _ = entity.HasKey(x => new { x.Role, x.Permission });
        _ = entity.Property(x => x.Role).HasMaxLength(32);
        _ = entity.Property(x => x.Permission).HasMaxLength(64);

        // Initial matrix (ADR-0010): today's behavior plus the prototype. The Owner row is implicit (always everything).
        _ = entity.HasData(AccountRoles.DefaultPermissions
            .Where(r => !AccountRoles.IsLocked(r.Key))
            .SelectMany(r => r.Value.Order(StringComparer.Ordinal)
                .Select(p => new AccountRolePermission { Role = r.Key, Permission = p })));
    }
}

public class AccountRoleChangeConfig : IEntityTypeConfiguration<AccountRoleChange>
{
    public void Configure(EntityTypeBuilder<AccountRoleChange> entity)
    {
        _ = entity.ToTable(nameof(AccountRoleChange), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.Role).HasMaxLength(32).IsRequired();
        _ = entity.Property(x => x.ActorName).HasMaxLength(128);
        _ = entity.Property(x => x.Added).HasMaxLength(2000);
        _ = entity.Property(x => x.Removed).HasMaxLength(2000);
        _ = entity.HasIndex(x => x.ChangedAt);
    }
}
