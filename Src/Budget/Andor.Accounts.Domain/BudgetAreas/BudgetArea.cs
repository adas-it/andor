using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;

namespace Andor.Accounts.Domain.BudgetAreas;

/// <summary>
/// One slice of how the account's income should be split (spec metas-por-area): a name, a color, the target
/// <see cref="Percent"/> and the spending subcategories that count in it. Built only by <see cref="BudgetAreaPlan"/>.
/// </summary>
public class BudgetArea
{
    public Guid Id { get; private set; }
    public AccountId AccountId { get; private set; }

    /// <summary>The user's name, or the key of a default area (<see cref="DefaultBudgetAreas"/>) the client translates.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary><c>#RRGGBB</c>.</summary>
    public string Color { get; private set; } = string.Empty;

    /// <summary>0 to 100; the areas of an account add up to 100.</summary>
    public decimal Percent { get; private set; }

    public int Order { get; private set; }

    /// <summary>
    /// The area every spending subcategory without a link of its own belongs to ("Dia a dia"): new subcategories and the
    /// ones of a removed area land here. One per account; it cannot be removed. Its own links are never stored.
    /// </summary>
    public bool IsDefault { get; private set; }

    /// <summary>A saving/investment area: reaching the target is good (the others are limits).</summary>
    public bool IsSavings { get; private set; }

    /// <summary>
    /// Not an area: the row that holds the subcategories taken from the income (<see cref="BudgetAreaPlan.IsDeduction"/>).
    /// Stored with the areas so the database keeps a subcategory either in one area or in the deductions.
    /// </summary>
    public bool IsDeduction { get; private set; }

    public IReadOnlyCollection<BudgetAreaSubCategory> SubCategories => [.. _subCategories];
    private readonly List<BudgetAreaSubCategory> _subCategories = [];

    protected BudgetArea()
    {
    }

    internal static BudgetArea New(AccountId accountId, BudgetAreaValues values, int order)
    {
        var area = new BudgetArea
        {
            Id = values.Id is { } id && id != Guid.Empty ? id : Guid.NewGuid(),
            AccountId = accountId,
            Name = values.Name.Trim(),
            Color = values.Color.ToUpperInvariant(),
            Percent = values.Percent,
            Order = order,
            IsDefault = values.IsDefault,
            IsSavings = values.IsSavings,
        };

        if (!values.IsDefault)
        {
            area._subCategories.AddRange(values.SubCategoryIds.Distinct()
                .Select(sub => new BudgetAreaSubCategory(area.Id, accountId, sub)));
        }

        return area;
    }

    internal static BudgetArea NewDeductions(AccountId accountId, Guid? id, IEnumerable<SubCategoryId> subCategoryIds, int order)
    {
        var row = new BudgetArea
        {
            Id = id ?? Guid.NewGuid(),
            AccountId = accountId,
            Name = "budget-area-deductions",
            Color = "#607D8B",
            Order = order,
            IsDeduction = true,
        };
        row._subCategories.AddRange(subCategoryIds.Distinct().Select(sub => new BudgetAreaSubCategory(row.Id, accountId, sub)));
        return row;
    }
}

/// <summary>A spending subcategory counted in a <see cref="BudgetArea"/>; at most one area per subcategory in an account.</summary>
public class BudgetAreaSubCategory
{
    public Guid BudgetAreaId { get; private set; }

    /// <summary>Repeats the area's account, so the database can keep a subcategory in one area per account.</summary>
    public AccountId AccountId { get; private set; }

    public SubCategoryId SubCategoryId { get; private set; }

    protected BudgetAreaSubCategory()
    {
    }

    internal BudgetAreaSubCategory(Guid budgetAreaId, AccountId accountId, SubCategoryId subCategoryId)
    {
        BudgetAreaId = budgetAreaId;
        AccountId = accountId;
        SubCategoryId = subCategoryId;
    }
}

/// <summary>An area as sent by the client (or built by the defaults). <see cref="Id"/> null = a new area.</summary>
public sealed record BudgetAreaValues(
    Guid? Id,
    string Name,
    string Color,
    decimal Percent,
    bool IsDefault,
    bool IsSavings,
    IReadOnlyList<SubCategoryId> SubCategoryIds);
