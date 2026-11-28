using Akka.Actor;
using Akka.Hosting;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Contracts.Results;
using Andor.Subscriptions.Application.Actors;
using Andor.Subscriptions.Application.Billing;
using Andor.Subscriptions.Application.Commands;
using Andor.Subscriptions.Contracts.Requests;
using Andor.Subscriptions.Contracts.Responses;
using Andor.Subscriptions.Domain.Plans;
using Andor.Subscriptions.Domain.Repositories;
using Andor.Subscriptions.Domain.Subscriptions;

namespace Andor.Subscriptions.Application.Services;

public interface IPlanCatalogService
{
    Task<ApplicationResult<PlanCatalogOutput?>> GetAsync(CancellationToken cancellationToken);

    /// <summary>Active plans in display order, for the public pricing page.</summary>
    Task<ApplicationResult<IReadOnlyList<PublicPlanOutput>?>> GetPublicAsync(CancellationToken cancellationToken);

    Task<ApplicationResult<PlanCatalogOutput?>> UpdateAsync(UpdatePlanCatalogInput input, string? actorName,
        ApplicationUser user, CancellationToken cancellationToken);

    Task<ApplicationResult<IReadOnlyList<PlanChangeOutput>?>> GetChangeLogAsync(int take, CancellationToken cancellationToken);
}

public interface ISubscriptionService
{
    Task<ApplicationResult<EntitlementsOutput?>> GetEntitlementsAsync(Guid userId, CancellationToken cancellationToken);

    Task<ApplicationResult<EntitlementsOutput?>> GrantAsync(Guid userId, GrantSubscriptionInput input, ApplicationUser user,
        CancellationToken cancellationToken);

    Task<ApplicationResult<EntitlementsOutput?>> CancelAsync(Guid userId, ApplicationUser user, CancellationToken cancellationToken);
}

internal static class ActorAsk
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
}

public sealed class PlanCatalogService(
    ActorRegistry registry,
    IPlanCatalogRepository catalogs,
    ISubscriptionRepository subscriptions,
    TimeProvider clock,
    IPaymentProvider provider) : IPlanCatalogService
{
    private readonly IActorRef _manager = registry.Get<PlanCatalogManagerActor>();

    public async Task<ApplicationResult<PlanCatalogOutput?>> GetAsync(CancellationToken cancellationToken)
    {
        var catalog = await catalogs.GetAsync(cancellationToken);
        return catalog is null
            ? ApplicationResult<PlanCatalogOutput?>.Failure([SubscriptionErrors.CatalogNotFound()])
            : await ToOutputAsync(catalog, cancellationToken);
    }

    /// <summary>Reads the cached catalog (see the repository), so anonymous traffic does not reach the database.</summary>
    public async Task<ApplicationResult<IReadOnlyList<PublicPlanOutput>?>> GetPublicAsync(CancellationToken cancellationToken)
    {
        var catalog = await catalogs.GetAsync(cancellationToken);
        return catalog is null
            ? ApplicationResult<IReadOnlyList<PublicPlanOutput>?>.Failure([SubscriptionErrors.CatalogNotFound()])
            : ApplicationResult<IReadOnlyList<PublicPlanOutput>?>.Success(Data: catalog.Plans
                .Where(p => p.IsActive)
                .OrderBy(p => p.SortOrder)
                .Select(p => p.ToPublicOutput())
                .ToList());
    }

    public async Task<ApplicationResult<PlanCatalogOutput?>> UpdateAsync(UpdatePlanCatalogInput input, string? actorName,
        ApplicationUser user, CancellationToken cancellationToken)
    {
        var response = ApplicationResult<PlanCatalogOutput?>.Success();
        var updates = new List<PlanUpdate>();

        foreach (var plan in input.Plans ?? [])
        {
            if (!TryToMinor(plan.MonthlyPrice, out var minor))
            {
                response.AddError(new ErrorModel(SubscriptionErrors.Validation().Code, SubscriptionErrors.Validation().Message,
                    $"{plan.Code}: the price must have at most two decimals."));
                continue;
            }

            var settings = new Dictionary<string, EntitlementSetting>(StringComparer.Ordinal);
            foreach (var (key, enabled) in plan.Features ?? new Dictionary<string, bool>())
            {
                settings[key] = EntitlementSetting.Feature(enabled);
            }

            foreach (var (key, limit) in plan.Limits ?? new Dictionary<string, LimitInput>())
            {
                settings[key] = new EntitlementSetting(EntitlementKind.Limit, Limit: limit.Value, Unlimited: limit.Unlimited);
            }

            updates.Add(new PlanUpdate(plan.Code, plan.Name, plan.IsActive, minor, settings, plan.ProviderPriceId));
        }

        if (response.IsFailure)
        {
            return response;
        }

        await CheckProviderPricesAsync(updates, response, cancellationToken);
        if (response.IsFailure)
        {
            return response;
        }

        var reply = await _manager.Ask<ActorReply>(
            new UpdatePlanCatalogCommand(input.Version, updates, actorName, user, cancellationToken),
            ActorAsk.Timeout, cancellationToken);

        if (reply.Result.IsFailure)
        {
            return HandleSubscriptionResult.Handle(reply.Result, response);
        }

        return await ToOutputAsync((PlanCatalog)reply.Aggregate!, cancellationToken);
    }

    public async Task<ApplicationResult<IReadOnlyList<PlanChangeOutput>?>> GetChangeLogAsync(int take,
        CancellationToken cancellationToken)
    {
        var entries = await catalogs.GetChangeLogAsync(Math.Clamp(take, 1, 200), cancellationToken);
        return ApplicationResult<IReadOnlyList<PlanChangeOutput>?>.Success(Data: entries.Select(e => e.ToOutput()).ToList());
    }

    private async Task<ApplicationResult<PlanCatalogOutput?>> ToOutputAsync(PlanCatalog catalog, CancellationToken cancellationToken)
    {
        var running = await subscriptions.CountRunningByPlanAsync(clock.GetUtcNow().UtcDateTime, cancellationToken);
        return ApplicationResult<PlanCatalogOutput?>.Success(Data: catalog.ToOutput(running));
    }

    /// <summary>
    /// A newly linked Stripe price must exist and sell exactly the local price (amount, currency, monthly): otherwise
    /// users would be charged something else than the plans screen shows. Checked here because it needs the provider.
    /// </summary>
    private async Task CheckProviderPricesAsync(IReadOnlyList<PlanUpdate> updates, ApplicationResult<PlanCatalogOutput?> response,
        CancellationToken cancellationToken)
    {
        var catalog = await catalogs.GetAsync(cancellationToken);
        foreach (var update in updates)
        {
            var plan = catalog?.Find(update.Code);
            if (plan is null)
            {
                continue;
            }

            var target = update.TargetProviderPriceId(plan.CurrentPrice);
            if (target is null || target == plan.CurrentPrice.ProviderPriceId && update.MonthlyPriceMinor == plan.CurrentPrice.AmountMinor)
            {
                continue;
            }

            if (!provider.IsConfigured)
            {
                AddMismatch(response, $"{plan.Code}: online payments are not configured, so Stripe prices cannot be checked.");
                continue;
            }

            var price = await provider.GetPriceAsync(target, cancellationToken);
            var problem = price switch
            {
                null => $"Stripe price {target} does not exist.",
                { Active: false } => $"Stripe price {target} is archived.",
                _ when !string.Equals(price.Currency, plan.Currency, StringComparison.OrdinalIgnoreCase)
                    => $"Stripe price {target} is in {price.Currency.ToUpperInvariant()}, the plan in {plan.Currency}.",
                _ when price.Interval != "month" || price.IntervalCount != 1 => $"Stripe price {target} is not charged monthly.",
                _ when price.AmountMinor != update.MonthlyPriceMinor
                    => $"Stripe price {target} charges {(price.AmountMinor ?? 0) / 100m:0.00}, the plan {update.MonthlyPriceMinor / 100m:0.00}.",
                _ => null,
            };

            if (problem is not null)
            {
                AddMismatch(response, $"{plan.Code}: {problem}");
            }
        }
    }

    private static void AddMismatch(ApplicationResult<PlanCatalogOutput?> response, string detail)
    {
        var template = SubscriptionErrors.ProviderPriceMismatch();
        response.AddError(new ErrorModel(template.Code, template.Message, detail));
    }

    private static bool TryToMinor(decimal amount, out long minor)
    {
        minor = 0;
        if (decimal.Round(amount, 2) != amount)
        {
            return false;
        }

        minor = (long)(amount * 100);
        return true;
    }
}

public sealed class SubscriptionService(
    ActorRegistry registry,
    IPlanCatalogRepository catalogs,
    ISubscriptionRepository subscriptions,
    TimeProvider clock) : ISubscriptionService
{
    private readonly IActorRef _manager = registry.Get<SubscriptionManagerActor>();

    public async Task<ApplicationResult<EntitlementsOutput?>> GetEntitlementsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var catalog = await catalogs.GetAsync(cancellationToken);
        if (catalog is null)
        {
            return ApplicationResult<EntitlementsOutput?>.Failure([SubscriptionErrors.CatalogNotFound()]);
        }

        var subscription = await subscriptions.GetByUserAsync(userId, cancellationToken);
        return ApplicationResult<EntitlementsOutput?>.Success(Data:
            EffectivePlan.Resolve(userId, subscription, catalog, clock.GetUtcNow().UtcDateTime).ToOutput());
    }

    public Task<ApplicationResult<EntitlementsOutput?>> GrantAsync(Guid userId, GrantSubscriptionInput input,
        ApplicationUser user, CancellationToken cancellationToken)
        => SendAsync(new GrantSubscriptionCommand(userId, input.PlanCode, input.CurrentPeriodEnd, user, cancellationToken));

    public Task<ApplicationResult<EntitlementsOutput?>> CancelAsync(Guid userId, ApplicationUser user,
        CancellationToken cancellationToken)
        => SendAsync(new CancelSubscriptionCommand(userId, user, cancellationToken));

    private async Task<ApplicationResult<EntitlementsOutput?>> SendAsync(ISubscriptionCommand command)
    {
        var reply = await _manager.Ask<ActorReply>(command, ActorAsk.Timeout, command.CancellationToken);
        if (reply.Result.IsFailure)
        {
            return HandleSubscriptionResult.Handle(reply.Result, ApplicationResult<EntitlementsOutput?>.Success());
        }

        return await GetEntitlementsAsync(command.Id, command.CancellationToken);
    }
}
