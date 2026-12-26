namespace Andor.Authorizations.Domain.Entitlements;

public enum EntitlementKind
{
    /// <summary>On/off capability (<see cref="FeatureValue"/>).</summary>
    Feature = 1,

    /// <summary>Quantity that may also be unlimited (<see cref="LimitValue"/>).</summary>
    Limit = 2,
}

/// <summary>What a limit is counted against (ADR-0010).</summary>
public enum EntitlementScope
{
    /// <summary>Counted per paying user, across every budget they are billing owner of.</summary>
    BillingOwner = 1,

    /// <summary>Counted per budget and shared by all its members.</summary>
    Budget = 2,
}

public enum LimitWindow
{
    Lifetime = 1,

    /// <summary>Resets every calendar month (UTC).</summary>
    Monthly = 2,
}

/// <param name="Key">Stable identifier stored in the database and returned by the API; never rename it.</param>
/// <param name="Unit">For limits: <c>count</c>, <c>months</c>, <c>mb</c> or <c>credits</c>. Empty for features.</param>
/// <param name="UnlimitedWhenMissing">
/// What a plan without the key gets: a key added to a running catalog must not turn off what people already use.
/// </param>
public sealed record EntitlementDefinition(
    string Key,
    EntitlementKind Kind,
    EntitlementScope Scope,
    string Unit = "",
    LimitWindow Window = LimitWindow.Lifetime,
    bool UnlimitedWhenMissing = false)
{
    /// <summary>The value for a plan that does not have the key: off or zero (fails closed), unless the key says otherwise.</summary>
    public EntitlementValue MissingValue => Kind == EntitlementKind.Feature
        ? new FeatureValue(false)
        : new LimitValue(UnlimitedWhenMissing ? null : 0);
}

/// <summary>Typed value of an entitlement for a plan. No free-form strings.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Sonar", "S1694",
    Justification = "Closed base of the entitlement value records.")]
public abstract record EntitlementValue
{
    public abstract EntitlementKind Kind { get; }
}

public sealed record FeatureValue(bool Enabled) : EntitlementValue
{
    public override EntitlementKind Kind => EntitlementKind.Feature;
}

/// <param name="Max"><c>null</c> means unlimited. Serialized as JSON <c>null</c> by the API.</param>
public sealed record LimitValue(long? Max) : EntitlementValue
{
    public static LimitValue Unlimited { get; } = new((long?)null);

    public override EntitlementKind Kind => EntitlementKind.Limit;

    public bool IsUnlimited => Max is null;

    /// <summary>
    /// True when one more resource may be created. Being over a lowered limit is valid and only blocks new resources;
    /// existing data is never deleted.
    /// </summary>
    public bool AllowsOneMore(long current) => Max is null || current < Max.Value;
}

/// <summary>Catalog of entitlement keys (ADR-0010). Adding a key here plus plan data is enough to offer it.</summary>
public static class EntitlementCatalog
{
    public static class Features
    {
        public const string ReportsExport = "reports.export";
        public const string ReportsAdvanced = "reports.advanced";
        public const string BankingAutoImport = "banking.auto_import";
        public const string SupportPriority = "support.priority";
    }

    public static class Limits
    {
        public const string BudgetsMax = "budgets.max";
        public const string MembersMax = "members.max";
        public const string CustomCategoriesMax = "categories.custom.max";
        public const string MonthlyTransactionsMax = "transactions.monthly.max";
        public const string HistoryMonths = "history.months";
        public const string AttachmentsStorageMb = "attachments.storage.mb";
        public const string AiImportsMonthly = "ai.imports.monthly";

        /// <summary>AI credits per month (Larito, readings, imports). Once a plan limits them, <see cref="AiImportsMonthly"/> is not counted.</summary>
        public const string AiCreditsMonthly = "ai.credits.monthly";
        public const string AssetsMax = "assets.max";
        public const string GoalsMax = "goals.max";
        public const string TasksMax = "tasks.max";
    }

    private const string CountUnit = "count";

    public static IReadOnlyList<EntitlementDefinition> All { get; } =
    [
        new(Features.ReportsExport, EntitlementKind.Feature, EntitlementScope.Budget),
        new(Features.ReportsAdvanced, EntitlementKind.Feature, EntitlementScope.Budget),
        new(Features.BankingAutoImport, EntitlementKind.Feature, EntitlementScope.Budget),
        new(Features.SupportPriority, EntitlementKind.Feature, EntitlementScope.BillingOwner),
        new(Limits.BudgetsMax, EntitlementKind.Limit, EntitlementScope.BillingOwner, CountUnit),
        new(Limits.MembersMax, EntitlementKind.Limit, EntitlementScope.Budget, CountUnit),
        new(Limits.CustomCategoriesMax, EntitlementKind.Limit, EntitlementScope.Budget, CountUnit),
        new(Limits.MonthlyTransactionsMax, EntitlementKind.Limit, EntitlementScope.Budget, CountUnit, LimitWindow.Monthly),
        new(Limits.HistoryMonths, EntitlementKind.Limit, EntitlementScope.Budget, "months"),
        new(Limits.AttachmentsStorageMb, EntitlementKind.Limit, EntitlementScope.BillingOwner, "mb"),
        new(Limits.AiImportsMonthly, EntitlementKind.Limit, EntitlementScope.BillingOwner, CountUnit, LimitWindow.Monthly),
        new(Limits.AiCreditsMonthly, EntitlementKind.Limit, EntitlementScope.BillingOwner, "credits", LimitWindow.Monthly, UnlimitedWhenMissing: true),
        new(Limits.AssetsMax, EntitlementKind.Limit, EntitlementScope.Budget, CountUnit),
        new(Limits.GoalsMax, EntitlementKind.Limit, EntitlementScope.Budget, CountUnit),
        new(Limits.TasksMax, EntitlementKind.Limit, EntitlementScope.Budget, CountUnit),
    ];

    private static readonly Dictionary<string, EntitlementDefinition> ByKey =
        All.ToDictionary(d => d.Key, StringComparer.Ordinal);

    public static EntitlementDefinition? Find(string key) => ByKey.GetValueOrDefault(key);

    /// <summary>A value is valid when its key is known and its kind matches the catalog; limits cannot be negative.</summary>
    public static bool IsValid(string key, EntitlementValue value)
        => Find(key) is { } definition
           && definition.Kind == value.Kind
           && value is not LimitValue { Max: < 0 };
}
