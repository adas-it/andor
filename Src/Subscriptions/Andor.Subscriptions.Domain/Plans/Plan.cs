using System.Globalization;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Subscriptions.Domain.Subscriptions;
using Andor.Subscriptions.Domain.ValueObjects;

namespace Andor.Subscriptions.Domain.Plans;

/// <summary>A price of a plan for a billing interval (<c>month</c> or <c>year</c>). Prices are never edited: a change closes
/// the current one and opens a new one, because provider prices (Stripe) are immutable and existing subscriptions keep
/// the price they signed up with.</summary>
public sealed class PlanPrice
{
    public const string IntervalMonth = "month";
    public const string IntervalYear = "year";
    public const int ProviderPriceIdMaxLength = 128;
    public const int StoreProductIdMaxLength = 128;

    private PlanPrice()
    {
    }

    internal PlanPrice(Guid planId, string currency, long amountMinor, DateTime validFrom, string? providerPriceId = null,
        string interval = IntervalMonth, string? appleProductId = null, string? googleProductId = null)
    {
        Id = Guid.NewGuid();
        PlanId = planId;
        Currency = currency;
        AmountMinor = amountMinor;
        Interval = interval;
        ValidFrom = validFrom;
        ProviderPriceId = providerPriceId;
        AppleProductId = appleProductId;
        GoogleProductId = googleProductId;
    }

    public Guid Id { get; private set; }

    public Guid PlanId { get; private set; }

    /// <summary>ISO 4217 code.</summary>
    public string Currency { get; private set; } = "";

    /// <summary>Amount in minor units (cents).</summary>
    public long AmountMinor { get; private set; }

    public string Interval { get; private set; } = "month";

    /// <summary>
    /// Stripe price this local price is sold with. An administrator creates it in Stripe and links it here: the
    /// platform never creates or changes prices at the provider. Closed prices keep it, so subscriptions still on an
    /// old price are still recognized.
    /// </summary>
    public string? ProviderPriceId { get; private set; }

    /// <summary>Apple App Store auto-renewable subscription product id for this plan and interval (optional).</summary>
    public string? AppleProductId { get; private set; }

    /// <summary>
    /// Google Play subscription for this plan and interval (optional): <c>productId:basePlanId</c> (one product with a
    /// monthly and a yearly base plan), or only <c>productId</c> when it has a single base plan.
    /// </summary>
    public string? GoogleProductId { get; private set; }

    public DateTime ValidFrom { get; private set; }

    public DateTime? ValidTo { get; private set; }

    /// <summary>The product id at an app store; null for the other providers.</summary>
    public string? StoreProductId(BillingProvider store) => store switch
    {
        BillingProvider.Apple => AppleProductId,
        BillingProvider.Google => GoogleProductId,
        _ => null,
    };

    internal void Close(DateTime utcNow) => ValidTo = utcNow;
}

/// <summary>
/// Values an administrator saves for one plan. <see cref="ProviderPriceId"/> and store product ids: <c>null</c> keeps
/// the current link, an empty string removes it, any other value links that external id to the (new) current price.
/// </summary>
public sealed record PlanUpdate(
    string Code,
    string Name,
    bool IsActive,
    long MonthlyPriceMinor,
    IReadOnlyDictionary<string, EntitlementSetting> Entitlements,
    string? ProviderPriceId = null,
    long? YearlyPriceMinor = null,
    string? YearlyProviderPriceId = null,
    string? AppleProductId = null,
    string? AppleYearlyProductId = null,
    string? GoogleProductId = null,
    string? GoogleYearlyProductId = null)
{
    /// <summary>The Stripe price the current monthly price will have after the update.</summary>
    public string? TargetProviderPriceId(PlanPrice current)
        => ResolveId(ProviderPriceId, MonthlyPriceMinor, current.AmountMinor, current.ProviderPriceId);

    /// <summary>The Stripe price the current yearly price will have after the update.</summary>
    public string? TargetYearlyProviderPriceId(PlanPrice? current)
        => ResolveId(YearlyProviderPriceId, YearlyPriceMinor ?? current?.AmountMinor ?? 0, current?.AmountMinor ?? 0, current?.ProviderPriceId);

    public string? TargetAppleProductId(PlanPrice? current)
        => NormalizeOptionalId(AppleProductId, current?.AppleProductId);

    public string? TargetAppleYearlyProductId(PlanPrice? current)
        => NormalizeOptionalId(AppleYearlyProductId, current?.AppleProductId);

    public string? TargetGoogleProductId(PlanPrice? current)
        => NormalizeOptionalId(GoogleProductId, current?.GoogleProductId);

    public string? TargetGoogleYearlyProductId(PlanPrice? current)
        => NormalizeOptionalId(GoogleYearlyProductId, current?.GoogleProductId);

    private static string? ResolveId(string? requested, long nextAmount, long currentAmount, string? currentId)
    {
        if (requested is null)
        {
            return nextAmount == currentAmount ? currentId : null;
        }

        var trimmed = requested.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static string? NormalizeOptionalId(string? requested, string? currentId)
    {
        if (requested is null)
        {
            return currentId;
        }

        var trimmed = requested.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}

/// <summary>A commercial plan (Free, Pro, Plus, ...). Lives inside <see cref="PlanCatalog"/>.</summary>
public sealed class Plan
{
    public const int CodeMaxLength = 32;
    public const int NameMaxLength = 64;
    public const long MaxPriceMinor = 100_000_00;

    private readonly List<PlanPrice> _prices = [];
    private readonly List<PlanEntitlement> _entitlements = [];

    private Plan()
    {
    }

    public Guid Id { get; private set; }

    public PlanCatalogId CatalogId { get; private set; }

    /// <summary>Stable identifier (<c>free</c>, <c>pro</c>, <c>plus</c>); never renamed.</summary>
    public string Code { get; private set; } = "";

    public string Name { get; private set; } = "";

    /// <summary>Inactive plans cannot be chosen for new subscriptions; running subscriptions keep it.</summary>
    public bool IsActive { get; private set; }

    /// <summary>The plan of every user without a running subscription. Always active and free.</summary>
    public bool IsDefault { get; private set; }

    public int SortOrder { get; private set; }

    public string Currency { get; private set; } = "EUR";

    public IReadOnlyCollection<PlanPrice> Prices => _prices;

    public IReadOnlyCollection<PlanEntitlement> Entitlements => _entitlements;

    public PlanPrice CurrentPrice => _prices.Single(p => p.ValidTo is null && p.Interval == PlanPrice.IntervalMonth);

    public PlanPrice? CurrentYearlyPrice => _prices.FirstOrDefault(p => p.ValidTo is null && p.Interval == PlanPrice.IntervalYear);

    public PlanPrice? CurrentPriceFor(string? interval)
        => string.Equals(interval, PlanPrice.IntervalYear, StringComparison.OrdinalIgnoreCase)
            ? CurrentYearlyPrice
            : CurrentPrice;

    /// <summary>The current monthly price can be bought online: a paid plan, active, linked to a Stripe price.</summary>
    public bool IsPurchasable => !IsDefault && IsActive && CurrentPrice.ProviderPriceId is not null;

    /// <summary>The current yearly price can be bought online: a paid plan, active, linked to a yearly Stripe price.</summary>
    public bool IsYearlyPurchasable => !IsDefault && IsActive && CurrentYearlyPrice?.ProviderPriceId is not null;

    public static Plan Create(Guid id, PlanCatalogId catalogId, string code, string name, int sortOrder, bool isDefault, string currency,
        long monthlyPriceMinor, IReadOnlyDictionary<string, EntitlementSetting> entitlements, DateTime utcNow)
    {
        var plan = new Plan
        {
            Id = id,
            CatalogId = catalogId,
            Code = NormalizeCode(code),
            Name = name.Trim(),
            IsActive = true,
            IsDefault = isDefault,
            SortOrder = sortOrder,
            Currency = currency,
        };

        plan._prices.Add(new PlanPrice(id, currency, monthlyPriceMinor, utcNow));
        foreach (var (key, setting) in entitlements)
        {
            plan._entitlements.Add(new PlanEntitlement(id, key, setting));
        }

        return plan;
    }

    public static string NormalizeCode(string? code) => (code ?? string.Empty).Trim().ToLowerInvariant();

    public EntitlementSetting? Setting(string key)
        => _entitlements.FirstOrDefault(e => e.Key == key)?.Setting;

    /// <summary>Effective values, for every catalog key. A key missing from the plan has its <see cref="EntitlementDefinition.MissingValue"/>.</summary>
    public IReadOnlyDictionary<string, EntitlementValue> EffectiveEntitlements()
        => EntitlementCatalog.All.ToDictionary(
            d => d.Key,
            d => Setting(d.Key)?.ToValue() ?? d.MissingValue,
            StringComparer.Ordinal);

    /// <summary>Applies an already validated update and describes every change for the audit log.</summary>
    internal IReadOnlyList<string> Apply(PlanUpdate update, DateTime utcNow)
    {
        var changes = new List<string>();
        var name = update.Name.Trim();

        if (name != Name)
        {
            changes.Add($"{Code}: name '{Name}' → '{name}'");
            Name = name;
        }

        if (update.IsActive != IsActive)
        {
            changes.Add($"{Code}: {(update.IsActive ? "activated" : "deactivated")}");
            IsActive = update.IsActive;
        }

        // A price is never edited: a new amount or a different Stripe/store id closes it and opens a new one, so the
        // history (and subscriptions still on an old Stripe price) is kept.
        var providerPriceId = update.TargetProviderPriceId(CurrentPrice);
        var appleProductId = update.TargetAppleProductId(CurrentPrice);
        var googleProductId = update.TargetGoogleProductId(CurrentPrice);
        if (update.MonthlyPriceMinor != CurrentPrice.AmountMinor
            || providerPriceId != CurrentPrice.ProviderPriceId
            || appleProductId != CurrentPrice.AppleProductId
            || googleProductId != CurrentPrice.GoogleProductId)
        {
            if (update.MonthlyPriceMinor != CurrentPrice.AmountMinor)
            {
                changes.Add($"{Code}: price {Format(CurrentPrice.AmountMinor)} → {Format(update.MonthlyPriceMinor)} {Currency}");
            }

            if (providerPriceId != CurrentPrice.ProviderPriceId)
            {
                changes.Add($"{Code}: Stripe price {CurrentPrice.ProviderPriceId ?? "none"} → {providerPriceId ?? "none"}");
            }

            if (appleProductId != CurrentPrice.AppleProductId)
            {
                changes.Add($"{Code}: Apple product {CurrentPrice.AppleProductId ?? "none"} → {appleProductId ?? "none"}");
            }

            if (googleProductId != CurrentPrice.GoogleProductId)
            {
                changes.Add($"{Code}: Google product {CurrentPrice.GoogleProductId ?? "none"} → {googleProductId ?? "none"}");
            }

            CurrentPrice.Close(utcNow);
            _prices.Add(new PlanPrice(Id, Currency, update.MonthlyPriceMinor, utcNow, providerPriceId,
                PlanPrice.IntervalMonth, appleProductId, googleProductId));
        }

        // Optional yearly price (created/updated only when a yearly amount or id is supplied, or one already exists).
        var currentYearly = CurrentYearlyPrice;
        if (update.YearlyPriceMinor is not null || update.YearlyProviderPriceId is not null
            || update.AppleYearlyProductId is not null || update.GoogleYearlyProductId is not null)
        {
            var nextYearlyMinor = update.YearlyPriceMinor ?? currentYearly?.AmountMinor ?? 0;
            var yearlyProviderPriceId = update.TargetYearlyProviderPriceId(currentYearly);
            var appleYearlyProductId = update.TargetAppleYearlyProductId(currentYearly);
            var googleYearlyProductId = update.TargetGoogleYearlyProductId(currentYearly);

            if (currentYearly is null)
            {
                if (nextYearlyMinor > 0 || yearlyProviderPriceId is not null || appleYearlyProductId is not null || googleYearlyProductId is not null)
                {
                    changes.Add($"{Code}: yearly price {Format(nextYearlyMinor)} {Currency}");
                    _prices.Add(new PlanPrice(Id, Currency, nextYearlyMinor, utcNow, yearlyProviderPriceId,
                        PlanPrice.IntervalYear, appleYearlyProductId, googleYearlyProductId));
                }
            }
            else if (nextYearlyMinor != currentYearly.AmountMinor
                     || yearlyProviderPriceId != currentYearly.ProviderPriceId
                     || appleYearlyProductId != currentYearly.AppleProductId
                     || googleYearlyProductId != currentYearly.GoogleProductId)
            {
                if (nextYearlyMinor != currentYearly.AmountMinor)
                {
                    changes.Add($"{Code}: yearly price {Format(currentYearly.AmountMinor)} → {Format(nextYearlyMinor)} {Currency}");
                }

                if (yearlyProviderPriceId != currentYearly.ProviderPriceId)
                {
                    changes.Add($"{Code}: Stripe yearly price {currentYearly.ProviderPriceId ?? "none"} → {yearlyProviderPriceId ?? "none"}");
                }

                if (appleYearlyProductId != currentYearly.AppleProductId)
                {
                    changes.Add($"{Code}: Apple yearly product {currentYearly.AppleProductId ?? "none"} → {appleYearlyProductId ?? "none"}");
                }

                if (googleYearlyProductId != currentYearly.GoogleProductId)
                {
                    changes.Add($"{Code}: Google yearly product {currentYearly.GoogleProductId ?? "none"} → {googleYearlyProductId ?? "none"}");
                }

                currentYearly.Close(utcNow);
                if (nextYearlyMinor > 0 || yearlyProviderPriceId is not null || appleYearlyProductId is not null || googleYearlyProductId is not null)
                {
                    _prices.Add(new PlanPrice(Id, Currency, nextYearlyMinor, utcNow, yearlyProviderPriceId,
                        PlanPrice.IntervalYear, appleYearlyProductId, googleYearlyProductId));
                }
            }
        }

        foreach (var (key, raw) in update.Entitlements.OrderBy(e => e.Key, StringComparer.Ordinal))
        {
            var setting = raw.Normalized();
            var existing = _entitlements.FirstOrDefault(e => e.Key == key);
            if (existing is null)
            {
                _entitlements.Add(new PlanEntitlement(Id, key, setting));
                changes.Add($"{Code}: {key} = {setting.Describe()}");
            }
            else if (existing.Setting != setting)
            {
                changes.Add($"{Code}: {key} {existing.Setting.Describe()} → {setting.Describe()}");
                existing.Set(setting);
            }
        }

        return changes;
    }

    private static string Format(long minor) => (minor / 100m).ToString("0.00", CultureInfo.InvariantCulture);
}
