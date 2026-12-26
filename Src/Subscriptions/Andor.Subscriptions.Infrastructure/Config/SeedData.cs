using Andor.Authorizations.Domain.Entitlements;
using Andor.Subscriptions.Domain.Plans;
using Limits = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits;
using Features = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Features;

namespace Andor.Subscriptions.Infrastructure.Config;

/// <summary>
/// Initial plans from the Admin Portal prototype (ADR-0010). These are starting values only: administrators change them
/// on the plans screen. Ids and the timestamp are fixed so the seed migration is deterministic (ADR-0005).
/// </summary>
public static class SeedData
{
    public const string Currency = "EUR";

    public static readonly DateTime At = new(2026, 11, 18, 0, 0, 0, DateTimeKind.Utc);

    public sealed record SeedPlan(
        Guid Id, Guid PriceId, string Code, string Name, int SortOrder, bool IsDefault, long PriceMinor,
        IReadOnlyDictionary<string, EntitlementSetting> Entitlements);

    public static readonly IReadOnlyList<SeedPlan> Plans =
    [
        new(Guid.Parse("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000001"), Guid.Parse("1f4d3b1e-0c6a-4d0e-9f53-7e2a20000001"),
            "free", "Free", 1, true, 0, Values(
                features: (false, false, false, false),
                budgets: 3, members: 1, categories: 5, transactions: 100, history: 3, attachments: 50, aiImports: 15,
                assets: 3, goals: 2, tasks: 10)),
        new(Guid.Parse("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002"), Guid.Parse("1f4d3b1e-0c6a-4d0e-9f53-7e2a20000002"),
            "pro", "Pro", 2, false, 499, Values(
                features: (true, false, true, false),
                budgets: 10, members: 3, categories: 20, transactions: 1_000, history: 12, attachments: 500, aiImports: 300,
                assets: 15, goals: 10, tasks: 50)),
        new(Guid.Parse("1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003"), Guid.Parse("1f4d3b1e-0c6a-4d0e-9f53-7e2a20000003"),
            "plus", "Plus", 3, false, 999, Values(
                features: (true, true, true, true),
                budgets: 20, members: 6, categories: -50, transactions: -5_000, history: -36, attachments: 5_000, aiImports: null,
                assets: null, goals: null, tasks: null)),
    ];

    /// <summary>A negative number means "unlimited, remembering that value" (the prototype keeps it behind the toggle).</summary>
    private static IReadOnlyDictionary<string, EntitlementSetting> Values(
        (bool Export, bool Advanced, bool AutoImport, bool Priority) features,
        long budgets, long members, long categories, long transactions, long history, long attachments, long? aiImports,
        long? assets, long? goals, long? tasks)
    {
        static EntitlementSetting Limit(long value) => value < 0 ? EntitlementSetting.NoLimit(-value) : EntitlementSetting.Limited(value);
        static EntitlementSetting OptionalLimit(long? value) => value is { } v ? Limit(v) : EntitlementSetting.NoLimit(null);

        return new Dictionary<string, EntitlementSetting>(StringComparer.Ordinal)
        {
            [Features.ReportsExport] = EntitlementSetting.Feature(features.Export),
            [Features.ReportsAdvanced] = EntitlementSetting.Feature(features.Advanced),
            [Features.BankingAutoImport] = EntitlementSetting.Feature(features.AutoImport),
            [Features.SupportPriority] = EntitlementSetting.Feature(features.Priority),
            [Limits.BudgetsMax] = Limit(budgets),
            [Limits.MembersMax] = Limit(members),
            [Limits.CustomCategoriesMax] = Limit(categories),
            [Limits.MonthlyTransactionsMax] = Limit(transactions),
            [Limits.HistoryMonths] = Limit(history),
            [Limits.AttachmentsStorageMb] = Limit(attachments),
            [Limits.AiImportsMonthly] = OptionalLimit(aiImports),
            // not limited until the administrators set it, from the use measured (docs/docs/domains/assistant.md)
            [Limits.AiCreditsMonthly] = EntitlementSetting.NoLimit(null),
            [Limits.AssetsMax] = OptionalLimit(assets),
            [Limits.GoalsMax] = OptionalLimit(goals),
            [Limits.TasksMax] = OptionalLimit(tasks),
        };
    }
}
