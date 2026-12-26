using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.BudgetAreas;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Authorizations.Domain;

namespace Andor.Accounts.Application.Commands.Contracts;

/// <summary>Replaces every budget area of the account (spec metas-por-area).</summary>
public record SaveBudgetAreasCommand(
    AccountId AccountId,
    IReadOnlyList<BudgetAreaValues> Areas,
    IReadOnlyList<SubCategoryId>? Deductions,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken);

/// <summary>Removes the saved areas: the account goes back to the default ones.</summary>
public record ResetBudgetAreasCommand(
    AccountId AccountId,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken);
