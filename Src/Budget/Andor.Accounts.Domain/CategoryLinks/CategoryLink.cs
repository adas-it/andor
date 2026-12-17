using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.CategoryLinks;

/// <summary>
/// ID-only link from an account's subcategory to an Asset (Assets module) and/or a Goal (Goals module),
/// with an optional monthly planned split used when a subcategory distributes money across multiple assets.
/// </summary>
public class CategoryLink
{
    public Guid Id { get; private set; }
    public AccountId AccountId { get; private set; }
    public SubCategoryId SubCategoryId { get; private set; }
    public Guid? AssetId { get; private set; }
    public Guid? GoalId { get; private set; }
    public decimal? PlannedMonthlyAmount { get; private set; }

    protected CategoryLink()
    {
    }

    private CategoryLink(Guid id, AccountId accountId, SubCategoryId subCategoryId, Guid? assetId, Guid? goalId, decimal? plannedMonthlyAmount)
    {
        Id = id;
        AccountId = accountId;
        SubCategoryId = subCategoryId;
        AssetId = assetId;
        GoalId = goalId;
        PlannedMonthlyAmount = plannedMonthlyAmount;
    }

    private const int MaxLinksPerAccount = 500;

    public static (DomainResult, IReadOnlyList<CategoryLink>) BuildSet(
        AccountId accountId,
        IReadOnlyList<CategoryLinkValues> items,
        IReadOnlySet<SubCategoryId> validSubCategories,
        IReadOnlyDictionary<SubCategoryId, decimal> plannedMonthlyBySubCategory)
    {
        if (items.Count > MaxLinksPerAccount)
        {
            return (DomainResult.Failure(errors:
            [
                new Notification("links", $"A maximum of {MaxLinksPerAccount} category links is allowed per account.", AccountErrorCode.CategoryLinkInvalid)
            ]), []);
        }

        var errors = new List<Notification>();
        var result = new List<CategoryLink>();
        var seenPairs = new HashSet<(Guid SubCategoryId, Guid? AssetId, Guid? GoalId)>();

        foreach (var item in items)
        {
            if (!validSubCategories.Contains(item.SubCategoryId))
            {
                errors.Add(new Notification("subCategoryId", "SubCategory does not belong to this account.", AccountErrorCode.SubCategoryNotFound));
                continue;
            }

            var assetId = item.AssetId is { } a && a != Guid.Empty ? a : (Guid?)null;
            var goalId = item.GoalId is { } g && g != Guid.Empty ? g : (Guid?)null;
            if (assetId is null && goalId is null)
            {
                errors.Add(new Notification("links", "A category link must reference an asset or a goal.", AccountErrorCode.CategoryLinkInvalid));
                continue;
            }

            if (item.PlannedMonthlyAmount is < 0)
            {
                errors.Add(new Notification("plannedMonthlyAmount", "Planned monthly amount cannot be negative.", AccountErrorCode.CategoryLinkInvalid));
                continue;
            }

            if (!seenPairs.Add((item.SubCategoryId.Value, assetId, goalId)))
            {
                errors.Add(new Notification("links", "Duplicate category link.", AccountErrorCode.CategoryLinkInvalid));
                continue;
            }

            result.Add(new CategoryLink(Guid.NewGuid(), accountId, item.SubCategoryId, assetId, goalId,
                item.PlannedMonthlyAmount is { } amount ? decimal.Round(amount, 2) : null));
        }

        // Spec bens-metas-tarefas rule 5: when a subcategory distributes money across multiple assets,
        // the sum of PlannedMonthlyAmount must equal the subcategory's planned monthly amount in the Budget.
        foreach (var group in result.Where(x => x.AssetId is not null).GroupBy(x => x.SubCategoryId))
        {
            var linksWithAssets = group.ToList();
            if (linksWithAssets.Count <= 1)
            {
                continue;
            }

            var expected = plannedMonthlyBySubCategory.TryGetValue(group.Key, out var planned) ? decimal.Round(planned, 2) : 0m;
            var actual = decimal.Round(linksWithAssets.Sum(x => x.PlannedMonthlyAmount ?? 0m), 2);
            if (actual != expected)
            {
                errors.Add(new Notification(
                    "plannedMonthlyAmount",
                    $"Distribution for subcategory {group.Key.Value} sums to {actual:0.00}, expected {expected:0.00}.",
                    AccountErrorCode.CategoryLinkDistributionMismatch));
            }
        }

        return errors.Count > 0
            ? (DomainResult.Failure(errors: errors), [])
            : (DomainResult.Success(), result);
    }
}

public sealed record CategoryLinkValues(
    Guid? Id,
    SubCategoryId SubCategoryId,
    Guid? AssetId,
    Guid? GoalId,
    decimal? PlannedMonthlyAmount);
