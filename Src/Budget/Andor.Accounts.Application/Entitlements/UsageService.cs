using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Entitlements;
using Andor.Accounts.Domain.Ai;
using Andor.Accounts.Domain.Members;
using Andor.Authorizations.Application;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Entitlements;

/// <summary>Reads behind <c>GET .../usage</c>.</summary>
public interface IUsageQueries
{
    /// <summary>AI uses of the billing owner in the month (all accounts), by kind.</summary>
    Task<IReadOnlyList<(string Kind, int Count, long Credits)>> AiByKindAsync(Guid billingOwnerId, DateOnly month, CancellationToken cancellationToken);

    /// <summary>AI uses recorded in this account in the month, by user (null = before users were tracked).</summary>
    Task<IReadOnlyList<(Guid? UserId, int Count, long Credits)>> AiByUserAsync(Guid accountId, DateOnly month, CancellationToken cancellationToken);

    /// <summary>Attachment bytes of every account of the billing owner.</summary>
    Task<long> StorageBytesAsync(Guid billingOwnerId, CancellationToken cancellationToken);

    /// <summary>Attachment bytes of this account, by kind.</summary>
    Task<IReadOnlyList<(int Kind, long Bytes)>> StorageByKindAsync(Guid accountId, CancellationToken cancellationToken);

    Task<DateTime?> OldestMovementAsync(Guid accountId, CancellationToken cancellationToken);

    /// <summary>Names of the (not deleted) accounts the user pays for.</summary>
    Task<IReadOnlyList<string>> AccountNamesAsync(Guid billingOwnerId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Guid>> MemberIdsAsync(Guid accountId, CancellationToken cancellationToken);

    Task<(bool IsDefault, string? Name)> PlanAsync(string planCode, CancellationToken cancellationToken);

    Task<BillingOwnerSubscription?> SubscriptionAsync(Guid billingOwnerId, CancellationToken cancellationToken);

    Task<IReadOnlyList<LargestAttachmentOutput>> LargestAttachmentsAsync(Guid accountId, int take, CancellationToken cancellationToken);
}

public interface IUsageService
{
    Task<ApplicationResult<AccountUsageOutput?>> GetAsync(Guid accountId, CancellationToken cancellationToken);

    Task<ApplicationResult<IReadOnlyList<LargestAttachmentOutput>?>> LargestAttachmentsAsync(Guid accountId, int take,
        CancellationToken cancellationToken);
}

/// <summary>
/// Spec plano-uso §2.1: the single source of the plan, limits and use (the front's <c>useLimits</c>). AI and storage are
/// limits of the billing owner (all their accounts); history, members, transactions and categories are per account.
/// </summary>
public sealed class UsageService(
    IUsageQueries queries,
    IAccountUsageQueries counts,
    IEntitlementService entitlements,
    IMemberPermissions members,
    IMemberProfileRepository profiles,
    ICurrentUserService currentUser,
    TimeProvider clock) : IUsageService
{
    private const decimal Mb = 1024m * 1024m;

    private static string KindCode(int kind) => kind switch
    {
        1 => "invoice",
        2 => "receipt",
        _ => "other",
    };

    public async Task<ApplicationResult<AccountUsageOutput?>> GetAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var me = currentUser.GetCurrentUser().UserId;
        var access = await members.AccessAsync(accountId, me, cancellationToken);
        if (access is null)
        {
            return ApplicationResult<AccountUsageOutput?>.Failure([AccountErrors.AccountNotFound()]);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);
        var month = new DateOnly(today.Year, today.Month, 1);
        var owner = access.BillingOwnerId;
        var effective = await entitlements.GetForBillingOwnerAsync(owner, cancellationToken);
        long? Limit(string key) => effective.EnforceableLimit(key)?.Max;

        var plan = await queries.PlanAsync(effective.PlanCode, cancellationToken);
        var subscription = await queries.SubscriptionAsync(owner, cancellationToken);

        // AI
        var aiKinds = await queries.AiByKindAsync(owner, month, cancellationToken);
        var aiUsers = await queries.AiByUserAsync(accountId, month, cancellationToken);
        var memberIds = await queries.MemberIdsAsync(accountId, cancellationToken);
        var names = await profiles.GetManyAsync(memberIds.Append(owner).Distinct().ToList(), cancellationToken);
        var byMember = aiUsers
            .Where(x => x.UserId is { } id && memberIds.Contains(id))
            .Select(x => (Id: x.UserId!.Value, x.Count, x.Credits))
            .GroupBy(x => x.Id)
            .Select(g =>
            {
                var profile = names.GetValueOrDefault(g.Key);
                return new UsageMemberCountOutput(g.Key.ToString(), profile?.Name ?? MemberProfile.Unknown, profile?.Initials ?? "M",
                    g.Sum(x => x.Count), g.Sum(x => x.Credits));
            })
            .OrderByDescending(x => x.Credits).ThenByDescending(x => x.Count)
            .ToList();
        var credits = Limit(EntitlementCatalog.Limits.AiCreditsMonthly);
        var ai = new UsageAiOutput(aiKinds.Where(x => AiUsageKinds.Imports.Contains(x.Kind)).Sum(x => x.Count),
            credits is null ? Limit(EntitlementCatalog.Limits.AiImportsMonthly) : null, month.AddMonths(1).ToString("yyyy-MM-dd"),
            aiKinds.Select(x => new UsageKindCountOutput(x.Kind, x.Count, x.Credits)).OrderByDescending(x => x.Credits).ThenByDescending(x => x.Count).ToList(),
            byMember)
        {
            Credits = new UsageCreditsOutput(aiKinds.Sum(x => x.Credits), credits),
        };

        // storage
        var storageBytes = await queries.StorageBytesAsync(owner, cancellationToken);
        var byKind = (await queries.StorageByKindAsync(accountId, cancellationToken))
            .GroupBy(x => KindCode(x.Kind))
            .Select(g => new UsageKindMbOutput(g.Key, Math.Round(g.Sum(x => x.Bytes) / Mb, 1)))
            .ToList();
        var storage = new UsageStorageOutput(Math.Round(storageBytes / Mb, 1), Limit(EntitlementCatalog.Limits.AttachmentsStorageMb), byKind);

        // history
        var historyLimit = Limit(EntitlementCatalog.Limits.HistoryMonths);
        var window = effective.IsResolved ? HistoryWindow.Of(historyLimit, today) : HistoryWindow.Unlimited;
        var history = new UsageHistoryOutput(historyLimit, window.OldestVisible,
            window.HiddenMonths(await queries.OldestMovementAsync(accountId, cancellationToken)));

        // counted limits
        var used = await counts.GetAsync(accountId, owner, now, cancellationToken);
        var limits = new Dictionary<string, UsageLimitOutput>
        {
            [EntitlementCatalog.Limits.BudgetsMax] = new(used.Budgets, Limit(EntitlementCatalog.Limits.BudgetsMax))
            {
                Names = await queries.AccountNamesAsync(owner, cancellationToken),
            },
            [EntitlementCatalog.Limits.MembersMax] = new(used.Members, Limit(EntitlementCatalog.Limits.MembersMax))
            {
                Names = memberIds.Select(id => names.GetValueOrDefault(id)?.Name ?? MemberProfile.Unknown).ToList(),
            },
            [EntitlementCatalog.Limits.MonthlyTransactionsMax] = new(used.TransactionsThisMonth,
                Limit(EntitlementCatalog.Limits.MonthlyTransactionsMax)),
            [EntitlementCatalog.Limits.CustomCategoriesMax] = new(used.CustomCategories, Limit(EntitlementCatalog.Limits.CustomCategoriesMax)),
            [EntitlementCatalog.Limits.AssetsMax] = new(0, Limit(EntitlementCatalog.Limits.AssetsMax)),
            [EntitlementCatalog.Limits.GoalsMax] = new(0, Limit(EntitlementCatalog.Limits.GoalsMax)),
            [EntitlementCatalog.Limits.TasksMax] = new(0, Limit(EntitlementCatalog.Limits.TasksMax)),
        };

        var ownerProfile = names.GetValueOrDefault(owner);
        DateTime? trialEnd = subscription is not null
            && string.Equals(subscription.Status, "trialing", StringComparison.OrdinalIgnoreCase)
            ? subscription.CurrentPeriodEnd
            : null;
        var output = new AccountUsageOutput(
            new UsageBillingOwnerOutput(owner.ToString(), ownerProfile?.Name ?? MemberProfile.Unknown, owner == me),
            new UsagePlanOutput(effective.PlanCode, plan.Name ?? effective.PlanName, plan.IsDefault),
            subscription is null
                ? null
                : new UsageSubscriptionOutput(subscription.Status, trialEnd, subscription.CurrentPeriodEnd),
            ai, storage, history, limits);
        return ApplicationResult<AccountUsageOutput?>.Success(Data: output);
    }

    public async Task<ApplicationResult<IReadOnlyList<LargestAttachmentOutput>?>> LargestAttachmentsAsync(Guid accountId, int take,
        CancellationToken cancellationToken)
        => ApplicationResult<IReadOnlyList<LargestAttachmentOutput>?>.Success(
            Data: await queries.LargestAttachmentsAsync(accountId, Math.Clamp(take, 1, 100), cancellationToken));
}
