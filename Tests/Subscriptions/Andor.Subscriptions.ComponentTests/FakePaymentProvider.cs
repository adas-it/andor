using System.Collections.Concurrent;
using System.Text.Json;
using Andor.Subscriptions.Application.Billing;
using Andor.Subscriptions.Domain.Subscriptions;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>
/// Stand-in for Stripe. A webhook is a small JSON object (<c>id</c>, <c>type</c>, <c>subscription</c>, <c>customer</c>,
/// <c>client_reference_id</c>, <c>object_id</c>, <c>mode</c>) signed with <see cref="ValidSignature"/>; subscriptions are
/// read from <see cref="Subscriptions"/> like the real provider re-reads them from Stripe. Calls that change a subscription
/// update that state and are recorded, so tests can check what was asked of Stripe.
/// </summary>
public sealed class FakePaymentProvider : IPaymentProvider
{
    public const string ValidSignature = "t=1,v1=valid";

    public bool IsConfigured { get; set; } = true;

    public string? RetentionCouponId { get; set; }

    public ConcurrentDictionary<string, ProviderPrice> Prices { get; } = new();

    public ConcurrentDictionary<string, ProviderSubscription> Subscriptions { get; } = new();

    public ConcurrentDictionary<string, ProviderPaymentMethod> PaymentMethods { get; } = new();

    public ConcurrentDictionary<string, DateTime> PausedUntil { get; } = new();

    /// <summary>Pending price of a subscription schedule (downgrade at the period end).</summary>
    public ConcurrentDictionary<string, string> ScheduledPrices { get; } = new();

    public ConcurrentDictionary<string, ProviderSetupSession> SetupSessions { get; } = new();

    /// <summary>Invoices by customer id, newest first.</summary>
    public ConcurrentDictionary<string, List<ProviderInvoiceItem>> Invoices { get; } = new();

    public int InvoiceListCalls;

    public Task<IReadOnlyList<ProviderInvoiceItem>> ListInvoicesAsync(string customerId, int take, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref InvoiceListCalls);
        return Task.FromResult<IReadOnlyList<ProviderInvoiceItem>>(Invoices.GetValueOrDefault(customerId, []).Take(take).ToList());
    }

    public ConcurrentBag<Guid> CreatedCustomers { get; } = [];

    public ConcurrentBag<CheckoutRequest> Checkouts { get; } = [];

    public ConcurrentBag<SetupCheckoutRequest> SetupCheckouts { get; } = [];

    public ConcurrentBag<TrialRequest> Trials { get; } = [];

    public ConcurrentQueue<(string SubscriptionId, string PriceId, bool Prorate)> PriceChanges { get; } = new();

    public ConcurrentQueue<(string SubscriptionId, string Coupon)> Coupons { get; } = new();

    public ConcurrentQueue<(string SubscriptionId, bool Cancel, string? Feedback, string? Comment)> CancelRequests { get; } = new();

    public ConcurrentQueue<string> ReleasedSchedules { get; } = new();

    public int SubscriptionReads;

    public Task<ProviderPrice?> GetPriceAsync(string priceId, CancellationToken cancellationToken)
        => Task.FromResult(Prices.GetValueOrDefault(priceId));

    public Task<string> CreateCustomerAsync(Guid userId, string? email, CancellationToken cancellationToken)
    {
        CreatedCustomers.Add(userId);
        return Task.FromResult(CustomerOf(userId));
    }

    public static string CustomerOf(Guid userId) => $"cus_{userId:N}";

    public Task<string> CreateCheckoutSessionAsync(CheckoutRequest request, CancellationToken cancellationToken)
    {
        Checkouts.Add(request);
        return Task.FromResult($"https://checkout.stripe.test/{request.PriceId}");
    }

    public Task<string> CreateSetupCheckoutSessionAsync(SetupCheckoutRequest request, CancellationToken cancellationToken)
    {
        SetupCheckouts.Add(request);
        return Task.FromResult($"https://checkout.stripe.test/setup/{request.SubscriptionId}");
    }

    public Task<string> CreateTrialSubscriptionAsync(TrialRequest request, CancellationToken cancellationToken)
    {
        Trials.Add(request);
        var id = $"sub_trial_{request.UserId:N}";
        Subscriptions[id] = new ProviderSubscription(id, request.CustomerId, request.PriceId, SubscriptionStatus.Trialing,
            DateTime.UtcNow.AddDays(request.TrialDays), false, request.UserId, DateTime.UtcNow.AddDays(request.TrialDays));
        return Task.FromResult(id);
    }

    public Task<string> CreatePortalSessionAsync(string customerId, CancellationToken cancellationToken)
        => Task.FromResult($"https://billing.stripe.test/{customerId}");

    public ProviderWebhookEvent ParseWebhook(string payload, string? signature)
    {
        if (signature != ValidSignature)
        {
            throw new InvalidWebhookException("bad signature");
        }

        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;
        string? Read(string name) => root.TryGetProperty(name, out var value) ? value.GetString() : null;
        return new ProviderWebhookEvent(Read("id")!, Read("type")!, Read("subscription"), Read("customer"),
            Read("client_reference_id"), Read("object_id"), Read("mode"));
    }

    public Task<ProviderSubscription?> GetSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref SubscriptionReads);
        return Task.FromResult(Subscriptions.GetValueOrDefault(subscriptionId));
    }

    public Task<ProviderSubscriptionDetails?> GetSubscriptionDetailsAsync(string subscriptionId, CancellationToken cancellationToken)
    {
        if (!Subscriptions.TryGetValue(subscriptionId, out var s))
        {
            return Task.FromResult<ProviderSubscriptionDetails?>(null);
        }

        var price = Prices.GetValueOrDefault(s.PriceId);
        var invoice = s.CancelAtPeriodEnd || price is null
            ? null
            : new ProviderInvoice(price.AmountMinor ?? 0, price.Currency, s.CurrentPeriodEnd);
        var scheduled = ScheduledPrices.GetValueOrDefault(subscriptionId);
        return Task.FromResult<ProviderSubscriptionDetails?>(new ProviderSubscriptionDetails(
            s.Id, $"si_{s.Id}", s.PriceId, s.Status, s.TrialEnd, s.CurrentPeriodEnd, s.CancelAtPeriodEnd,
            PausedUntil.TryGetValue(subscriptionId, out var until) ? until : null,
            PaymentMethods.GetValueOrDefault(subscriptionId), invoice,
            scheduled is null ? null : $"sub_sched_{s.Id}", scheduled));
    }

    public Task<ProviderSetupSession?> GetSetupSessionAsync(string sessionId, CancellationToken cancellationToken)
        => Task.FromResult(SetupSessions.GetValueOrDefault(sessionId));

    public Task SetDefaultPaymentMethodAsync(string subscriptionId, string paymentMethodId, CancellationToken cancellationToken)
    {
        PaymentMethods[subscriptionId] = new ProviderPaymentMethod("visa", "4242");
        return Task.CompletedTask;
    }

    public Task ChangePriceAsync(string subscriptionId, string newPriceId, bool prorate, CancellationToken cancellationToken)
    {
        PriceChanges.Enqueue((subscriptionId, newPriceId, prorate));
        Subscriptions[subscriptionId] = Subscriptions[subscriptionId] with { PriceId = newPriceId };
        return Task.CompletedTask;
    }

    public Task SchedulePriceChangeAsync(string subscriptionId, string newPriceId, CancellationToken cancellationToken)
    {
        ScheduledPrices[subscriptionId] = newPriceId;
        return Task.CompletedTask;
    }

    public Task ReleaseScheduleAsync(string scheduleId, CancellationToken cancellationToken)
    {
        ReleasedSchedules.Enqueue(scheduleId);
        _ = ScheduledPrices.TryRemove(scheduleId.Replace("sub_sched_", "", StringComparison.Ordinal), out _);
        return Task.CompletedTask;
    }

    public Task<ProviderChangePreview> PreviewPriceChangeAsync(string subscriptionId, string itemId, string newPriceId,
        CancellationToken cancellationToken)
    {
        var current = Prices[Subscriptions[subscriptionId].PriceId].AmountMinor ?? 0;
        var target = Prices[newPriceId];
        return Task.FromResult(new ProviderChangePreview(Math.Max(0, (target.AmountMinor ?? 0) - current), target.Currency));
    }

    public Task SetCancelAtPeriodEndAsync(string subscriptionId, bool cancel, string? feedback, string? comment,
        CancellationToken cancellationToken)
    {
        CancelRequests.Enqueue((subscriptionId, cancel, feedback, comment));
        Subscriptions[subscriptionId] = Subscriptions[subscriptionId] with { CancelAtPeriodEnd = cancel };
        return Task.CompletedTask;
    }

    public Task ApplyCouponAsync(string subscriptionId, string couponId, CancellationToken cancellationToken)
    {
        Coupons.Enqueue((subscriptionId, couponId));
        return Task.CompletedTask;
    }

    public Task PauseCollectionAsync(string subscriptionId, DateTime resumesAt, CancellationToken cancellationToken)
    {
        PausedUntil[subscriptionId] = resumesAt;
        return Task.CompletedTask;
    }

    public Task ResumeCollectionAsync(string subscriptionId, CancellationToken cancellationToken)
    {
        _ = PausedUntil.TryRemove(subscriptionId, out _);
        return Task.CompletedTask;
    }
}
