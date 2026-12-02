namespace Andor.Accounts.Contracts.Entitlements;

/// <summary>
/// <c>GET v1/account/{accountId}/usage</c> (spec plano-uso §2.1): the plan of the billing owner and every limit with its
/// use, for the "Plano e uso" screen and the limit notices (<c>useLimits</c>). Limits null = unlimited.
/// </summary>
public record AccountUsageOutput(
    UsageBillingOwnerOutput BillingOwner,
    UsagePlanOutput Plan,
    UsageSubscriptionOutput? Subscription,
    UsageAiOutput Ai,
    UsageStorageOutput Storage,
    UsageHistoryOutput History,
    IReadOnlyDictionary<string, UsageLimitOutput> Limits);

public record UsageBillingOwnerOutput(string UserId, string Name, bool IsMe);

public record UsagePlanOutput(string Code, string Name, bool IsDefault);

/// <summary><c>Status</c>: trialing | active | past_due | canceled… <c>CurrentPeriodEnd</c> is the trial end while trialing.</summary>
public record UsageSubscriptionOutput(string Status, DateTime? TrialEnd, DateTime? CurrentPeriodEnd);

/// <summary><c>Used</c>/<c>ByKind</c>: every account of the billing owner. <c>ByMember</c>: members of this account only.</summary>
public record UsageAiOutput(int Used, long? Limit, string RenewsOn, IReadOnlyList<UsageKindCountOutput> ByKind,
    IReadOnlyList<UsageMemberCountOutput> ByMember);

public record UsageKindCountOutput(string Kind, int Count);

public record UsageMemberCountOutput(string UserId, string Name, string Initials, int Count);

/// <summary><c>UsedMb</c>: every account of the billing owner. <c>ByKind</c>: this account (invoice | receipt | other).</summary>
public record UsageStorageOutput(decimal UsedMb, long? LimitMb, IReadOnlyList<UsageKindMbOutput> ByKind);

public record UsageKindMbOutput(string Kind, decimal Mb);

/// <summary><c>OldestVisible</c> "YYYY-MM" (null when unlimited); <c>HiddenMonths</c>: months with data older than that.</summary>
public record UsageHistoryOutput(long? LimitMonths, string? OldestVisible, int HiddenMonths);

/// <summary><c>Names</c>: the accounts (budgets.max) or members (members.max) counted.</summary>
public record UsageLimitOutput(long Used, long? Limit)
{
    public IReadOnlyList<string>? Names { get; init; }
}

/// <summary>"Ver maiores arquivos".</summary>
public record LargestAttachmentOutput(
    string Id,
    string FileName,
    string Kind,
    long SizeBytes,
    DateTime UploadedAt,
    string MovementId,
    string MovementName,
    DateTime MovementDate);
