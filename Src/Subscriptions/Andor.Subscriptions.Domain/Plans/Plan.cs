using System.Globalization;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Subscriptions.Domain.ValueObjects;

namespace Andor.Subscriptions.Domain.Plans;

/// <summary>A monthly price of a plan. Prices are never edited: a change closes the current one and opens a new one,
/// because provider prices (Stripe) are immutable and existing subscriptions keep the price they signed up with.</summary>
public sealed class PlanPrice
{
    public const int ProviderPriceIdMaxLength = 128;

    private PlanPrice()
    {
    }

    internal PlanPrice(Guid planId, string currency, long amountMinor, DateTime validFrom, string? providerPriceId = null)
    {
        Id = Guid.NewGuid();
        PlanId = planId;
        Currency = currency;
        AmountMinor = amountMinor;
        Interval = "month";
        ValidFrom = validFrom;
        ProviderPriceId = providerPriceId;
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

    public DateTime ValidFrom { get; private set; }

    public DateTime? ValidTo { get; private set; }

    internal void Close(DateTime utcNow) => ValidTo = utcNow;
}

/// <summary>
/// Values an administrator saves for one plan. <see cref="ProviderPriceId"/>: <c>null</c> keeps the current link,
/// an empty string removes it, any other value links that Stripe price to the (new) current price.
/// </summary>
public sealed record PlanUpdate(
    string Code,
    string Name,
    bool IsActive,
    long MonthlyPriceMinor,
    IReadOnlyDictionary<string, EntitlementSetting> Entitlements,
    string? ProviderPriceId = null)
{
    /// <summary>The Stripe price the current price will have after the update.</summary>
    public string? TargetProviderPriceId(PlanPrice current)
    {
        if (ProviderPriceId is null)
        {
            return MonthlyPriceMinor == current.AmountMinor ? current.ProviderPriceId : null;
        }

        var trimmed = ProviderPriceId.Trim();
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

    public PlanPrice CurrentPrice => _prices.Single(p => p.ValidTo is null);

    /// <summary>The current price can be bought online: a paid plan, active, linked to a Stripe price.</summary>
    public bool IsPurchasable => !IsDefault && IsActive && CurrentPrice.ProviderPriceId is not null;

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

    /// <summary>Effective values, for every catalog key. A key missing from the plan is off / zero (fails closed).</summary>
    public IReadOnlyDictionary<string, EntitlementValue> EffectiveEntitlements()
        => EntitlementCatalog.All.ToDictionary(
            d => d.Key,
            d => Setting(d.Key)?.ToValue()
                 ?? (d.Kind == EntitlementKind.Feature ? new FeatureValue(false) : new LimitValue(0)),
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

        // A price is never edited: a new amount or a different Stripe price closes it and opens a new one, so the
        // history (and subscriptions still on an old Stripe price) is kept.
        var providerPriceId = update.TargetProviderPriceId(CurrentPrice);
        if (update.MonthlyPriceMinor != CurrentPrice.AmountMinor || providerPriceId != CurrentPrice.ProviderPriceId)
        {
            if (update.MonthlyPriceMinor != CurrentPrice.AmountMinor)
            {
                changes.Add($"{Code}: price {Format(CurrentPrice.AmountMinor)} → {Format(update.MonthlyPriceMinor)} {Currency}");
            }

            if (providerPriceId != CurrentPrice.ProviderPriceId)
            {
                changes.Add($"{Code}: Stripe price {CurrentPrice.ProviderPriceId ?? "none"} → {providerPriceId ?? "none"}");
            }

            CurrentPrice.Close(utcNow);
            _prices.Add(new PlanPrice(Id, Currency, update.MonthlyPriceMinor, utcNow, providerPriceId));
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
