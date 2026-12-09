using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Domain.FinancialMovements.Repositories;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Authorizations.Domain;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Movements;

public interface IMovementStatusService
{
    /// <summary>
    /// "Marcar paga" (spec dashboard §2.2): only the status (and optionally the date) change; the rest is sent back as it
    /// is, through the normal edit, so the history event and every rule of an edit apply.
    /// </summary>
    Task<ApplicationResult<FinancialMovementOutput?>> ChangeAsync(AccountId accountId, Guid movementId, string status, DateTime? date,
        ApplicationUser user, CancellationToken cancellationToken);
}

public sealed class MovementStatusService(IFinancialMovementQueriesRepository movements, IFinancialMovementCommandsService commands)
    : IMovementStatusService
{
    public async Task<ApplicationResult<FinancialMovementOutput?>> ChangeAsync(AccountId accountId, Guid movementId, string status,
        DateTime? date, ApplicationUser user, CancellationToken cancellationToken)
    {
        var next = status?.ToLowerInvariant() switch
        {
            "realized" => MovementStatus.Accomplished,
            "planned" => MovementStatus.Expected,
            _ => null,
        };
        if (next is null)
        {
            return ApplicationResult<FinancialMovementOutput?>.Failure([AccountErrors.InvalidStatus()]);
        }

        var movement = await movements.GetAnyAsync(accountId, FinancialMovementId.Load(movementId), cancellationToken);
        if (movement is null || movement.IsDeleted)
        {
            return ApplicationResult<FinancialMovementOutput?>.Failure(
            [
                new ErrorModel(ApplicationErrorCode.New(12229), $"Financial movement with ID '{movementId}' not found."),
            ]);
        }

        var data = new MovementData(
            date is { } d ? DateTime.SpecifyKind(d.Date.AddHours(12), DateTimeKind.Utc) : movement.Date,
            movement.Name,
            movement.Description,
            movement.Value,
            next,
            movement.SubCategoryId,
            movement.IsSplit ? movement.Lines.OrderBy(l => l.Order).Select(l => new MovementLineData(l.SubCategoryId, l.Value, l.Description)).ToList() : null,
            movement.PaymentMethodId,
            movement.InvoiceYear is { } y && movement.InvoiceMonth is { } m ? new InvoicePeriod.Invoice(y, m) : null,
            movement.InvoiceCardId,
            movement.Installment,
            movement.RecurrenceId)
        {
            Discount = movement.Discount,
            AutoRealize = movement.AutoRealize,
        };

        return await commands.EditAsync(new EditFinancialMovementCommand(accountId, movement.Id, data, user, cancellationToken));
    }
}
