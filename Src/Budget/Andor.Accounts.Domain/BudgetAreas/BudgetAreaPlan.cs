using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Accounts.Domain.Visuals;
using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.BudgetAreas;

/// <summary>
/// The areas of one account (spec metas-por-area), replaced as a whole. A spending subcategory belongs to the area that
/// links it or, without a link, to the default area: so a new category or subcategory, and the subcategories of a removed
/// area, count in the default area ("Dia a dia") without being written anywhere. An account that never saved its areas
/// uses <see cref="DefaultBudgetAreas"/>.
/// </summary>
public sealed class BudgetAreaPlan
{
    public const int MaxAreas = 12;
    public const int MaxNameLength = 60;

    public AccountId AccountId { get; }

    /// <summary>False while the account uses the default areas (nothing stored).</summary>
    public bool IsCustomized { get; }

    public IReadOnlyList<BudgetArea> Areas { get; }

    public BudgetArea DefaultArea => Areas.First(x => x.IsDefault);

    private readonly Dictionary<SubCategoryId, BudgetArea> _byLink;

    private BudgetAreaPlan(AccountId accountId, IReadOnlyList<BudgetArea> areas, bool isCustomized)
    {
        AccountId = accountId;
        Areas = [.. areas.OrderBy(x => x.Order)];
        IsCustomized = isCustomized;
        _byLink = Areas.Where(x => !x.IsDefault)
            .SelectMany(area => area.SubCategories.Select(link => (link.SubCategoryId, area)))
            .GroupBy(x => x.SubCategoryId)
            .ToDictionary(g => g.Key, g => g.First().area);
    }

    /// <summary>The stored areas of an account (must hold its default area).</summary>
    public static BudgetAreaPlan Load(AccountId accountId, IReadOnlyList<BudgetArea> areas)
        => new(accountId, areas, isCustomized: true);

    /// <summary>The area a subcategory counts in: the one that links it, else the default one.</summary>
    public BudgetArea AreaOf(SubCategoryId subCategoryId)
        => _byLink.TryGetValue(subCategoryId, out var area) ? area : DefaultArea;

    /// <summary>The subcategories (of <paramref name="spending"/>) that count in <paramref name="area"/>.</summary>
    public IReadOnlyList<SubCategoryId> SubCategoriesOf(BudgetArea area, IEnumerable<SubCategoryId> spending)
        => [.. spending.Where(id => AreaOf(id).Id == area.Id)];

    /// <summary>
    /// Validates and builds a new plan: 1 to <see cref="MaxAreas"/> areas, exactly one default, percents from 0 to 100
    /// adding up to 100, a name and a <c>#RRGGBB</c> color each, every subcategory a spending subcategory of the account
    /// (<paramref name="spending"/>) in at most one area. <paramref name="current"/> is the plan in use: its default area
    /// has to stay (it can be renamed, never removed).
    /// </summary>
    public static (DomainResult Result, BudgetAreaPlan? Plan) Replace(
        AccountId accountId,
        IReadOnlyList<BudgetAreaValues> areas,
        IReadOnlySet<SubCategoryId> spending,
        BudgetAreaPlan? current)
    {
        ArgumentNullException.ThrowIfNull(areas);
        ArgumentNullException.ThrowIfNull(spending);

        var errors = new List<Notification>();
        void Fail(string field, string message, DomainErrorCode code)
        {
            if (errors.All(e => e.Error != code))
            {
                errors.Add(new Notification(field, message, code));
            }
        }

        if (areas.Count is 0 or > MaxAreas || areas.Any(x => x is null))
        {
            Fail(nameof(Areas), AccountErrorMessages.BudgetAreasInvalid, AccountErrorCode.BudgetAreasInvalid);
            return (DomainResult.Failure(errors: errors), null);
        }

        var defaults = areas.Where(x => x.IsDefault).ToList();
        if (defaults.Count != 1 ||
            (current is { IsCustomized: true } && defaults[0].Id != current.DefaultArea.Id))
        {
            Fail(nameof(BudgetArea.IsDefault), AccountErrorMessages.BudgetAreasDefaultRequired, AccountErrorCode.BudgetAreasDefaultRequired);
        }

        foreach (var area in areas)
        {
            if (string.IsNullOrWhiteSpace(area.Name) || area.Name.Trim().Length > MaxNameLength || !HexColor.IsValid(area.Color) ||
                area.Percent is < 0 or > 100 || decimal.Round(area.Percent, 2) != area.Percent)
            {
                Fail(nameof(Areas), AccountErrorMessages.BudgetAreasInvalid, AccountErrorCode.BudgetAreasInvalid);
            }
        }

        if (areas.Where(x => x.Id is { } id && id != Guid.Empty).GroupBy(x => x.Id).Any(g => g.Count() > 1))
        {
            Fail(nameof(Areas), AccountErrorMessages.BudgetAreasInvalid, AccountErrorCode.BudgetAreasInvalid);
        }

        if (current is { IsCustomized: true })
        {
            var ownedIds = current.Areas.Select(a => a.Id).ToHashSet();
            if (areas.Any(x => x.Id is { } id && id != Guid.Empty && !ownedIds.Contains(id)))
            {
                Fail(nameof(Areas), AccountErrorMessages.BudgetAreasInvalid, AccountErrorCode.BudgetAreasInvalid);
            }
        }

        if (areas.Sum(x => x.Percent) != 100)
        {
            Fail(nameof(BudgetArea.Percent), AccountErrorMessages.BudgetAreasTotalNot100, AccountErrorCode.BudgetAreasTotalNot100);
        }

        var seen = new HashSet<SubCategoryId>();
        foreach (var sub in areas.SelectMany(x => x.SubCategoryIds ?? []))
        {
            if (!seen.Add(sub))
            {
                Fail(nameof(BudgetArea.SubCategories), AccountErrorMessages.BudgetAreasDuplicateSubCategory,
                    AccountErrorCode.BudgetAreasDuplicateSubCategory);
            }
            else if (!spending.Contains(sub))
            {
                Fail(nameof(BudgetArea.SubCategories), AccountErrorMessages.BudgetAreasInvalid, AccountErrorCode.BudgetAreasInvalid);
            }
        }

        if (errors.Count > 0)
        {
            return (DomainResult.Failure(errors: errors), null);
        }

        var isCustomized = current is { IsCustomized: true };
        var built = areas
            .Select((values, index) => BudgetArea.New(accountId, values with
            {
                Id = isCustomized ? values.Id : null,
                SubCategoryIds = values.SubCategoryIds ?? []
            }, index))
            .ToList();
        return (DomainResult.Success(), new BudgetAreaPlan(accountId, built, isCustomized: true));
    }

    /// <summary>The plan of an account that never saved its areas (or restored them): <see cref="DefaultBudgetAreas"/>.</summary>
    public static BudgetAreaPlan Default(AccountId accountId, IEnumerable<(SubCategoryId Id, Guid CategoryId)> spending)
    {
        var areas = DefaultBudgetAreas.For(spending)
            .Select((values, index) => BudgetArea.New(accountId, values, index))
            .ToList();
        return new BudgetAreaPlan(accountId, areas, isCustomized: false);
    }
}
