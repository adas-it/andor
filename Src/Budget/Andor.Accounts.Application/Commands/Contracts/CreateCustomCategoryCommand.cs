using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Commands;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Commands.Contracts;

public record CreateCustomCategoryCommand(
    AccountId Id,
    Name Name,
    Description Description,
    MovementType Type,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>
{
    public string? Avatar { get; init; }

    public string? Color { get; init; }

    /// <summary>Chosen up front so the response can return the created category.</summary>
    public CategoryId CategoryId { get; init; } = CategoryId.New();
}
