using Andor.Authorizations.Domain.Entitlements;

namespace Andor.Subscriptions.Domain.Plans;

/// <summary>
/// What an administrator configures for one entitlement of one plan. For a limit, <see cref="Limit"/> is kept even when
/// <see cref="Unlimited"/> is set, so switching "Unlimited" off restores the previous number (ADR-0010).
/// </summary>
public sealed record EntitlementSetting(EntitlementKind Kind, bool Enabled = false, long? Limit = null, bool Unlimited = false)
{
    public static EntitlementSetting Feature(bool enabled) => new(EntitlementKind.Feature, Enabled: enabled);

    public static EntitlementSetting Limited(long value) => new(EntitlementKind.Limit, Limit: value);

    public static EntitlementSetting NoLimit(long? storedValue = null) => new(EntitlementKind.Limit, Limit: storedValue, Unlimited: true);

    /// <summary>Drops the fields that do not belong to <see cref="Kind"/>, so equal settings compare equal.</summary>
    public EntitlementSetting Normalized() => Kind == EntitlementKind.Feature
        ? Feature(Enabled)
        : new EntitlementSetting(EntitlementKind.Limit, Limit: Limit, Unlimited: Unlimited);

    /// <summary>The value that applies to accounts on the plan.</summary>
    public EntitlementValue ToValue()
    {
        if (Kind == EntitlementKind.Feature)
        {
            return new FeatureValue(Enabled);
        }

        return Unlimited ? LimitValue.Unlimited : new LimitValue(Limit ?? 0);
    }

    /// <summary>Why this setting is not acceptable for <paramref name="key"/>; null when it is valid.</summary>
    public string? Problem(string key)
    {
        var definition = EntitlementCatalog.Find(key);
        if (definition is null)
        {
            return $"Unknown entitlement '{key}'.";
        }

        if (definition.Kind != Kind)
        {
            return $"Entitlement '{key}' is a {definition.Kind.ToString().ToLowerInvariant()}.";
        }

        if (Kind == EntitlementKind.Limit)
        {
            if (!Unlimited && Limit is null)
            {
                return $"Limit '{key}' needs a value or must be unlimited.";
            }

            if (Limit is < 0)
            {
                return $"Limit '{key}' cannot be negative.";
            }
        }

        return null;
    }

    public string Describe()
    {
        if (Kind == EntitlementKind.Feature)
        {
            return Enabled ? "on" : "off";
        }

        return Unlimited ? "unlimited" : Limit!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}

/// <summary>Stored entitlement of a plan.</summary>
public sealed class PlanEntitlement
{
    private PlanEntitlement()
    {
    }

    internal PlanEntitlement(Guid planId, string key, EntitlementSetting setting)
    {
        PlanId = planId;
        Key = key;
        Set(setting);
    }

    public Guid PlanId { get; private set; }

    public string Key { get; private set; } = "";

    public EntitlementKind Kind { get; private set; }

    public bool? Enabled { get; private set; }

    public long? LimitValue { get; private set; }

    public bool IsUnlimited { get; private set; }

    public EntitlementSetting Setting => Kind == EntitlementKind.Feature
        ? EntitlementSetting.Feature(Enabled ?? false)
        : new EntitlementSetting(EntitlementKind.Limit, Limit: LimitValue, Unlimited: IsUnlimited);

    internal void Set(EntitlementSetting setting)
    {
        Kind = setting.Kind;
        Enabled = setting.Kind == EntitlementKind.Feature ? setting.Enabled : null;
        LimitValue = setting.Kind == EntitlementKind.Limit ? setting.Limit : null;
        IsUnlimited = setting.Kind == EntitlementKind.Limit && setting.Unlimited;
    }
}
