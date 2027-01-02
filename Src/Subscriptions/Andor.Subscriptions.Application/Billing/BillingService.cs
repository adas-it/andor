using Akka.Actor;
using Akka.Hosting;
using Andor.Authorizations.Domain;
using Andor.Foundation.Contracts.Results;
using Andor.Subscriptions.Application.Actors;
using Andor.Subscriptions.Application.Commands;
using Andor.Subscriptions.Contracts.Responses;
using Andor.Subscriptions.Domain.Plans;
using Andor.Subscriptions.Domain.Repositories;
using Andor.Subscriptions.Domain.Subscriptions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Andor.Subscriptions.Application.Billing;

public enum WebhookOutcome
{
    /// <summary>The subscription was updated (or was already up to date).</summary>
    Processed,

    /// <summary>Same event id seen before; nothing done.</summary>
    Duplicate,

    /// <summary>Not about a subscription, or about a user/price this platform does not know; acknowledged.</summary>
    Ignored,

    /// <summary>Bad signature or payload: answered 400, the provider does not retry.</summary>
    Invalid,

    NotConfigured,

    /// <summary>Could not be applied now (e.g. the Stripe price is not linked to a plan yet): non-2xx, the provider retries.</summary>
    Retry,
}

public interface IBillingService
{
    /// <summary>
    /// Pays for a plan at the provider's hosted checkout. Without a subscription: a monthly subscription (no trial). With a
    /// running provider subscription that has no payment method yet (trial): a setup-mode checkout that adds the card.
    /// </summary>
    Task<ApplicationResult<BillingRedirectOutput?>> CheckoutAsync(ApplicationUser user, string? email, string planCode,
        CancellationToken cancellationToken, string? interval = null);

    Task<ApplicationResult<BillingRedirectOutput?>> PortalAsync(ApplicationUser user, CancellationToken cancellationToken);

    /// <summary>Starts the free trial (14 days, no card) at the provider. The local plan changes only by webhook.</summary>
    Task<ApplicationResult<TrialOutput?>> StartTrialAsync(ApplicationUser user, string? email, string planCode,
        CancellationToken cancellationToken, string? interval = null);

    /// <summary>The billing screens' view of the user's subscription; no data (204) without one.</summary>
    Task<ApplicationResult<MySubscriptionOutput?>> GetMySubscriptionAsync(ApplicationUser user, CancellationToken cancellationToken);

    Task<ApplicationResult<ChangePlanPreviewOutput?>> PreviewChangePlanAsync(ApplicationUser user, string planCode,
        CancellationToken cancellationToken);

    Task<ApplicationResult<MySubscriptionOutput?>> ChangePlanAsync(ApplicationUser user, string planCode,
        CancellationToken cancellationToken);

    Task<ApplicationResult<MySubscriptionOutput?>> CancelAsync(ApplicationUser user, string reason, string? comment,
        CancellationToken cancellationToken);

    Task<ApplicationResult<MySubscriptionOutput?>> RetentionAsync(ApplicationUser user, string offer,
        CancellationToken cancellationToken);

    Task<ApplicationResult<MySubscriptionOutput?>> ResumeAsync(ApplicationUser user, CancellationToken cancellationToken);

    Task<WebhookOutcome> HandleWebhookAsync(string payload, string? signature, CancellationToken cancellationToken);

    /// <summary>The caller's own invoices (only the paying user has a customer); empty without one. Cached 60 s.</summary>
    Task<ApplicationResult<IReadOnlyList<ProviderInvoiceItem>?>> MyInvoicesAsync(ApplicationUser user, int take, CancellationToken cancellationToken);
}

/// <summary>Values accepted by the billing endpoints and the provider values they map to.</summary>
public static class BillingValues
{
    public const int TrialDays = 14;

    public static readonly TimeSpan PauseDuration = TimeSpan.FromDays(91);

    public static readonly TimeSpan DetailsCacheDuration = TimeSpan.FromSeconds(45);

    public const string OfferDiscount = "discount";
    public const string OfferPause = "pause";

    public const string KindUpgrade = "upgrade";
    public const string KindDowngrade = "downgrade";
    public const string KindCancel = "cancel";

    /// <summary>Cancel-screen reasons → Stripe <c>cancellation_details.feedback</c>.</summary>
    public static readonly IReadOnlyDictionary<string, string> CancellationFeedback = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["too_expensive"] = "too_expensive",
        ["low_usage"] = "unused",
        ["missing_features"] = "missing_features",
        ["other"] = "other",
    };

    public static string StatusOf(SubscriptionStatus status) => status switch
    {
        SubscriptionStatus.Active => "active",
        SubscriptionStatus.Trialing => "trialing",
        SubscriptionStatus.PastDue => "past_due",
        SubscriptionStatus.Canceled => "canceled",
        SubscriptionStatus.Incomplete => "incomplete",
        _ => "expired",
    };

    public static string NameOf(BillingProvider provider) => provider switch
    {
        BillingProvider.Stripe => "stripe",
        BillingProvider.Apple => "apple",
        BillingProvider.Google => "google",
        _ => "manual",
    };

    public static decimal Major(long amountMinor) => amountMinor / 100m;
}

/// <summary>
/// Online payments (ADR-0010, phase 5). The user pays at the provider's hosted pages; the subscription here only changes
/// from webhooks, and each webhook re-reads the subscription from the provider, so events that arrive late, twice or
/// out of order cannot leave an old state behind. Endpoints that change the subscription at the provider (trial, plan
/// change, cancel, retention, resume) never change the local plan: the resulting webhook does.
/// </summary>
public sealed class BillingService(
    IPaymentProvider provider,
    IBillingStore store,
    IPlanCatalogRepository catalogs,
    ISubscriptionRepository subscriptions,
    ActorRegistry registry,
    TimeProvider clock,
    IMemoryCache cache,
    ILogger<BillingService> logger) : IBillingService
{
    /// <summary>Acting user of commands that come from the billing provider.</summary>
    public static readonly ApplicationUser System = new(Guid.Empty, "system", true, "");

    private readonly IActorRef _manager = registry.Get<SubscriptionManagerActor>();

    private DateTime UtcNow => clock.GetUtcNow().UtcDateTime;

    public async Task<ApplicationResult<BillingRedirectOutput?>> CheckoutAsync(ApplicationUser user, string? email,
        string planCode, CancellationToken cancellationToken, string? interval = null)
    {
        if (!provider.IsConfigured)
        {
            return Fail<BillingRedirectOutput>(SubscriptionErrors.BillingNotConfigured(), "Online payments are not available yet.");
        }

        var (plan, price, planError) = await FindPurchasableAsync(planCode, interval, cancellationToken);
        if (plan is null || price is null)
        {
            return Fail<BillingRedirectOutput>(planError!.Value.Template, planError.Value.Detail);
        }

        var current = await subscriptions.GetByUserAsync(user.UserId, cancellationToken);
        if (current is { Provider: BillingProvider.Stripe, ProviderSubscriptionId: { } subscriptionId } && current.IsRunning(UtcNow))
        {
            // A trial (or any running subscription without a card) gets the card through a setup-mode checkout; the plan
            // chosen there replaces the trial plan without proration. A paying subscription changes plan on screen 08.
            var details = await GetDetailsAsync(subscriptionId, cancellationToken);
            if (details is null || details.PaymentMethod is not null
                || details.Status is not (SubscriptionStatus.Trialing or SubscriptionStatus.Active))
            {
                return Fail<BillingRedirectOutput>(SubscriptionErrors.AlreadySubscribed(),
                    "You already pay for a plan; change it in the subscription settings.");
            }

            var setupUrl = await provider.CreateSetupCheckoutSessionAsync(
                new SetupCheckoutRequest(user.UserId, current.ProviderCustomerId!, subscriptionId, plan.Code, plan.Currency),
                cancellationToken);
            return ApplicationResult<BillingRedirectOutput?>.Success(Data: new BillingRedirectOutput(setupUrl));
        }

        if (current is not null && current.IsRunning(UtcNow))
        {
            // A manual grant still running: buying would charge on top of it.
            return Fail<BillingRedirectOutput>(SubscriptionErrors.AlreadySubscribed(), "There is already a running subscription.");
        }

        var customerId = await EnsureCustomerAsync(user, email, cancellationToken);
        var url = await provider.CreateCheckoutSessionAsync(
            new CheckoutRequest(user.UserId, customerId, price.ProviderPriceId!, plan.Code), cancellationToken);
        return ApplicationResult<BillingRedirectOutput?>.Success(Data: new BillingRedirectOutput(url));
    }

    public async Task<ApplicationResult<IReadOnlyList<ProviderInvoiceItem>?>> MyInvoicesAsync(ApplicationUser user, int take,
        CancellationToken cancellationToken)
    {
        take = Math.Clamp(take, 1, 24);
        var customerId = provider.IsConfigured ? await store.GetCustomerIdAsync(user.UserId, cancellationToken) : null;
        if (customerId is null)
        {
            return ApplicationResult<IReadOnlyList<ProviderInvoiceItem>?>.Success(Data: []);
        }

        var key = $"billing:invoices:{customerId}:{take}";
        if (!cache.TryGetValue(key, out IReadOnlyList<ProviderInvoiceItem>? invoices) || invoices is null)
        {
            invoices = await provider.ListInvoicesAsync(customerId, take, cancellationToken);
            cache.Set(key, invoices, TimeSpan.FromSeconds(60));
        }

        return ApplicationResult<IReadOnlyList<ProviderInvoiceItem>?>.Success(Data: invoices);
    }

    public async Task<ApplicationResult<BillingRedirectOutput?>> PortalAsync(ApplicationUser user,
        CancellationToken cancellationToken)
    {
        if (!provider.IsConfigured)
        {
            return Fail<BillingRedirectOutput>(SubscriptionErrors.BillingNotConfigured(), "Online payments are not available yet.");
        }

        var customerId = await store.GetCustomerIdAsync(user.UserId, cancellationToken);
        if (customerId is null)
        {
            return Fail<BillingRedirectOutput>(SubscriptionErrors.NoBillingAccount(), "Buy a plan first.");
        }

        var url = await provider.CreatePortalSessionAsync(customerId, cancellationToken);
        return ApplicationResult<BillingRedirectOutput?>.Success(Data: new BillingRedirectOutput(url));
    }

    public async Task<ApplicationResult<TrialOutput?>> StartTrialAsync(ApplicationUser user, string? email, string planCode,
        CancellationToken cancellationToken, string? interval = null)
    {
        if (!provider.IsConfigured)
        {
            return Fail<TrialOutput>(SubscriptionErrors.BillingNotConfigured(), "Online payments are not available yet.");
        }

        var (plan, price, planError) = await FindPurchasableAsync(planCode, interval, cancellationToken);
        if (plan is null || price is null)
        {
            return Fail<TrialOutput>(planError!.Value.Template, planError.Value.Detail);
        }

        var current = await subscriptions.GetByUserAsync(user.UserId, cancellationToken);
        if (current is not null && current.IsRunning(UtcNow))
        {
            return Fail<TrialOutput>(SubscriptionErrors.AlreadySubscribed(), "There is already a running subscription.");
        }

        if (current?.TrialEndsAt is not null || await store.HasUsedTrialAsync(user.UserId, cancellationToken))
        {
            return Fail<TrialOutput>(SubscriptionErrors.TrialAlreadyUsed(), "The free trial can be used once.");
        }

        var customerId = await EnsureCustomerAsync(user, email, cancellationToken);
        _ = await provider.CreateTrialSubscriptionAsync(
            new TrialRequest(user.UserId, customerId, price.ProviderPriceId!, plan.Code, BillingValues.TrialDays),
            cancellationToken);
        await store.MarkTrialStartedAsync(user.UserId, cancellationToken);

        return ApplicationResult<TrialOutput?>.Success(Data: new TrialOutput(plan.Code, "pending"));
    }

    public async Task<ApplicationResult<MySubscriptionOutput?>> GetMySubscriptionAsync(ApplicationUser user,
        CancellationToken cancellationToken)
    {
        var local = await subscriptions.GetByUserAsync(user.UserId, cancellationToken);
        if (local is null)
        {
            return ApplicationResult<MySubscriptionOutput?>.Success();
        }

        var details = local is { Provider: BillingProvider.Stripe, ProviderSubscriptionId: { } id } && provider.IsConfigured
            ? await GetDetailsAsync(id, cancellationToken)
            : null;
        var catalog = await catalogs.GetAsync(cancellationToken);
        return ApplicationResult<MySubscriptionOutput?>.Success(Data: ToOutput(local, details, catalog));
    }

    public async Task<ApplicationResult<ChangePlanPreviewOutput?>> PreviewChangePlanAsync(ApplicationUser user, string planCode,
        CancellationToken cancellationToken)
    {
        var (context, error) = await LoadRunningAsync(user, cancellationToken);
        if (context is null)
        {
            return ApplicationResult<ChangePlanPreviewOutput?>.Failure([error!]);
        }

        var target = context.Catalog.Find(planCode);
        if (target is null)
        {
            return Fail<ChangePlanPreviewOutput>(SubscriptionErrors.PlanNotFound(), $"Plan '{planCode}' does not exist.");
        }

        var details = context.Details;
        var renewalDate = details.Status == SubscriptionStatus.Trialing ? details.TrialEnd ?? details.CurrentPeriodEnd : details.CurrentPeriodEnd;

        if (target.IsDefault)
        {
            return ApplicationResult<ChangePlanPreviewOutput?>.Success(Data: new ChangePlanPreviewOutput(
                target.Code, BillingValues.KindCancel, 0m, target.Currency, null, null, renewalDate));
        }

        if (!target.IsPurchasable)
        {
            return Fail<ChangePlanPreviewOutput>(SubscriptionErrors.PlanNotPurchasable(), $"Plan '{target.Code}' cannot be bought online.");
        }

        if (context.CurrentPlan.Code == target.Code)
        {
            return Fail<ChangePlanPreviewOutput>(SubscriptionErrors.SamePlan(), $"'{target.Code}' is the current plan.");
        }

        var nextAmount = BillingValues.Major(target.CurrentPrice.AmountMinor);
        if (details.Status == SubscriptionStatus.Trialing)
        {
            // During the trial the new plan applies now and is first charged when the trial ends.
            return ApplicationResult<ChangePlanPreviewOutput?>.Success(Data: new ChangePlanPreviewOutput(
                target.Code, IsUpgrade(context.CurrentPlan, target) ? BillingValues.KindUpgrade : BillingValues.KindDowngrade,
                0m, target.Currency, nextAmount, renewalDate, UtcNow));
        }

        if (IsUpgrade(context.CurrentPlan, target))
        {
            var preview = await provider.PreviewPriceChangeAsync(details.Id, details.ItemId, target.CurrentPrice.ProviderPriceId!,
                cancellationToken);
            return ApplicationResult<ChangePlanPreviewOutput?>.Success(Data: new ChangePlanPreviewOutput(
                target.Code, BillingValues.KindUpgrade, BillingValues.Major(preview.AmountDueTodayMinor),
                preview.Currency.ToUpperInvariant(), nextAmount, renewalDate, UtcNow));
        }

        return ApplicationResult<ChangePlanPreviewOutput?>.Success(Data: new ChangePlanPreviewOutput(
            target.Code, BillingValues.KindDowngrade, 0m, target.Currency, nextAmount, renewalDate, renewalDate));
    }

    public async Task<ApplicationResult<MySubscriptionOutput?>> ChangePlanAsync(ApplicationUser user, string planCode,
        CancellationToken cancellationToken)
    {
        var (context, error) = await LoadRunningAsync(user, cancellationToken);
        if (context is null)
        {
            return ApplicationResult<MySubscriptionOutput?>.Failure([error!]);
        }

        var target = context.Catalog.Find(planCode);
        if (target is null)
        {
            return Fail<MySubscriptionOutput>(SubscriptionErrors.PlanNotFound(), $"Plan '{planCode}' does not exist.");
        }

        var details = context.Details;
        if (target.IsDefault)
        {
            // To the free plan: the paid plan runs until the end of the period, then Stripe cancels it.
            await ReleaseScheduleAsync(details, cancellationToken);
            await provider.SetCancelAtPeriodEndAsync(details.Id, true, null, null, cancellationToken);
            return await RefreshedAsync(context, cancellationToken);
        }

        if (!target.IsPurchasable)
        {
            return Fail<MySubscriptionOutput>(SubscriptionErrors.PlanNotPurchasable(), $"Plan '{target.Code}' cannot be bought online.");
        }

        if (context.CurrentPlan.Code == target.Code)
        {
            // Choosing the current plan again undoes a pending downgrade or cancellation.
            if (details.ScheduleId is null && !details.CancelAtPeriodEnd)
            {
                return Fail<MySubscriptionOutput>(SubscriptionErrors.SamePlan(), $"'{target.Code}' is the current plan.");
            }

            await ReleaseScheduleAsync(details, cancellationToken);
            if (details.CancelAtPeriodEnd)
            {
                await provider.SetCancelAtPeriodEndAsync(details.Id, false, null, null, cancellationToken);
            }

            return await RefreshedAsync(context, cancellationToken);
        }

        if (details.CancelAtPeriodEnd)
        {
            await provider.SetCancelAtPeriodEndAsync(details.Id, false, null, null, cancellationToken);
        }

        if (details.Status == SubscriptionStatus.Trialing)
        {
            // Nothing was charged yet: during the trial any change applies now, without proration, and keeps the trial.
            await ReleaseScheduleAsync(details, cancellationToken);
            await provider.ChangePriceAsync(details.Id, target.CurrentPrice.ProviderPriceId!, prorate: false, cancellationToken);
        }
        else if (IsUpgrade(context.CurrentPlan, target))
        {
            await ReleaseScheduleAsync(details, cancellationToken);
            await provider.ChangePriceAsync(details.Id, target.CurrentPrice.ProviderPriceId!, prorate: true, cancellationToken);
        }
        else
        {
            await provider.SchedulePriceChangeAsync(details.Id, target.CurrentPrice.ProviderPriceId!, cancellationToken);
        }

        return await RefreshedAsync(context, cancellationToken);
    }

    public async Task<ApplicationResult<MySubscriptionOutput?>> CancelAsync(ApplicationUser user, string reason, string? comment,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reason) || !BillingValues.CancellationFeedback.TryGetValue(reason, out var feedback))
        {
            return Fail<MySubscriptionOutput>(SubscriptionErrors.InvalidCancellationReason(),
                "Reason must be too_expensive, low_usage, missing_features or other.");
        }

        var (context, error) = await LoadRunningAsync(user, cancellationToken);
        if (context is null)
        {
            return ApplicationResult<MySubscriptionOutput?>.Failure([error!]);
        }

        var trimmed = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (trimmed is { Length: > 500 })
        {
            trimmed = trimmed[..500];
        }

        await ReleaseScheduleAsync(context.Details, cancellationToken);
        await provider.SetCancelAtPeriodEndAsync(context.Details.Id, true, feedback, trimmed, cancellationToken);
        return await RefreshedAsync(context, cancellationToken);
    }

    public async Task<ApplicationResult<MySubscriptionOutput?>> RetentionAsync(ApplicationUser user, string offer,
        CancellationToken cancellationToken)
    {
        var (context, error) = await LoadRunningAsync(user, cancellationToken);
        if (context is null)
        {
            return ApplicationResult<MySubscriptionOutput?>.Failure([error!]);
        }

        if (!RetentionOffers(context.Details).Contains(offer, StringComparer.Ordinal))
        {
            return Fail<MySubscriptionOutput>(SubscriptionErrors.RetentionUnavailable(), $"Offer '{offer}' is not available.");
        }

        if (offer == BillingValues.OfferDiscount)
        {
            await provider.ApplyCouponAsync(context.Details.Id, provider.RetentionCouponId!, cancellationToken);
        }
        else
        {
            await provider.PauseCollectionAsync(context.Details.Id, UtcNow.Add(BillingValues.PauseDuration), cancellationToken);
        }

        // Accepting an offer keeps the subscription.
        if (context.Details.CancelAtPeriodEnd)
        {
            await provider.SetCancelAtPeriodEndAsync(context.Details.Id, false, null, null, cancellationToken);
        }

        return await RefreshedAsync(context, cancellationToken);
    }

    public async Task<ApplicationResult<MySubscriptionOutput?>> ResumeAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var (context, error) = await LoadRunningAsync(user, cancellationToken);
        if (context is null)
        {
            return ApplicationResult<MySubscriptionOutput?>.Failure([error!]);
        }

        if (context.Details.CancelAtPeriodEnd)
        {
            await provider.SetCancelAtPeriodEndAsync(context.Details.Id, false, null, null, cancellationToken);
        }

        if (context.Details.PauseResumesAt is not null)
        {
            await provider.ResumeCollectionAsync(context.Details.Id, cancellationToken);
        }

        return await RefreshedAsync(context, cancellationToken);
    }

    public async Task<WebhookOutcome> HandleWebhookAsync(string payload, string? signature, CancellationToken cancellationToken)
    {
        if (!provider.IsConfigured)
        {
            return WebhookOutcome.NotConfigured;
        }

        ProviderWebhookEvent webhook;
        try
        {
            webhook = provider.ParseWebhook(payload, signature);
        }
        catch (InvalidWebhookException ex)
        {
            logger.LogWarning(ex, "Rejected billing webhook: {Reason}", ex.Message);
            return WebhookOutcome.Invalid;
        }

        if (await store.IsProcessedAsync(webhook.Id, cancellationToken))
        {
            return WebhookOutcome.Duplicate;
        }

        var outcome = await ApplyAsync(webhook, cancellationToken);
        if (outcome != WebhookOutcome.Retry)
        {
            await store.MarkProcessedAsync(webhook.Id, webhook.Type, outcome.ToString(), cancellationToken);
        }

        return outcome;
    }

    private async Task<WebhookOutcome> ApplyAsync(ProviderWebhookEvent webhook, CancellationToken cancellationToken)
    {
        // checkout.session.completed links the customer to the user even before the subscription events arrive.
        if (Guid.TryParse(webhook.ClientReferenceId, out var referencedUser) && webhook.CustomerId is { } checkoutCustomer)
        {
            _ = await store.SaveCustomerAsync(referencedUser, checkoutCustomer, cancellationToken);
        }

        var subscriptionId = webhook.SubscriptionId;
        if (webhook.Type == "checkout.session.completed" && webhook.Mode == "setup" && webhook.ObjectId is { } sessionId)
        {
            var (completed, setupSubscriptionId) = await CompleteSetupAsync(sessionId, cancellationToken);
            if (completed is WebhookOutcome.Ignored or WebhookOutcome.Retry)
            {
                return completed;
            }

            subscriptionId ??= setupSubscriptionId;
        }

        if (subscriptionId is null)
        {
            return WebhookOutcome.Ignored;
        }

        cache.Remove(DetailsKey(subscriptionId));
        var subscription = await provider.GetSubscriptionAsync(subscriptionId, cancellationToken);
        if (subscription is null)
        {
            logger.LogWarning("Billing event {EventId} ({Type}) is about unknown subscription {SubscriptionId}",
                webhook.Id, webhook.Type, subscriptionId);
            return WebhookOutcome.Ignored;
        }

        var userId = subscription.UserId
                     ?? await store.FindUserByCustomerAsync(subscription.CustomerId, cancellationToken)
                     ?? (Guid.TryParse(webhook.ClientReferenceId, out var fromCheckout) ? fromCheckout : null);
        if (userId is null || userId == Guid.Empty)
        {
            logger.LogWarning("Billing subscription {SubscriptionId} belongs to no known user (customer {CustomerId})",
                subscription.Id, subscription.CustomerId);
            return WebhookOutcome.Ignored;
        }

        _ = await store.SaveCustomerAsync(userId.Value, subscription.CustomerId, cancellationToken);

        var catalog = await catalogs.GetAsync(cancellationToken);
        var plan = catalog?.FindByProviderPrice(subscription.PriceId);
        if (plan is null)
        {
            // Retried by the provider: an administrator can still link the price to a plan.
            logger.LogError("Stripe price {PriceId} of subscription {SubscriptionId} is not linked to any plan",
                subscription.PriceId, subscription.Id);
            return WebhookOutcome.Retry;
        }

        var reply = await _manager.Ask<ActorReply>(
            new SyncProviderSubscriptionCommand(userId.Value, subscription.ToState(), plan.Code, System, cancellationToken),
            TimeSpan.FromSeconds(30), cancellationToken);
        if (reply.Result.IsFailure)
        {
            logger.LogError("Billing subscription {SubscriptionId} could not be applied: {Errors}", subscription.Id,
                string.Join("; ", reply.Result.Errors.Select(e => e.Message)));
            return WebhookOutcome.Retry;
        }

        if (webhook.Type == "customer.subscription.trial_will_end" && subscription.Status == SubscriptionStatus.Trialing)
        {
            // Integration event through the Outbox: Communications e-mails "your trial ends in 3 days".
            var notified = await _manager.Ask<ActorReply>(
                new NotifyTrialWillEndCommand(userId.Value, System, cancellationToken), TimeSpan.FromSeconds(30), cancellationToken);
            if (notified.Result.IsFailure)
            {
                logger.LogWarning("Trial end of subscription {SubscriptionId} was not announced: {Errors}", subscription.Id,
                    string.Join("; ", notified.Result.Errors.Select(e => e.Message)));
            }
        }

        return WebhookOutcome.Processed;
    }

    /// <summary>
    /// A setup-mode checkout finished: the card becomes the subscription's default payment method and, when another plan
    /// was chosen on screen 05, the price changes without proration (the trial is still running).
    /// </summary>
    private async Task<(WebhookOutcome Outcome, string? SubscriptionId)> CompleteSetupAsync(string sessionId,
        CancellationToken cancellationToken)
    {
        var session = await provider.GetSetupSessionAsync(sessionId, cancellationToken);
        if (session?.SubscriptionId is null || session.PaymentMethodId is null)
        {
            logger.LogWarning("Setup checkout {SessionId} has no subscription or payment method", sessionId);
            return (WebhookOutcome.Ignored, null);
        }

        await provider.SetDefaultPaymentMethodAsync(session.SubscriptionId, session.PaymentMethodId, cancellationToken);

        var catalog = await catalogs.GetAsync(cancellationToken);
        var chosen = catalog?.Find(session.PlanCode);
        var details = await provider.GetSubscriptionDetailsAsync(session.SubscriptionId, cancellationToken);
        if (details is not null && chosen is { IsPurchasable: true }
            && chosen.CurrentPrice.ProviderPriceId != details.PriceId)
        {
            await provider.ChangePriceAsync(session.SubscriptionId, chosen.CurrentPrice.ProviderPriceId!, prorate: false,
                cancellationToken);
        }

        return (WebhookOutcome.Processed, session.SubscriptionId);
    }

    private sealed record RunningContext(Subscription Local, ProviderSubscriptionDetails Details, PlanCatalog Catalog, Plan CurrentPlan);

    /// <summary>The caller's running provider subscription, read fresh from the provider.</summary>
    private async Task<(RunningContext? Context, ErrorModel? Error)> LoadRunningAsync(ApplicationUser user,
        CancellationToken cancellationToken)
    {
        if (!provider.IsConfigured)
        {
            return (null, WithDetail(SubscriptionErrors.BillingNotConfigured(), "Online payments are not available yet."));
        }

        var local = await subscriptions.GetByUserAsync(user.UserId, cancellationToken);
        if (local is not { Provider: BillingProvider.Stripe, ProviderSubscriptionId: { } subscriptionId } || !local.IsRunning(UtcNow))
        {
            return (null, WithDetail(SubscriptionErrors.SubscriptionNotFound(), "There is no running paid subscription."));
        }

        cache.Remove(DetailsKey(subscriptionId));
        var details = await GetDetailsAsync(subscriptionId, cancellationToken);
        var catalog = await catalogs.GetAsync(cancellationToken);
        if (details is null || catalog is null)
        {
            return (null, WithDetail(SubscriptionErrors.SubscriptionNotFound(), "The subscription was not found at the provider."));
        }

        var currentPlan = catalog.FindByProviderPrice(details.PriceId) ?? catalog.Find(local.PlanCode) ?? catalog.DefaultPlan;
        return (new RunningContext(local, details, catalog, currentPlan), null);
    }

    private async Task<ApplicationResult<MySubscriptionOutput?>> RefreshedAsync(RunningContext context,
        CancellationToken cancellationToken)
    {
        cache.Remove(DetailsKey(context.Details.Id));
        var details = await GetDetailsAsync(context.Details.Id, cancellationToken) ?? context.Details;
        return ApplicationResult<MySubscriptionOutput?>.Success(Data: ToOutput(context.Local, details, context.Catalog));
    }

    private async Task<ProviderSubscriptionDetails?> GetDetailsAsync(string subscriptionId, CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(DetailsKey(subscriptionId), out ProviderSubscriptionDetails? cached))
        {
            return cached;
        }

        var details = await provider.GetSubscriptionDetailsAsync(subscriptionId, cancellationToken);
        if (details is not null)
        {
            cache.Set(DetailsKey(subscriptionId), details, BillingValues.DetailsCacheDuration);
        }

        return details;
    }

    private async Task ReleaseScheduleAsync(ProviderSubscriptionDetails details, CancellationToken cancellationToken)
    {
        if (details.ScheduleId is { } scheduleId)
        {
            await provider.ReleaseScheduleAsync(scheduleId, cancellationToken);
        }
    }

    private MySubscriptionOutput ToOutput(Subscription local, ProviderSubscriptionDetails? details, PlanCatalog? catalog)
    {
        var scheduled = details?.ScheduledPriceId is { } scheduledPrice ? catalog?.FindByProviderPrice(scheduledPrice)?.Code : null;
        var running = local.IsRunning(UtcNow);
        return new MySubscriptionOutput(
            local.PlanCode,
            BillingValues.StatusOf(local.Status),
            details?.TrialEnd ?? local.TrialEndsAt,
            details?.CurrentPeriodEnd ?? local.CurrentPeriodEnd,
            details?.CancelAtPeriodEnd ?? local.CancelAtPeriodEnd,
            details?.PauseResumesAt,
            details?.PaymentMethod is { } pm ? new PaymentMethodOutput(pm.Brand, pm.Last4) : null,
            details?.NextInvoice is { } invoice
                ? new NextInvoiceOutput(BillingValues.Major(invoice.AmountMinor), invoice.Currency.ToUpperInvariant(), invoice.Date)
                : null,
            scheduled,
            running && details is not null ? RetentionOffers(details) : [],
            BillingValues.NameOf(local.Provider));
    }

    /// <summary>Discount only with a configured coupon; pause only for a paying (not trialing) subscription that is not paused.</summary>
    private IReadOnlyList<string> RetentionOffers(ProviderSubscriptionDetails details)
    {
        var offers = new List<string>();
        if (!string.IsNullOrWhiteSpace(provider.RetentionCouponId))
        {
            offers.Add(BillingValues.OfferDiscount);
        }

        if (details is { Status: SubscriptionStatus.Active, PauseResumesAt: null })
        {
            offers.Add(BillingValues.OfferPause);
        }

        return offers;
    }

    private static bool IsUpgrade(Plan current, Plan target) => target.CurrentPrice.AmountMinor > current.CurrentPrice.AmountMinor;

    private async Task<(Plan? Plan, PlanPrice? Price, (ErrorModel Template, string Detail)? Error)> FindPurchasableAsync(
        string planCode, string? interval, CancellationToken cancellationToken)
    {
        var catalog = await catalogs.GetAsync(cancellationToken);
        var plan = catalog?.Find(planCode);
        if (plan is null)
        {
            return (null, null, (SubscriptionErrors.PlanNotFound(), $"Plan '{planCode}' does not exist."));
        }

        var price = plan.CurrentPriceFor(interval);
        return !plan.IsDefault && plan.IsActive && price?.ProviderPriceId is not null
            ? (plan, price, null)
            : (null, null, (SubscriptionErrors.PlanNotPurchasable(), $"Plan '{plan.Code}' cannot be bought online."));
    }

    private async Task<string> EnsureCustomerAsync(ApplicationUser user, string? email, CancellationToken cancellationToken)
        => await store.GetCustomerIdAsync(user.UserId, cancellationToken)
           ?? await store.SaveCustomerAsync(user.UserId,
               await provider.CreateCustomerAsync(user.UserId, email, cancellationToken), cancellationToken);

    private static string DetailsKey(string subscriptionId) => $"billing:subscription-details:{subscriptionId}";

    private static ErrorModel WithDetail(ErrorModel template, string detail) => new(template.Code, template.Message, detail);

    private static ApplicationResult<T?> Fail<T>(ErrorModel template, string detail) where T : class
        => ApplicationResult<T?>.Failure([WithDetail(template, detail)]);
}
