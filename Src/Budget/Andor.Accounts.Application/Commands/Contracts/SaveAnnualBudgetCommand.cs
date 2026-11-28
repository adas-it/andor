using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.AnnualBudgets;
using Andor.Authorizations.Domain;

namespace Andor.Accounts.Application.Commands.Contracts;

/// <summary>Replaces the planned amounts of <see cref="Year"/>; <see cref="ExpectedVersion"/> is the one the client loaded.</summary>
public record SaveAnnualBudgetCommand(
    AccountId AccountId,
    int Year,
    int ExpectedVersion,
    IReadOnlyList<AnnualBudgetLineValues> Lines,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken);
