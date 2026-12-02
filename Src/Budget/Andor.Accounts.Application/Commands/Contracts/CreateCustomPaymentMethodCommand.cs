using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Commands;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Commands.Contracts;

public record CreateCustomPaymentMethodCommand(
    AccountId Id,
    Name Name,
    Description? Description,
    PaymentMethodKind Kind,
    CreditCardDetails? Card,
    string? Color,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>
{
    /// <summary>Chosen up front so the response can return the created method.</summary>
    public PaymentMethodId PaymentMethodId { get; init; } = PaymentMethodId.New();
}
