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
using Andor.Subscriptions.Domain.ValueObjects;
using Microsoft.Extensions.Logging;

namespace Andor.Subscriptions.Application.Billing;

public interface IStoreBillingService
{
    /// <summary>The products the app may sell to this user, and who already charges them, if anyone.</summary>
    Task<ApplicationResult<StoreCatalogOutput?>> GetCatalogAsync(ApplicationUser user, BillingProvider store,
        CancellationToken cancellationToken);

    /// <summary>Applies a purchase (or a restored one) made in the app, after reading it from the store.</summary>
    Task<ApplicationResult<MySubscriptionOutput?>> SubmitPurchaseAsync(ApplicationUser user, BillingProvider store, string token,
        CancellationToken cancellationToken);

    Task<WebhookOutcome> HandleNotificationAsync(BillingProvider store, string payload, string? authorization,
        CancellationToken cancellationToken);
}

/// <summary>
/// Plans bought inside the mobile app. Like Stripe's webhooks, a purchase or notification only says which subscription to
/// look at: the state always comes from the store, so a forged or late message cannot give or take a plan.
/// </summary>
public sealed class StoreBillingService(
    IEnumerable<IAppStore> stores,
    IPaymentProvider payments,
    IBillingService billing,
    IBillingStore events,
    IPlanCatalogRepository catalogs,
    ISubscriptionRepository subscriptions,
    ActorRegistry registry,
    TimeProvider clock,
    ILogger<StoreBillingService> logger) : IStoreBillingService
{
    private readonly IActorRef _manager = registry.Get<SubscriptionManagerActor>();

    private DateTime UtcNow => clock.GetUtcNow().UtcDateTime;

    public async Task<ApplicationResult<StoreCatalogOutput?>> GetCatalogAsync(ApplicationUser user, BillingProvider store,
        CancellationToken cancellationToken)
    {
        var current = await subscriptions.GetByUserAsync(user.UserId, cancellationToken);
        var blockedBy = current?.BlocksPurchaseFrom(store, UtcNow) == true ? BillingValues.NameOf(current.Provider) : null;
        var catalog = Find(store).IsConfigured ? await catalogs.GetAsync(cancellationToken) : null;

        var products = (catalog?.Plans ?? [])
            .Where(p => p is { IsActive: true, IsDefault: false })
            .OrderBy(p => p.SortOrder)
            .SelectMany(p => new[] { p.CurrentPrice, p.CurrentYearlyPrice }
                .Where(price => price?.StoreProductId(store) is not null)
                .Select(price => new StoreProductOutput(p.Code, p.Name, price!.Interval, price.StoreProductId(store)!)))
            .ToList();

        return ApplicationResult<StoreCatalogOutput?>.Success(Data: new StoreCatalogOutput(user.UserId, blockedBy, products));
    }

    public async Task<ApplicationResult<MySubscriptionOutput?>> SubmitPurchaseAsync(ApplicationUser user, BillingProvider store,
        string token, CancellationToken cancellationToken)
    {
        var appStore = Find(store);
        if (!appStore.IsConfigured)
        {
            return Fail(SubscriptionErrors.BillingNotConfigured(), "Purchases in the app are not available yet.");
        }

        var purchase = string.IsNullOrWhiteSpace(token) ? null : await appStore.GetSubscriptionAsync(token.Trim(), cancellationToken);
        if (purchase is null)
        {
            return Fail(SubscriptionErrors.StorePurchaseInvalid(), "The store does not know this purchase.");
        }

        // Another user signed in on the same phone: the purchase waits for its owner.
        var holder = await FindHolderAsync(store, purchase, cancellationToken);
        var owner = purchase.AccountToken ?? holder;
        if (owner is not null && owner != user.UserId)
        {
            return Fail(SubscriptionErrors.StorePurchaseOfAnotherUser(), "Sign in with the user who bought this subscription.");
        }

        var current = await subscriptions.GetByUserAsync(user.UserId, cancellationToken);
        if (!IsRunning(purchase) && !(current?.Provider == store && current.ProviderSubscriptionId == purchase.SubscriptionId))
        {
            return Fail(SubscriptionErrors.StorePurchaseInvalid(), "This store subscription has ended.");
        }

        if (current?.BlocksPurchaseFrom(store, UtcNow) == true)
        {
            // Not acknowledged, so Google refunds it; on the App Store the user cancels it in the system settings.
            logger.LogWarning("User {UserId} bought at {Store} while paying at {Provider}", user.UserId, store, current.Provider);
            return Fail(SubscriptionErrors.AlreadySubscribed(), $"The plan is already paid at {BillingValues.NameOf(current.Provider)}.");
        }

        var error = await ApplyAsync(appStore, purchase, user.UserId, holder, current, cancellationToken);
        return error is null
            ? await billing.GetMySubscriptionAsync(user, cancellationToken)
            : ApplicationResult<MySubscriptionOutput?>.Failure([error]);
    }

    public async Task<WebhookOutcome> HandleNotificationAsync(BillingProvider store, string payload, string? authorization,
        CancellationToken cancellationToken)
    {
        var appStore = Find(store);
        if (!appStore.IsConfigured)
        {
            return WebhookOutcome.NotConfigured;
        }

        StoreNotification notification;
        try
        {
            notification = await appStore.ParseNotificationAsync(payload, authorization, cancellationToken);
        }
        catch (InvalidWebhookException ex)
        {
            logger.LogWarning(ex, "Rejected {Store} notification: {Reason}", store, ex.Message);
            return WebhookOutcome.Invalid;
        }

        if (notification.Token is null)
        {
            return WebhookOutcome.Ignored;
        }

        var holder = await subscriptions.FindUserByProviderSubscriptionAsync(store, notification.Token, cancellationToken);
        if (holder is null && !notification.IsAuthenticated)
        {
            // Not applied yet: the app sends the purchase itself, and again on its next start if that failed.
            return WebhookOutcome.Ignored;
        }

        var eventId = $"{BillingValues.NameOf(store)}:{notification.Id}";
        if (await events.IsProcessedAsync(eventId, cancellationToken))
        {
            return WebhookOutcome.Duplicate;
        }

        var outcome = await ApplyNotificationAsync(appStore, notification.Token, holder, cancellationToken);
        if (outcome != WebhookOutcome.Retry)
        {
            await events.MarkProcessedAsync(eventId, notification.Type, outcome.ToString(), cancellationToken);
        }

        return outcome;
    }

    private async Task<WebhookOutcome> ApplyNotificationAsync(IAppStore appStore, string token, Guid? holder,
        CancellationToken cancellationToken)
    {
        var purchase = await appStore.GetSubscriptionAsync(token, cancellationToken);
        if (purchase is null)
        {
            return WebhookOutcome.Ignored;
        }

        holder ??= await FindHolderAsync(appStore.Provider, purchase, cancellationToken);
        var userId = purchase.AccountToken ?? holder;
        if (userId is null)
        {
            logger.LogWarning("{Store} subscription of product {ProductId} belongs to no known user", appStore.Provider, purchase.ProductId);
            return WebhookOutcome.Ignored;
        }

        var current = await subscriptions.GetByUserAsync(userId.Value, cancellationToken);
        if ((current is null && !IsRunning(purchase)) || current?.BlocksPurchaseFrom(appStore.Provider, UtcNow) == true)
        {
            return WebhookOutcome.Ignored;
        }

        return await ApplyAsync(appStore, purchase, userId.Value, holder, current, cancellationToken) is null
            ? WebhookOutcome.Processed
            : WebhookOutcome.Retry;
    }

    /// <summary>Gives <paramref name="userId"/> the plan of the purchase. Returns the error, or null when applied.</summary>
    private async Task<ErrorModel?> ApplyAsync(IAppStore appStore, StoreSubscription purchase, Guid userId, Guid? holder,
        Subscription? current, CancellationToken cancellationToken)
    {
        var store = appStore.Provider;
        var plan = (await catalogs.GetAsync(cancellationToken))?.FindByStoreProduct(store, purchase.ProductId);
        if (plan is null)
        {
            // Tried again by the store and by the app: an administrator can still link the product to a plan.
            logger.LogError("{Store} product {ProductId} is not linked to any plan", store, purchase.ProductId);
            return WithDetail(SubscriptionErrors.PlanNotPurchasable(), $"Product '{purchase.ProductId}' is not linked to a plan.");
        }

        if (holder is { } previous && previous != userId)
        {
            // The same store account subscribed before for another user; the store reuses the id.
            var released = await AskAsync(new ReleaseProviderSubscriptionCommand(previous, BillingService.System, cancellationToken), cancellationToken);
            if (released.Result.IsFailure)
            {
                return WithDetail(SubscriptionErrors.StorePurchaseOfAnotherUser(), "Sign in with the user who bought this subscription.");
            }
        }

        if (IsRunning(purchase) && payments.IsConfigured && current is { Provider: BillingProvider.Stripe, ProviderSubscriptionId: { } trialId }
            && current.IsRunning(UtcNow))
        {
            // Only a Stripe trial gets here. It ends by itself, but with a card added it would start to charge. Done first:
            // if Stripe fails, nothing was applied and the app sends the purchase again.
            await payments.SetCancelAtPeriodEndAsync(trialId, true, null, null, cancellationToken);
        }

        var reply = await AskAsync(new SyncProviderSubscriptionCommand(userId, purchase.ToState(store), plan.Code,
            BillingService.System, cancellationToken), cancellationToken);
        if (reply.Result.IsFailure)
        {
            logger.LogError("{Store} subscription of user {UserId} could not be applied: {Errors}", store, userId,
                string.Join("; ", reply.Result.Errors.Select(e => e.Message)));
            return WithDetail(SubscriptionErrors.Validation(), "The purchase could not be applied.");
        }

        if (purchase.NeedsAcknowledgement && IsRunning(purchase))
        {
            await appStore.AcknowledgeAsync(purchase, cancellationToken);
        }

        return null;
    }

    private async Task<Guid?> FindHolderAsync(BillingProvider store, StoreSubscription purchase, CancellationToken cancellationToken)
        => await subscriptions.FindUserByProviderSubscriptionAsync(store, purchase.SubscriptionId, cancellationToken)
           ?? (purchase.LinkedSubscriptionId is { } linked
               ? await subscriptions.FindUserByProviderSubscriptionAsync(store, linked, cancellationToken)
               : null);

    private Task<ActorReply> AskAsync(ISubscriptionCommand command, CancellationToken cancellationToken)
        => _manager.Ask<ActorReply>(command, TimeSpan.FromSeconds(30), cancellationToken);

    private bool IsRunning(StoreSubscription purchase)
        => purchase.Status is SubscriptionStatus.Active or SubscriptionStatus.Trialing or SubscriptionStatus.PastDue
           && (purchase.CurrentPeriodEnd is null || purchase.CurrentPeriodEnd + Subscription.RenewalGrace > UtcNow);

    private IAppStore Find(BillingProvider store) => stores.Single(s => s.Provider == store);

    private static ErrorModel WithDetail(ErrorModel template, string detail) => new(template.Code, template.Message, detail);

    private static ApplicationResult<MySubscriptionOutput?> Fail(ErrorModel template, string detail)
        => ApplicationResult<MySubscriptionOutput?>.Failure([WithDetail(template, detail)]);
}
