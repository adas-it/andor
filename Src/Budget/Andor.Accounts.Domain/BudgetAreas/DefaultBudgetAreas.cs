using Andor.Accounts.Domain.SubCategories.ValueObjects;

namespace Andor.Accounts.Domain.BudgetAreas;

/// <summary>
/// The areas an account starts with (spec metas-por-area): 30% investments (savings), 5% education, 10% personal spending,
/// 55% day to day (default: everything else). The names are keys the client translates; once saved they are the user's.
/// Links go by the template subcategories, so a subcategory the user created counts in the default area.
/// </summary>
public static class DefaultBudgetAreas
{
    public const string InvestmentsName = "budget-area-investments";
    public const string EducationName = "budget-area-education";
    public const string PersonalName = "budget-area-personal";
    public const string DayToDayName = "budget-area-day-to-day";

    /// <summary>Template "education" category: all its template subcategories go to education.</summary>
    public static readonly Guid EducationCategory = new("97487a15-cc62-4452-8743-0492c8bcf70e");

    /// <summary>Template subcategory "personal-allowance" (Mesada Pessoal) of "personal".</summary>
    public static readonly Guid PersonalAllowance = new("8d2f4b6a-3c1e-4f7a-9b5d-2e6c8a1f0b47");

    /// <summary>Template subcategories "investments" and "private-pension" of "financial_services".</summary>
    public static readonly Guid[] Investments =
    [
        new("687f3df5-baad-45db-8ba0-a958fbce1913"),
        new("b331e327-2950-4271-aeb3-fadad062858f"),
    ];

    /// <summary>Colors of the default areas, then the palette of new ones (the client picks the next free one).</summary>
    public const string InvestmentsColor = "#00796B";
    public const string EducationColor = "#7E57C2";
    public const string PersonalColor = "#D84315";
    public const string DayToDayColor = "#1E88E5";

    public static IReadOnlyList<BudgetAreaValues> For(IEnumerable<(SubCategoryId Id, Guid CategoryId)> spending)
    {
        var subs = spending.ToList();
        var education = subs
            .Where(x => x.CategoryId == EducationCategory && IsTemplateOfEducation(x.Id.Value))
            .Select(x => x.Id)
            .ToList();

        return
        [
            new(null, InvestmentsName, InvestmentsColor, 30, IsDefault: false, IsSavings: true,
                [.. subs.Where(x => Investments.Contains(x.Id.Value)).Select(x => x.Id)]),
            new(null, EducationName, EducationColor, 5, IsDefault: false, IsSavings: false, education),
            new(null, PersonalName, PersonalColor, 10, IsDefault: false, IsSavings: false,
                [.. subs.Where(x => x.Id.Value == PersonalAllowance).Select(x => x.Id)]),
            new(null, DayToDayName, DayToDayColor, 55, IsDefault: true, IsSavings: false, []),
        ];
    }

    private static readonly Guid[] EducationTemplates =
    [
        new("934831fc-3a1a-4e76-b83f-3eab2a8442b4"), // monthly-payment
        new("bb9db1f0-765b-4c8b-a582-ffc18eecadb1"), // school supplies
        new("a5f40ccb-5d9b-45c3-bd0d-5bcfefe21fde"), // other courses
        new("343c37c6-ffab-4676-9fc9-baa680821907"), // school bus
    ];

    private static bool IsTemplateOfEducation(Guid id) => EducationTemplates.Contains(id);
}
