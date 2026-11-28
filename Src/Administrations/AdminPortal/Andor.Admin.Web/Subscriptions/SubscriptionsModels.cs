namespace Andor.Admin.Web.Subscriptions;

// Browser-side copies of the Subscriptions and Accounts administration contracts (ADR-0010). The portal does not
// reference the service contracts: it only forwards JSON.

public sealed record PriceView(decimal Amount, string Currency, string Interval);

public sealed record LimitView(long? Value, bool Unlimited);

public sealed record PlanView(
    string Code,
    string Name,
    bool IsActive,
    bool IsDefault,
    PriceView Price,
    Dictionary<string, bool> Features,
    Dictionary<string, LimitView> Limits,
    int RunningSubscriptions,
    string? ProviderPriceId,
    bool IsPurchasable);

public sealed record EntitlementDefinitionView(string Key, string Kind, string Scope, string Unit, string Window);

public sealed record PlanCatalogView(
    int Version,
    DateTime UpdatedAt,
    string? UpdatedBy,
    List<PlanView> Plans,
    List<EntitlementDefinitionView> Entitlements);

public sealed record PlanChangeView(int Version, DateTime ChangedAt, Guid ActorId, string? ActorName, List<string> Changes);

public sealed record LimitBody(long? Value, bool Unlimited);

public sealed record PlanBody(
    string Code,
    string Name,
    bool IsActive,
    decimal MonthlyPrice,
    Dictionary<string, bool> Features,
    Dictionary<string, LimitBody> Limits,
    string ProviderPriceId);

public sealed record PlanCatalogBody(int Version, List<PlanBody> Plans);

public sealed record AccountRoleView(string Role, bool Locked, List<string> Permissions);

public sealed record PermissionDefinitionView(string Key, string Area, string Action);

public sealed record AccountRolesView(List<AccountRoleView> Roles, List<PermissionDefinitionView> Permissions);

public sealed record AccountRoleBody(List<string> Permissions);

public sealed record AccountRoleChangeView(DateTime ChangedAt, string Role, Guid ActorId, string? ActorName,
    List<string> Added, List<string> Removed);

/// <summary>Editable copy of one plan on the plans screen.</summary>
public sealed class PlanDraft
{
    public required string Code { get; init; }
    public required bool IsDefault { get; init; }
    public required int RunningSubscriptions { get; init; }
    public required string Currency { get; init; }
    public required bool IsPurchasable { get; init; }
    public string Name { get; set; } = "";

    /// <summary>Stripe price (<c>price_...</c>) of the current price; empty = not sold online.</summary>
    public string ProviderPriceId { get; set; } = "";
    public bool IsActive { get; set; }
    public decimal MonthlyPrice { get; set; }
    public Dictionary<string, bool> Features { get; init; } = [];
    public Dictionary<string, LimitDraft> Limits { get; init; } = [];

    public static PlanDraft From(PlanView plan) => new()
    {
        Code = plan.Code,
        IsDefault = plan.IsDefault,
        RunningSubscriptions = plan.RunningSubscriptions,
        Currency = plan.Price.Currency,
        IsPurchasable = plan.IsPurchasable,
        ProviderPriceId = plan.ProviderPriceId ?? "",
        Name = plan.Name,
        IsActive = plan.IsActive,
        MonthlyPrice = plan.Price.Amount,
        Features = new Dictionary<string, bool>(plan.Features),
        Limits = plan.Limits.ToDictionary(pair => pair.Key, pair => new LimitDraft { Value = pair.Value.Value, Unlimited = pair.Value.Unlimited }),
    };

    public PlanBody ToBody() => new(Code, Name.Trim(), IsActive, MonthlyPrice, new Dictionary<string, bool>(Features),
        Limits.ToDictionary(pair => pair.Key, pair => new LimitBody(pair.Value.Value, pair.Value.Unlimited)),
        ProviderPriceId.Trim());

    /// <summary>Same values as <paramref name="plan"/> (what was loaded).</summary>
    public bool SameAs(PlanView plan)
        => Name.Trim() == plan.Name && IsActive == plan.IsActive && MonthlyPrice == plan.Price.Amount
           && ProviderPriceId.Trim() == (plan.ProviderPriceId ?? "")
           && Features.All(pair => plan.Features.GetValueOrDefault(pair.Key) == pair.Value)
           && Limits.All(pair => plan.Limits.TryGetValue(pair.Key, out var loaded)
                                 && loaded.Unlimited == pair.Value.Unlimited
                                 && (pair.Value.Unlimited || loaded.Value == pair.Value.Value));
}

public sealed class LimitDraft
{
    public long? Value { get; set; }
    public bool Unlimited { get; set; }
}

public static class SubscriptionsFormat
{
    /// <summary>Error codes of the Subscriptions API (15_1xx) the screens explain.</summary>
    public const string VersionConflict = "15101";

    /// <summary>The Stripe price does not exist or does not sell the plan price.</summary>
    public const string ProviderPriceMismatch = "15111";

    public static string Area(string key) => key.Split('.')[0];

    /// <summary>"budgets.max" → "budgets", "transactions.monthly.max" → "transactions monthly".</summary>
    public static string LimitSubject(string key)
        => string.Join(' ', key.Split('.').Where(part => part is not "max"));
}
