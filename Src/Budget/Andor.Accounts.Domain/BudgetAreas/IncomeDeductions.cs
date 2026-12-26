using Andor.Accounts.Domain.SubCategories.ValueObjects;

namespace Andor.Accounts.Domain.BudgetAreas;

/// <summary>
/// What is taken from the income, before it is split among areas, in an account that never chose its own deductions:
/// social security and personal income tax (template subcategories, same ids in every account, also when renamed).
/// </summary>
public static class IncomeDeductions
{
    public static readonly Guid SocialSecurity = new("b66aad18-5f6d-467f-a43b-4383b2fe3015");
    public static readonly Guid PersonalIncomeTax = new("210212d5-4229-4a29-9501-401a089edb34");

    public static IReadOnlyList<SubCategoryId> Defaults { get; } =
        [SubCategoryId.Load(SocialSecurity), SubCategoryId.Load(PersonalIncomeTax)];
}
