using Andor.Subscriptions.Domain.Subscriptions;

namespace Andor.Subscriptions.Application.Billing;

/// <summary>
/// A store subscription as the store has it now. <see cref="SubscriptionId"/>: Apple's original transaction id (the same
/// through renewals and plan changes) or Google's purchase token (a plan change creates a new one, which points to the old
/// with <see cref="LinkedSubscriptionId"/>). <see cref="AccountToken"/> is the user id the app sent with the purchase.
/// </summary>
public sealed record StoreSubscription(
    string SubscriptionId,
    string ProductId,
    SubscriptionStatus Status,
    DateTime? CurrentPeriodEnd,
    bool CancelAtPeriodEnd,
    Guid? AccountToken,
    DateTime? TrialEnd = null,
    string? LinkedSubscriptionId = null,
    bool NeedsAcknowledgement = false)
{
    public ProviderSubscriptionState ToState(BillingProvider store)
        => new(SubscriptionId, null, ProductId, Status, CurrentPeriodEnd, CancelAtPeriodEnd, TrialEnd, store);
}

/// <summary>
/// What a store notification is about. Only ids are used: the state is always read from the store.
/// <see cref="Token"/> is null for notifications that are not about a subscription (e.g. a test).
/// <see cref="IsAuthenticated"/>: the sender was verified, so a subscription not seen before may be looked up too.
/// </summary>
public sealed record StoreNotification(string Id, string Type, string? Token, bool IsAuthenticated);

/// <summary>An app store (App Store or Google Play), behind a port so the rules are tested without it.</summary>
public interface IAppStore
{
    BillingProvider Provider { get; }

    /// <summary>False until the store's credentials are set; the app then shows no plans to buy.</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Reads the subscription from the store. <paramref name="token"/>: an App Store signed transaction or transaction id, or
    /// a Google Play purchase token. Null when the store does not know it or it is of another app; throws when the store
    /// cannot answer, so the caller tries again.
    /// </summary>
    Task<StoreSubscription?> GetSubscriptionAsync(string token, CancellationToken cancellationToken);

    /// <summary>Confirms to the store that the plan was delivered (Google refunds purchases not acknowledged in 3 days).</summary>
    Task AcknowledgeAsync(StoreSubscription subscription, CancellationToken cancellationToken);

    /// <summary>Reads a notification. Throws <see cref="InvalidWebhookException"/> when it is not one of this app.</summary>
    Task<StoreNotification> ParseNotificationAsync(string payload, string? authorization, CancellationToken cancellationToken);
}
