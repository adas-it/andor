using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Commands;

namespace Andor.Accounts.Application.Commands.Contracts;

public sealed record MovementLineData(SubCategoryId SubCategoryId, decimal Value, string? Description);

/// <summary>A movement as sent by the client: ids, resolved against the account by the actor.</summary>
public sealed record MovementData(
    DateTime Date,
    string? Name,
    string? Description,
    decimal Value,
    MovementStatus? Status,
    SubCategoryId? SubCategoryId,
    IReadOnlyList<MovementLineData>? Lines,
    PaymentMethodId PaymentMethodId,
    InvoicePeriod.Invoice? Invoice = null,
    PaymentMethodId? InvoiceCardId = null,
    MovementInstallment? Installment = null,
    Guid? RecurrenceId = null);

public record AddFinancialMovementCommand(
    AccountId Id,
    MovementData Data,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>
{
    public FinancialMovementId FinancialMovementId { get; init; } = FinancialMovementId.New();
    public MovementOrigin Origin { get; init; } = MovementOrigin.Manual;
    public string? OriginDetail { get; init; }
}

public record EditFinancialMovementCommand(
    AccountId Id,
    FinancialMovementId FinancialMovementId,
    MovementData Data,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>
{
    /// <summary>The <c>X-Client: mobile</c> header (history origin).</summary>
    public bool Mobile { get; init; }
}

public record DeleteFinancialMovementCommand(
    AccountId Id,
    FinancialMovementId FinancialMovementId,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>
{
    public bool Mobile { get; init; }
}

public record RestoreFinancialMovementCommand(
    AccountId Id,
    FinancialMovementId FinancialMovementId,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>
{
    public bool Mobile { get; init; }
}

/// <summary>Restores the values before the movement's last edit (spec "Restaurar a versão anterior").</summary>
public record RevertFinancialMovementEditCommand(
    AccountId Id,
    FinancialMovementId FinancialMovementId,
    Guid EventId,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;
