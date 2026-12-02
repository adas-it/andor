using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Commands;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Commands.Contracts;

public record CreateCustomSubCategoryCommand(
    AccountId Id,
    Name Name,
    Description Description,
    CategoryId CategoryId,
    PaymentMethodId? DefaultPaymentMethodId,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>
{
    /// <summary>Id of the subcategory to create, chosen up front so the response can return it.</summary>
    public SubCategoryId SubCategoryId { get; init; } = SubCategoryId.New();
}
