using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Subscriptions.Domain.Errors;
using Andor.Subscriptions.Domain.Events;
using Andor.Subscriptions.Domain.Subscriptions;
using Andor.Subscriptions.Domain.ValueObjects;

namespace Andor.Subscriptions.Domain.Plans;

/// <summary>Append-only record of one saved change set of the plan catalog.</summary>
public sealed class PlanChangeLogEntry
{
    public const int ActorNameMaxLength = 128;
    public const int SummaryMaxLength = 4000;

    private PlanChangeLogEntry()
    {
    }

    internal PlanChangeLogEntry(PlanCatalogId catalogId, int version, DateTime changedAt, Guid actorId, string? actorName, string summary)
    {
        Id = Guid.NewGuid();
        CatalogId = catalogId;
        Version = version;
        ChangedAt = changedAt;
        ActorId = actorId;
        ActorName = actorName is { Length: > ActorNameMaxLength } ? actorName[..ActorNameMaxLength] : actorName;
        Summary = summary.Length > SummaryMaxLength ? summary[..SummaryMaxLength] : summary;
    }

    public Guid Id { get; private set; }

    public PlanCatalogId CatalogId { get; private set; }

    public int Version { get; private set; }

    public DateTime ChangedAt { get; private set; }

    public Guid ActorId { get; private set; }

    public string? ActorName { get; private set; }

    public string Summary { get; private set; } = "";
}

/// <summary>
/// Every commercial plan with its prices and entitlements. The Admin Portal edits all plans in one screen and saves
/// them together, so the catalog is one aggregate with one <see cref="Version"/> (optimistic concurrency, ADR-0010).
/// </summary>
public sealed class PlanCatalog : AggregateRoot<PlanCatalogId>
{
    /// <summary>There is a single catalog.</summary>
    public static readonly PlanCatalogId DefaultId = PlanCatalogId.Load(Guid.Parse("5b8f0c2e-6a51-4c39-9a57-3f0b7d1e2a10"));

    private readonly List<Plan> _plans = [];
    private readonly List<PlanChangeLogEntry> _changeLog = [];

    private PlanCatalog()
    {
    }

    public int Version { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public string? UpdatedBy { get; private set; }

    public IReadOnlyCollection<Plan> Plans => _plans;

    /// <summary>New entries only; history is read through a query, never loaded with the aggregate.</summary>
    public IReadOnlyCollection<PlanChangeLogEntry> ChangeLog => _changeLog;

    public Plan DefaultPlan => _plans.Single(p => p.IsDefault);

    public static PlanCatalog Create(PlanCatalogId id, IEnumerable<Plan> plans, DateTime utcNow)
    {
        var catalog = new PlanCatalog { Id = id, Version = 1, UpdatedAt = utcNow };
        catalog._plans.AddRange(plans);
        return catalog;
    }

    /// <summary>Publishes the current state without changing it (service start), so consumers can catch up.</summary>
    public void PublishSnapshot() => RaiseDomainEvent(PlanCatalogChanged.From(this, [], Guid.Empty));

    public Plan? Find(string? code)
    {
        var normalized = Plan.NormalizeCode(code);
        return _plans.FirstOrDefault(p => p.Code == normalized);
    }

    /// <summary>The plan sold with a Stripe price, current or closed (old subscribers keep their price).</summary>
    public Plan? FindByProviderPrice(string? providerPriceId)
        => string.IsNullOrWhiteSpace(providerPriceId)
            ? null
            : _plans.FirstOrDefault(p => p.Prices.Any(price => price.ProviderPriceId == providerPriceId));

    /// <summary>The plan sold with an app store product, current or closed (old subscribers keep theirs). A Google
    /// <c>productId:basePlanId</c> also matches a price linked to the whole product.</summary>
    public Plan? FindByStoreProduct(BillingProvider store, string? productId)
    {
        if (string.IsNullOrWhiteSpace(productId))
        {
            return null;
        }

        return new[] { productId, productId.Split(':')[0] }
            .Select(id => _plans.FirstOrDefault(p => p.Prices.Any(price => price.StoreProductId(store) == id)))
            .FirstOrDefault(plan => plan is not null);
    }

    /// <summary>
    /// Validates every update first and applies nothing if one is wrong. A save with no real change keeps the version
    /// and raises no event. Lowering a limit never touches existing data: it only blocks new resources.
    /// </summary>
    public (DomainResult Result, IReadOnlyList<string> Changes) Update(
        int expectedVersion, IReadOnlyList<PlanUpdate> updates, Guid actorId, string? actorName, DateTime utcNow)
    {
        if (expectedVersion != Version)
        {
            return (Failure("version",
                $"The plans were changed by someone else (version {Version}). Reload and apply your changes again.",
                SubscriptionsErrorCodes.CatalogVersionConflict), []);
        }

        var errors = Validate(updates);
        if (errors.Count != 0)
        {
            return (DomainResult.Failure(errors: errors), []);
        }

        var changes = new List<string>();
        foreach (var update in updates)
        {
            changes.AddRange(Find(update.Code)!.Apply(update, utcNow));
        }

        if (changes.Count == 0)
        {
            return (DomainResult.Success(), changes);
        }

        Version++;
        UpdatedAt = utcNow;
        UpdatedBy = actorName;
        _changeLog.Add(new PlanChangeLogEntry(Id, Version, utcNow, actorId, actorName, string.Join("\n", changes)));
        RaiseDomainEvent(PlanCatalogChanged.From(this, updates.Select(u => Plan.NormalizeCode(u.Code)).Distinct().ToArray(), actorId));

        return (DomainResult.Success(), changes);
    }

    private List<Notification> Validate(IReadOnlyList<PlanUpdate> updates)
    {
        var errors = new List<Notification>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (updates.Count == 0)
        {
            errors.Add(new Notification("plans", "Nothing to save.", SubscriptionsErrorCodes.Validation));
        }

        foreach (var update in updates)
        {
            var plan = Find(update.Code);
            var code = Plan.NormalizeCode(update.Code);

            if (plan is null)
            {
                errors.Add(new Notification("code", $"Plan '{update.Code}' does not exist.", SubscriptionsErrorCodes.PlanNotFound));
                continue;
            }

            if (!seen.Add(code))
            {
                errors.Add(new Notification("code", $"Plan '{code}' appears more than once.", SubscriptionsErrorCodes.Validation));
            }

            var name = (update.Name ?? string.Empty).Trim();
            if (name.Length is < 2 or > Plan.NameMaxLength)
            {
                errors.Add(new Notification("name", $"{code}: the name must have between 2 and {Plan.NameMaxLength} characters.",
                    SubscriptionsErrorCodes.Validation));
            }

            if (update.MonthlyPriceMinor is < 0 or > Plan.MaxPriceMinor)
            {
                errors.Add(new Notification("monthlyPrice", $"{code}: the price is out of range.", SubscriptionsErrorCodes.Validation));
            }

            if (plan.IsDefault && update.MonthlyPriceMinor != 0)
            {
                errors.Add(new Notification("monthlyPrice", $"{code}: the default plan is always free.",
                    SubscriptionsErrorCodes.DefaultPlanRule));
            }

            if (plan.IsDefault && !update.IsActive)
            {
                errors.Add(new Notification("isActive", $"{code}: the default plan cannot be deactivated.",
                    SubscriptionsErrorCodes.DefaultPlanRule));
            }

            if (plan.IsDefault && update.TargetProviderPriceId(plan.CurrentPrice) is not null)
            {
                errors.Add(new Notification("providerPriceId", $"{code}: the default plan is not sold, so it has no Stripe price.",
                    SubscriptionsErrorCodes.DefaultPlanRule));
            }

            if (update.YearlyPriceMinor is < 0 or > Plan.MaxPriceMinor)
            {
                errors.Add(new Notification("yearlyPrice", $"{code}: the yearly price is out of range.", SubscriptionsErrorCodes.Validation));
            }

            if (plan.IsDefault && update.YearlyPriceMinor is > 0)
            {
                errors.Add(new Notification("yearlyPrice", $"{code}: the default plan is always free.",
                    SubscriptionsErrorCodes.DefaultPlanRule));
            }

            if (plan.IsDefault && update.TargetYearlyProviderPriceId(plan.CurrentYearlyPrice) is not null)
            {
                errors.Add(new Notification("yearlyProviderPriceId", $"{code}: the default plan is not sold, so it has no Stripe price.",
                    SubscriptionsErrorCodes.DefaultPlanRule));
            }

            if (ProviderPriceProblem(plan, update.TargetProviderPriceId(plan.CurrentPrice), plan.CurrentPrice, update.MonthlyPriceMinor) is { } priceProblem)
            {
                errors.Add(new Notification("providerPriceId", $"{code}: {priceProblem}", SubscriptionsErrorCodes.Validation));
            }

            if (update.YearlyPriceMinor is not null || update.YearlyProviderPriceId is not null)
            {
                var nextYearlyMinor = update.YearlyPriceMinor ?? plan.CurrentYearlyPrice?.AmountMinor ?? 0;
                if (ProviderPriceProblem(plan, update.TargetYearlyProviderPriceId(plan.CurrentYearlyPrice), plan.CurrentYearlyPrice, nextYearlyMinor) is { } yearlyPriceProblem)
                {
                    errors.Add(new Notification("yearlyProviderPriceId", $"{code}: {yearlyPriceProblem}", SubscriptionsErrorCodes.Validation));
                }
            }

            errors.AddRange(StoreProductProblems(plan, update)
                .Select(problem => new Notification("storeProductId", $"{code}: {problem}", SubscriptionsErrorCodes.Validation)));

            foreach (var (key, setting) in update.Entitlements)
            {
                if (setting.Problem(key) is { } problem)
                {
                    errors.Add(new Notification(key, $"{code}: {problem}", SubscriptionsErrorCodes.InvalidEntitlement));
                }
            }

            foreach (var key in EntitlementCatalog.All
                .Where(d => !update.Entitlements.ContainsKey(d.Key) && plan.Setting(d.Key) is null)
                .Select(d => d.Key))
            {
                errors.Add(new Notification(key, $"{code}: '{key}' must be configured.",
                    SubscriptionsErrorCodes.InvalidEntitlement));
            }
        }

        errors.AddRange(RepeatedStoreProducts(updates)
            .Select(id => new Notification("storeProductId", $"Store product '{id}' is linked more than once.", SubscriptionsErrorCodes.Validation)));
        return errors;
    }

    /// <summary>
    /// A store product sells one plan for one interval: linked to two, a purchase could give the wrong plan. Closed
    /// prices count, because their subscribers still renew with that product.
    /// </summary>
    private IEnumerable<string> StoreProductProblems(Plan plan, PlanUpdate update)
    {
        foreach (var (store, interval, target) in StoreTargets(plan, update))
        {
            if (target is null)
            {
                continue;
            }

            if (plan.IsDefault)
            {
                yield return "the default plan is not sold, so it has no store product.";
            }

            if (target.Length > PlanPrice.StoreProductIdMaxLength)
            {
                yield return "the store product id is too long.";
            }

            if (_plans.Any(p => p.Prices.Any(price => price.StoreProductId(store) == target && (p != plan || price.Interval != interval))))
            {
                yield return $"store product '{target}' is already linked to another plan or interval.";
            }
        }
    }

    private IEnumerable<string> RepeatedStoreProducts(IReadOnlyList<PlanUpdate> updates)
        => updates
            .Select(u => (Plan: Find(u.Code), Update: u))
            .Where(x => x.Plan is not null)
            .SelectMany(x => StoreTargets(x.Plan!, x.Update))
            .Where(x => x.Target is not null)
            .GroupBy(x => (x.Store, x.Target))
            .Where(g => g.Count() > 1)
            .Select(g => g.Key.Target!);

    private static IEnumerable<(BillingProvider Store, string Interval, string? Target)> StoreTargets(Plan plan, PlanUpdate update)
    {
        yield return (BillingProvider.Apple, PlanPrice.IntervalMonth, update.TargetAppleProductId(plan.CurrentPrice));
        yield return (BillingProvider.Apple, PlanPrice.IntervalYear, update.TargetAppleYearlyProductId(plan.CurrentYearlyPrice));
        yield return (BillingProvider.Google, PlanPrice.IntervalMonth, update.TargetGoogleProductId(plan.CurrentPrice));
        yield return (BillingProvider.Google, PlanPrice.IntervalYear, update.TargetGoogleYearlyProductId(plan.CurrentYearlyPrice));
    }

    /// <summary>A Stripe price belongs to one local price only: a new amount needs a new Stripe price.</summary>
    private string? ProviderPriceProblem(Plan plan, string? target, PlanPrice? current, long nextAmountMinor)
    {
        if (target is null || current is not null && target == current.ProviderPriceId && nextAmountMinor == current.AmountMinor)
        {
            return null;
        }

        if (target.Length > PlanPrice.ProviderPriceIdMaxLength)
        {
            return "the Stripe price id is too long.";
        }

        var used = _plans.SelectMany(p => p.Prices.Select(price => (Plan: p, Price: price)))
            .FirstOrDefault(x => x.Price.ProviderPriceId == target);
        if (used.Price is null)
        {
            return null;
        }

        return used.Plan == plan && used.Price == current
            ? $"Stripe price {target} is sold at the current amount; create a new price in Stripe for the new amount."
            : $"Stripe price {target} is already linked to another price of plan '{used.Plan.Code}'.";
    }

    private static DomainResult Failure(string field, string message, Andor.Domain.Common.ValuesObjects.DomainErrorCode code)
        => DomainResult.Failure(errors: [new Notification(field, message, code)]);
}
