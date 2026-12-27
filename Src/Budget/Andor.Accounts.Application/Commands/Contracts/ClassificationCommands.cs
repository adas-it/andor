using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Commands;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Commands.Contracts;

// Editing the account's categories, subcategories and payment methods (spec "Categorias e Formas de Pagamento").

public record UpdateCategoryCommand(
    AccountId Id,
    CategoryId CategoryId,
    Name Name,
    Description? Description,
    string? Avatar,
    string? Color,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;

public record DeleteCategoryCommand(
    AccountId Id,
    CategoryId CategoryId,
    bool DiscardTrashed,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;

public record SetCategoryActiveCommand(
    AccountId Id,
    CategoryId CategoryId,
    bool IsActive,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;

public record UpdateSubCategoryCommand(
    AccountId Id,
    SubCategoryId SubCategoryId,
    Name Name,
    Description? Description,
    CategoryId CategoryId,
    PaymentMethodId? DefaultPaymentMethodId,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;

public record DeleteSubCategoryCommand(
    AccountId Id,
    SubCategoryId SubCategoryId,
    bool DiscardTrashed,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;

public record SetSubCategoryActiveCommand(
    AccountId Id,
    SubCategoryId SubCategoryId,
    bool IsActive,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;

public record UpdatePaymentMethodCommand(
    AccountId Id,
    PaymentMethodId PaymentMethodId,
    Name Name,
    Description? Description,
    CreditCardDetails? Card,
    string? Color,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;

/// <summary>Puts the card's purchases in the invoices of its current closing day (after the day changed).</summary>
public record ReassignCardInvoicesCommand(
    AccountId Id,
    PaymentMethodId PaymentMethodId,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;

public record SetPaymentMethodActiveCommand(
    AccountId Id,
    PaymentMethodId PaymentMethodId,
    bool IsActive,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;

public record DeletePaymentMethodCommand(
    AccountId Id,
    PaymentMethodId PaymentMethodId,
    bool DiscardTrashed,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;

public record SetCategoryPeriodCommand(
    AccountId Id,
    CategoryId CategoryId,
    DateOnly? From,
    DateOnly? To,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;

public record SetSubCategoryPeriodCommand(
    AccountId Id,
    SubCategoryId SubCategoryId,
    DateOnly? From,
    DateOnly? To,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;

public record SetPaymentMethodPeriodCommand(
    AccountId Id,
    PaymentMethodId PaymentMethodId,
    DateOnly? From,
    DateOnly? To,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;
