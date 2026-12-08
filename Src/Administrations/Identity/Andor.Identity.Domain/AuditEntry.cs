namespace Andor.Identity.Domain;

/// <summary>
/// One immutable line of the audit trail: who did what to which target, when and with which outcome.
/// Entries never carry secrets (passwords, tokens, MFA secrets); <see cref="Details"/> holds a short, non-sensitive note.
/// </summary>
public sealed class AuditEntry
{
    public Guid Id { get; set; }

    /// <summary>UTC instant of the event.</summary>
    public DateTime OccurredAt { get; set; }

    /// <summary>One of <see cref="AuditCategories"/>.</summary>
    public string Category { get; set; } = "";

    /// <summary>One of <see cref="AuditActions"/>.</summary>
    public string Action { get; set; } = "";

    /// <summary>One of <see cref="AuditOutcomes"/>.</summary>
    public string Outcome { get; set; } = "";

    /// <summary>Account that performed the action; null for anonymous events such as a failed sign-in for an unknown name.</summary>
    public Guid? ActorId { get; set; }

    /// <summary>User name of the actor at the time of the event, kept so the line stays readable after the account is deleted.</summary>
    public string? ActorName { get; set; }

    /// <summary>Kind of object the action targeted, e.g. <c>user</c>, <c>group</c>, <c>external-provider</c>.</summary>
    public string? TargetType { get; set; }

    public string? TargetId { get; set; }

    public string? TargetName { get; set; }

    public string? Details { get; set; }
}

public static class AuditCategories
{
    public const string Authentication = "authentication";
    public const string Account = "account";
    public const string Group = "group";
    public const string ExternalProvider = "external-provider";

    public static readonly IReadOnlyList<string> All = [Authentication, Account, Group, ExternalProvider];
}

public static class AuditTargets
{
    public const string User = "user";
    public const string Group = "group";
    public const string ExternalProvider = "external-provider";
    public const string GroupMapping = "group-mapping";
}

public static class AuditOutcomes
{
    public const string Success = "success";
    public const string Failure = "failure";

    /// <summary>The caller was authenticated but not allowed to do it (for example an attempted privilege elevation).</summary>
    public const string Denied = "denied";

    public static readonly IReadOnlyList<string> All = [Success, Failure, Denied];
}

public static class AuditActions
{
    public const string SignInSucceeded = "sign-in.succeeded";
    public const string SignInFailed = "sign-in.failed";
    public const string AccountLocked = "account.locked";
    public const string ExternalSignInSucceeded = "sign-in.external.succeeded";
    public const string ExternalSignInDenied = "sign-in.external.denied";

    public const string UserCreated = "user.created";
    public const string UserPasswordReset = "user.password-reset";
    public const string UserPasswordChanged = "user.password-changed";
    public const string UserInitialPasswordSet = "user.initial-password-set";
    public const string UserPasswordResetRequested = "user.password-reset-requested";
    public const string UserPasswordRecovered = "user.password-recovered";
    public const string UserDisabled = "user.disabled";
    public const string UserEnabled = "user.enabled";
    public const string UserUnlocked = "user.unlocked";
    public const string UserMfaReset = "user.mfa-reset";

    public const string GroupMemberAdded = "group.member-added";
    public const string GroupMemberRemoved = "group.member-removed";

    public const string ProviderEnabled = "external-provider.enabled";
    public const string ProviderDisabled = "external-provider.disabled";
    public const string ProviderCreated = "external-provider.created";
    public const string ProviderUpdated = "external-provider.updated";
    public const string ProviderDeleted = "external-provider.deleted";
    public const string ProviderTested = "external-provider.tested";
    public const string MappingCreated = "external-provider.mapping-created";
    public const string MappingUpdated = "external-provider.mapping-updated";
    public const string MappingDeleted = "external-provider.mapping-deleted";
}
