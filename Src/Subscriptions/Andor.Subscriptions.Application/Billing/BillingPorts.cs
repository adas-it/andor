using Andor.Subscriptions.Domain.Subscriptions;

namespace Andor.Subscriptions.Application.Billing;

/// <summary>A price as the billing provider has it, to check it matches the local plan price before linking.</summary>
public sealed record ProviderPrice(string Id, bool Active, string Currency, long? AmountMinor, string? Interval, long IntervalCount);

/// <summary>
/// What a verified webhook is about. Only identifiers are used: the state is always read from the provider.
/// <see cref="ObjectId"/> is the id of the event's object (e.g. the checkout session) and <see cref="Mode"/> the checkout
/// session mode (<c>subscription</c> or <c>setup</c>).
/// </summary>
public sealed record ProviderWebhookEvent(
    string Id,
    string Type,
    string? SubscriptionId,
    string? CustomerId,
    string? ClientReferenceId,
    string? ObjectId = null,
    string? Mode = null);

/// <summary>A subscription as the billing provider has it now. <see cref="UserId"/> comes from the metadata set at checkout.</summary>
public sealed record ProviderSubscription(
    string Id,
    string CustomerId,
    string PriceId,
    SubscriptionStatus Status,
    DateTime? CurrentPeriodEnd,
    bool CancelAtPeriodEnd,
    Guid? UserId,
    DateTime? TrialEnd = null)
{
    public ProviderSubscriptionState ToState()
        => new(Id, CustomerId, PriceId, Status, CurrentPeriodEnd, CancelAtPeriodEnd, TrialEnd);
}

public sealed record CheckoutRequest(Guid UserId, string CustomerId, string PriceId, string PlanCode);

/// <summary>A 14-day trial subscription without a payment method.</summary>
public sealed record TrialRequest(Guid UserId, string CustomerId, string PriceId, string PlanCode, int TrialDays);

/// <summary>Hosted checkout in setup mode: collects a card for an existing (trialing) subscription.</summary>
public sealed record SetupCheckoutRequest(Guid UserId, string CustomerId, string SubscriptionId, string PlanCode, string Currency);

public sealed record ProviderPaymentMethod(string Brand, string Last4);

/// <summary>One invoice of the customer (spec plano-uso §2.2). <c>Amount</c> in major units; <c>PdfUrl</c> = Stripe <c>invoice_pdf</c>.</summary>
public sealed record ProviderInvoiceItem(string Id, DateTime Date, string? Description, decimal Amount, string Currency, string Status, string? PdfUrl);

public sealed record ProviderInvoice(long AmountMinor, string Currency, DateTime? Date);

/// <summary>What the billing screens show about a provider subscription (read live, cached briefly by the caller).</summary>
public sealed record ProviderSubscriptionDetails(
    string Id,
    string ItemId,
    string PriceId,
    SubscriptionStatus Status,
    DateTime? TrialEnd,
    DateTime? CurrentPeriodEnd,
    bool CancelAtPeriodEnd,
    DateTime? PauseResumesAt,
    ProviderPaymentMethod? PaymentMethod,
    ProviderInvoice? NextInvoice,
    string? ScheduleId,
    string? ScheduledPriceId);

/// <summary>A completed setup-mode checkout session.</summary>
public sealed record ProviderSetupSession(string SessionId, string? SubscriptionId, string? PlanCode, string? PaymentMethodId, Guid? UserId);

/// <summary>Amount charged now for an immediate plan change, from the provider's invoice preview.</summary>
public sealed record ProviderChangePreview(long AmountDueTodayMinor, string Currency);

/// <summary>The signature of a webhook is missing or wrong (or the payload is not an event).</summary>
public sealed class InvalidWebhookException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The billing provider (Stripe), behind a port so the rules are tested without it. Implementations never create or
/// change prices: administrators create them at the provider and link them to plans.
/// </summary>
public interface IPaymentProvider
{
    /// <summary>False until the API key and webhook secret are set; billing endpoints then refuse politely.</summary>
    bool IsConfigured { get; }

    /// <summary>Coupon applied by the "discount" retention offer; null hides the offer.</summary>
    string? RetentionCouponId { get; }

    Task<ProviderPrice?> GetPriceAsync(string priceId, CancellationToken cancellationToken);

    /// <summary>Creates the provider customer of a user (idempotent per user at the provider).</summary>
    Task<string> CreateCustomerAsync(Guid userId, string? email, CancellationToken cancellationToken);

    /// <summary>Hosted checkout for a monthly subscription; returns the URL to send the browser to.</summary>
    Task<string> CreateCheckoutSessionAsync(CheckoutRequest request, CancellationToken cancellationToken);

    /// <summary>Hosted checkout in setup mode for a trialing subscription; returns the URL.</summary>
    Task<string> CreateSetupCheckoutSessionAsync(SetupCheckoutRequest request, CancellationToken cancellationToken);

    /// <summary>Creates a trialing subscription without a payment method; returns its id (idempotent per user).</summary>
    Task<string> CreateTrialSubscriptionAsync(TrialRequest request, CancellationToken cancellationToken);

    /// <summary>Hosted billing portal (change plan, payment method, cancel, invoices); returns its URL.</summary>
    Task<string> CreatePortalSessionAsync(string customerId, CancellationToken cancellationToken);

    /// <summary>Verifies the signature and reads the event. Throws <see cref="InvalidWebhookException"/>.</summary>
    ProviderWebhookEvent ParseWebhook(string payload, string? signature);

    Task<ProviderSubscription?> GetSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken);

    Task<ProviderSubscriptionDetails?> GetSubscriptionDetailsAsync(string subscriptionId, CancellationToken cancellationToken);

    Task<ProviderSetupSession?> GetSetupSessionAsync(string sessionId, CancellationToken cancellationToken);

    Task SetDefaultPaymentMethodAsync(string subscriptionId, string paymentMethodId, CancellationToken cancellationToken);

    /// <summary>Changes the price now: <paramref name="prorate"/> invoices the difference at once (<c>always_invoice</c>), otherwise <c>none</c>.</summary>
    Task ChangePriceAsync(string subscriptionId, string newPriceId, bool prorate, CancellationToken cancellationToken);

    /// <summary>Changes the price at the end of the current period (subscription schedule).</summary>
    Task SchedulePriceChangeAsync(string subscriptionId, string newPriceId, CancellationToken cancellationToken);

    /// <summary>Drops a pending scheduled change, keeping the subscription as it is.</summary>
    Task ReleaseScheduleAsync(string scheduleId, CancellationToken cancellationToken);

    Task<ProviderChangePreview> PreviewPriceChangeAsync(string subscriptionId, string itemId, string newPriceId,
        CancellationToken cancellationToken);

    /// <summary>Sets or clears <c>cancel_at_period_end</c>; <paramref name="feedback"/> is a Stripe cancellation feedback value.</summary>
    Task SetCancelAtPeriodEndAsync(string subscriptionId, bool cancel, string? feedback, string? comment,
        CancellationToken cancellationToken);

    Task ApplyCouponAsync(string subscriptionId, string couponId, CancellationToken cancellationToken);

    /// <summary>Pauses collection (invoices are voided) until <paramref name="resumesAt"/>.</summary>
    Task PauseCollectionAsync(string subscriptionId, DateTime resumesAt, CancellationToken cancellationToken);

    Task ResumeCollectionAsync(string subscriptionId, CancellationToken cancellationToken);

    /// <summary>The latest invoices of the customer, newest first.</summary>
    Task<IReadOnlyList<ProviderInvoiceItem>> ListInvoicesAsync(string customerId, int take, CancellationToken cancellationToken);
}

/// <summary>Provider customers of users and the webhook events already processed (idempotency).</summary>
public interface IBillingStore
{
    Task<string?> GetCustomerIdAsync(Guid userId, CancellationToken cancellationToken);

    Task<Guid?> FindUserByCustomerAsync(string customerId, CancellationToken cancellationToken);

    /// <summary>Keeps the first customer of a user; returns the one that is stored.</summary>
    Task<string> SaveCustomerAsync(Guid userId, string customerId, CancellationToken cancellationToken);

    /// <summary>True once a free trial was requested for the user (the trial is offered once per user).</summary>
    Task<bool> HasUsedTrialAsync(Guid userId, CancellationToken cancellationToken);

    Task MarkTrialStartedAsync(Guid userId, CancellationToken cancellationToken);

    Task<bool> IsProcessedAsync(string eventId, CancellationToken cancellationToken);

    /// <summary>Records a processed event; a concurrent duplicate is not an error.</summary>
    Task MarkProcessedAsync(string eventId, string type, string outcome, CancellationToken cancellationToken);
}
