namespace Andor.Accounts.Application.Realtime;

/// <summary>
/// What changed in an account, as the screens care about it. The real-time push carries only these kinds: the clients
/// read the data again through REST, which stays the single source of truth (no ordering or merge on the client).
/// </summary>
public static class AccountChangeKinds
{
    public const string Movements = "movements";
    public const string CashFlow = "cashflow";
    public const string Categories = "categories";
    public const string PaymentMethods = "payment-methods";
    public const string Members = "members";
    public const string Account = "account";
    public const string Budget = "budget";

    /// <summary>
    /// The kinds a domain event of the module touches, by its type name (the Outbox/Service Bus subject). Empty when the
    /// event is of no interest to the screens.
    /// </summary>
    public static IReadOnlyList<string> Of(string eventName) => eventName switch
    {
        "AccountFinancialMovementAddedDomainEvent" or
        "AccountFinancialMovementEditedDomainEvent" or
        "AccountFinancialMovementRemovedDomainEvent" or
        "AccountFinancialMovementsImportedDomainEvent" or
        "AccountMovementAttachmentAddedDomainEvent" or
        "AccountMovementAttachmentRemovedDomainEvent" => [Movements],
        "AccountCategoryAddedDomainEvent" or
        "AccountSubCategoryAddedDomainEvent" or
        "AccountClassificationChangedDomainEvent" => [Categories],
        "AccountPaymentMethodAddedDomainEvent" => [PaymentMethods],
        "AccountMemberAddedDomainEvent" or
        "AccountMemberRemovedDomainEvent" or
        "AccountMemberInvitedDomainEvent" or
        "AccountMemberInviteAcceptedDomainEvent" or
        "AccountMemberInviteDeclinedDomainEvent" => [Members],
        "AccountDetailsUpdatedDomainEvent" or
        "AccountStartMonthSetDomainEvent" or
        "AccountOpeningBalanceSetDomainEvent" or
        "AccountDeletedDomainEvent" => [Account],
        _ when eventName.StartsWith("AnnualBudget", StringComparison.Ordinal) => [Budget],
        _ => [],
    };
}

/// <summary>Real-time pushes to the clients of an account (SignalR group <c>account:{id}</c>).</summary>
public interface IAccountRealtimeNotifier
{
    /// <param name="byUserId">Who made the change (the clients can tell "mine" from "someone else's"); null if unknown.</param>
    Task ChangedAsync(Guid accountId, IReadOnlyCollection<string> kinds, Guid? byUserId, CancellationToken cancellationToken);
}

/// <summary>Stand-in when no hub is wired (tests, tools): nothing is pushed.</summary>
public sealed class NoAccountRealtimeNotifier : IAccountRealtimeNotifier
{
    public Task ChangedAsync(Guid accountId, IReadOnlyCollection<string> kinds, Guid? byUserId, CancellationToken cancellationToken)
        => Task.CompletedTask;
}

public static class AccountRealtimeGroups
{
    public static string Account(Guid accountId) => $"account:{accountId}";
}
