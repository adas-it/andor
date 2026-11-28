namespace Andor.Accounts.Contracts.Entitlements;

public sealed record PlanSummaryOutput(string Code, string Name);

/// <summary>
/// What the caller may do in one budget (ADR-0010): their role and permissions, the plan of the budget's billing owner,
/// its features and limits, and the current usage. In <see cref="Limits"/>, <c>null</c> means unlimited. Usage may be
/// above a limit after a plan downgrade: existing data stays, only new resources are blocked.
/// </summary>
public sealed record AccountEntitlementsOutput(
    Guid AccountId,
    string Role,
    IReadOnlyList<string> Permissions,
    bool IsBillingOwner,
    PlanSummaryOutput Plan,
    IReadOnlyDictionary<string, bool> Features,
    IReadOnlyDictionary<string, long?> Limits,
    IReadOnlyDictionary<string, long> Usage);

public sealed record AccountRoleOutput(string Role, bool Locked, IReadOnlyList<string> Permissions);

public sealed record PermissionDefinitionOutput(string Key, string Area, string Action);

/// <summary>"Account roles" screen of the Admin Portal.</summary>
public sealed record AccountRolesOutput(IReadOnlyList<AccountRoleOutput> Roles, IReadOnlyList<PermissionDefinitionOutput> Permissions);

public sealed record UpdateAccountRoleInput(IReadOnlyList<string> Permissions);

public sealed record AccountRoleChangeOutput(DateTime ChangedAt, string Role, Guid ActorId, string? ActorName,
    IReadOnlyList<string> Added, IReadOnlyList<string> Removed);
