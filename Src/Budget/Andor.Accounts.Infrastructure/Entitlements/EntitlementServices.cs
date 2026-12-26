using System.Text.Json;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Categories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.Invites;
using Andor.Accounts.Infrastructure.Context;
using Andor.Authorizations.Application;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Authorizations.Domain.Permissions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.Infrastructure.Entitlements;

/// <summary>Cache keys and lifetimes shared by the services below.</summary>
internal static class EntitlementCache
{
    /// <summary>
    /// Changes are removed from the cache at once on the instance that applies them; other replicas see them within
    /// this time (ADR-0010). Membership is never cached.
    /// </summary>
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(30);

    public const string Plans = "Accounts:Entitlements:Plans";

    public static string Owner(Guid userId) => $"Accounts:Entitlements:Owner:{userId}";

    public static string Role(string role) => $"Accounts:Roles:{role}";
}

/// <summary>Membership and role of a user in a budget, straight from the database (removals apply immediately).</summary>
public sealed class AccountAccessResolver(AccountsContext context) : IAccountAccessResolver
{
    public async Task<AccountAccess?> ResolveAsync(Guid accountId, Guid userId, CancellationToken cancellationToken)
    {
        var id = AccountId.Load(accountId);
        var row = await context.Set<Account>().AsNoTracking()
            .Where(a => a.Id == id)
            .SelectMany(a => a.Members.Where(m => m.UserId == userId),
                (a, m) => new { m.PermissionType, a.BillingOwnerUserId })
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : new AccountAccess(accountId, userId, row.PermissionType.Name, row.BillingOwnerUserId);
    }
}

/// <summary>Role → permission matrix from the database, cached per role.</summary>
public sealed class PermissionService(AccountsContext context, IMemoryCache cache) : IPermissionService
{
    public async Task<bool> HasPermissionAsync(string role, string permission, CancellationToken cancellationToken)
        => (await GetPermissionsAsync(role, cancellationToken)).Contains(permission);

    public async Task<IReadOnlySet<string>> GetPermissionsAsync(string role, CancellationToken cancellationToken)
    {
        // The Owner always has everything (locked row of the screen), even if the table were edited by hand.
        if (AccountRoles.IsLocked(role))
        {
            return AccountRoles.DefaultPermissions[AccountRoles.Owner];
        }

        if (cache.TryGetValue(EntitlementCache.Role(role), out IReadOnlySet<string>? cached) && cached is not null)
        {
            return cached;
        }

        var permissions = (await context.Set<AccountRolePermission>().AsNoTracking()
                .Where(p => p.Role == role)
                .Select(p => p.Permission)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);

        cache.Set(EntitlementCache.Role(role), (IReadOnlySet<string>)permissions, EntitlementCache.Duration);
        return permissions;
    }

    /// <summary>Replaces the permissions of an editable role.</summary>
    public async Task ReplaceAsync(string role, IReadOnlySet<string> permissions, CancellationToken cancellationToken)
    {
        var set = context.Set<AccountRolePermission>();
        set.RemoveRange(await set.Where(p => p.Role == role).ToListAsync(cancellationToken));
        set.AddRange(permissions.Select(p => new AccountRolePermission { Role = role, Permission = p }));
        await context.SaveChangesAsync(cancellationToken);
        cache.Remove(EntitlementCache.Role(role));
    }
}

/// <summary>
/// Effective entitlements of a billing owner from the local copies (ADR-0010). Without a copy of the plans (Subscriptions
/// has not published yet) everything is off / zero: the service fails closed.
/// </summary>
public sealed class EntitlementService(AccountsContext context, IMemoryCache cache, TimeProvider clock,
    ILogger<EntitlementService> logger) : IEntitlementService
{
    public async Task<EffectiveEntitlements> GetForBillingOwnerAsync(Guid billingOwnerId, CancellationToken cancellationToken)
    {
        var key = EntitlementCache.Owner(billingOwnerId);
        if (cache.TryGetValue(key, out EffectiveEntitlements? cached) && cached is not null)
        {
            return cached;
        }

        var plans = await PlansAsync(cancellationToken);
        var subscription = await context.Set<BillingOwnerSubscription>().AsNoTracking()
            .FirstOrDefaultAsync(s => s.UserId == billingOwnerId, cancellationToken);

        var running = subscription is not null
                      && BillingRules.IsRunning(subscription.Status, subscription.CurrentPeriodEnd, clock.GetUtcNow().UtcDateTime);
        var plan = (running ? plans.FirstOrDefault(p => p.PlanCode == subscription!.PlanCode) : null)
                   ?? plans.FirstOrDefault(p => p.IsDefault);

        EffectiveEntitlements result;
        if (plan is null)
        {
            logger.LogWarning("No plan entitlements received from Subscriptions yet; failing closed for {BillingOwnerId}.", billingOwnerId);
            result = new EffectiveEntitlements(billingOwnerId, "unknown", "Unknown", Values(null), IsResolved: false);
        }
        else
        {
            result = new EffectiveEntitlements(billingOwnerId, plan.PlanCode, plan.Name, Values(plan));
        }

        // Expiry of a period is not an event: keep the cache short enough to notice it.
        cache.Set(key, result, EntitlementCache.Duration);
        return result;
    }

    private async Task<IReadOnlyList<PlanEntitlementsSnapshot>> PlansAsync(CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(EntitlementCache.Plans, out IReadOnlyList<PlanEntitlementsSnapshot>? cached) && cached is not null)
        {
            return cached;
        }

        IReadOnlyList<PlanEntitlementsSnapshot> plans = await context.Set<PlanEntitlementsSnapshot>().AsNoTracking()
            .ToListAsync(cancellationToken);
        cache.Set(EntitlementCache.Plans, plans, EntitlementCache.Duration);
        return plans;
    }

    /// <summary>Every catalog key gets a value; what is missing from the plan has the value the catalog gives it.</summary>
    private static IReadOnlyDictionary<string, EntitlementValue> Values(PlanEntitlementsSnapshot? plan)
    {
        var features = plan is null ? [] : JsonSerializer.Deserialize<Dictionary<string, bool>>(plan.FeaturesJson) ?? [];
        var limits = plan is null ? [] : JsonSerializer.Deserialize<Dictionary<string, long?>>(plan.LimitsJson) ?? [];

        EntitlementValue ValueOf(EntitlementDefinition definition)
        {
            if (definition.Kind == EntitlementKind.Feature)
            {
                return new FeatureValue(features.GetValueOrDefault(definition.Key));
            }

            return limits.TryGetValue(definition.Key, out var max) ? new LimitValue(max) : definition.MissingValue;
        }

        return EntitlementCatalog.All.ToDictionary(
            d => d.Key,
            ValueOf,
            StringComparer.Ordinal);
    }
}

/// <summary>Writes Subscriptions events into the local copies.</summary>
public sealed class EntitlementsProjection(AccountsContext context, IMemoryCache cache) : IEntitlementsProjection
{
    public async Task ApplyPlanCatalogAsync(int catalogVersion, IReadOnlyList<PlanSnapshotInput> plans,
        CancellationToken cancellationToken)
    {
        var set = context.Set<PlanEntitlementsSnapshot>();
        var existing = await set.ToListAsync(cancellationToken);
        if (existing.Count > 0 && existing.Max(p => p.CatalogVersion) > catalogVersion)
        {
            return;
        }

        set.RemoveRange(existing);
        set.AddRange(plans.Select(p => new PlanEntitlementsSnapshot
        {
            PlanCode = p.Code,
            Name = p.Name,
            IsDefault = p.IsDefault,
            CatalogVersion = catalogVersion,
            FeaturesJson = JsonSerializer.Serialize(p.Features),
            LimitsJson = JsonSerializer.Serialize(p.Limits),
        }));

        await context.SaveChangesAsync(cancellationToken);
        cache.Remove(EntitlementCache.Plans);
        // Every billing owner's cached result depends on the plans; they expire within EntitlementCache.Duration.
        if (cache is MemoryCache memory)
        {
            memory.Compact(1.0);
        }
    }

    public async Task ApplySubscriptionAsync(Guid billingOwnerId, string planCode, string status, DateTime? currentPeriodEnd,
        DateTime eventDate, CancellationToken cancellationToken)
    {
        var set = context.Set<BillingOwnerSubscription>();
        var row = await set.FirstOrDefaultAsync(s => s.UserId == billingOwnerId, cancellationToken);
        if (row is not null && row.EventDate > eventDate)
        {
            return;
        }

        if (row is null)
        {
            row = new BillingOwnerSubscription { UserId = billingOwnerId };
            set.Add(row);
        }

        row.PlanCode = planCode;
        row.Status = status;
        row.CurrentPeriodEnd = currentPeriodEnd;
        row.EventDate = eventDate;

        await context.SaveChangesAsync(cancellationToken);
        cache.Remove(EntitlementCache.Owner(billingOwnerId));
    }
}

/// <summary>Counts what the quantitative limits measure. Lowered limits never delete anything: usage may exceed them.</summary>
public sealed class AccountUsageQueries(AccountsContext context) : IAccountUsageQueries
{
    public async Task<AccountUsage> GetAsync(Guid accountId, Guid billingOwnerId, DateTime utcNow, CancellationToken cancellationToken)
    {
        var id = AccountId.Load(accountId);
        var accounts = context.Set<Account>().AsNoTracking();

        var budgets = await accounts.LongCountAsync(a => a.BillingOwnerUserId == billingOwnerId && !a.IsDeleted, cancellationToken);
        var members = await accounts.Where(a => a.Id == id).SelectMany(a => a.Members).LongCountAsync(cancellationToken);
        var pendingInvites = await context.Set<Invite>().AsNoTracking()
            .LongCountAsync(i => i.AccountId == id && i.IsActive && !i.IsAccepted, cancellationToken);
        var customCategories = await context.Set<Category>().AsNoTracking()
            .LongCountAsync(c => c.Owner == id && !c.IsDeleted, cancellationToken);

        var monthStart = new DateTime(utcNow.Year, utcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var transactions = await context.Set<FinancialMovement>().AsNoTracking()
            .LongCountAsync(m => m.AccountId == id && !m.IsDeleted && m.Date >= monthStart && m.Date < monthStart.AddMonths(1),
                cancellationToken);

        return new AccountUsage(budgets, members + pendingInvites, customCategories, transactions);
    }

    public Task<long> CountTransactionsInMonthAsync(Guid accountId, DateTime date, CancellationToken cancellationToken)
        => TransactionCounts.InMonthAsync(context, accountId, date, cancellationToken);
}
