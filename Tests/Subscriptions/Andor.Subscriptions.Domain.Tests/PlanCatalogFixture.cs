using Andor.Subscriptions.Domain.Plans;
using Limits = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits;
using Features = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Features;

namespace Andor.Subscriptions.Domain.Tests;

/// <summary>A catalog with the prototype's Free / Pro / Plus values (version 1).</summary>
internal static class PlanCatalogFixture
{
    public static readonly DateTime Now = new(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);
    public static readonly Guid Admin = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    public static PlanCatalog Create()
    {
        var id = PlanCatalog.DefaultId;
        return PlanCatalog.Create(id,
        [
            Plan.Create(Guid.NewGuid(), id, "free", "Free", 1, true, "EUR", 0, Settings(false, false, 3, 1, 5, 100), Now.AddDays(-1)),
            Plan.Create(Guid.NewGuid(), id, "pro", "Pro", 2, false, "EUR", 499, Settings(true, true, 10, 3, 20, 1_000), Now.AddDays(-1)),
            Plan.Create(Guid.NewGuid(), id, "plus", "Plus", 3, false, "EUR", 999, Settings(true, true, 20, 6, null, null), Now.AddDays(-1)),
        ], Now.AddDays(-1));
    }

    /// <summary>An update equal to the current state of <paramref name="code"/>, to change one thing at a time.</summary>
    public static PlanUpdate Same(PlanCatalog catalog, string code)
    {
        var plan = catalog.Find(code)!;
        return new PlanUpdate(plan.Code, plan.Name, plan.IsActive, plan.CurrentPrice.AmountMinor,
            plan.Entitlements.ToDictionary(e => e.Key, e => e.Setting));
    }

    public static PlanUpdate With(this PlanUpdate update, string key, EntitlementSetting setting)
    {
        var entitlements = new Dictionary<string, EntitlementSetting>(update.Entitlements) { [key] = setting };
        return update with { Entitlements = entitlements };
    }

    /// <summary>null = unlimited.</summary>
    public static Dictionary<string, EntitlementSetting> Settings(
        bool export, bool autoImport, long budgets, long members, long? categories, long? transactions)
        => new()
        {
            [Features.ReportsExport] = EntitlementSetting.Feature(export),
            [Features.ReportsAdvanced] = EntitlementSetting.Feature(false),
            [Features.BankingAutoImport] = EntitlementSetting.Feature(autoImport),
            [Features.SupportPriority] = EntitlementSetting.Feature(false),
            [Limits.BudgetsMax] = EntitlementSetting.Limited(budgets),
            [Limits.MembersMax] = EntitlementSetting.Limited(members),
            [Limits.CustomCategoriesMax] = categories is { } c ? EntitlementSetting.Limited(c) : EntitlementSetting.NoLimit(50),
            [Limits.MonthlyTransactionsMax] = transactions is { } t ? EntitlementSetting.Limited(t) : EntitlementSetting.NoLimit(5_000),
            [Limits.HistoryMonths] = EntitlementSetting.Limited(12),
            [Limits.AttachmentsStorageMb] = EntitlementSetting.Limited(500),
            [Limits.AiImportsMonthly] = EntitlementSetting.Limited(300),
            [Limits.AiCreditsMonthly] = EntitlementSetting.NoLimit(null),
            [Limits.AssetsMax] = EntitlementSetting.Limited(15),
            [Limits.GoalsMax] = EntitlementSetting.Limited(10),
            [Limits.TasksMax] = EntitlementSetting.Limited(50),
        };
}
