using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.RecurringMovements;
using Andor.Accounts.Domain.SubCategories.ValueObjects;

namespace Andor.Accounts.Application.Actors;

/// <summary>
/// The movements of one payslip (the gross income and its deductions) are one thing: deleting, restoring, moving to
/// another day, realizing and repeating one of them does the same to the others.
/// </summary>
public partial class AccountActor
{
    private async Task<IReadOnlyList<FinancialMovement>> PayslipSiblingsAsync(ICommandsAccountRepository repo, FinancialMovement movement,
        bool deleted, CancellationToken cancellationToken)
        => movement.PayslipId is { } payslip
            ? (await repo.PayslipMovementsAsync(_account!.Id, payslip, cancellationToken))
                .Where(m => m.Id != movement.Id && m.IsDeleted == deleted)
                .ToList()
            : [];

    /// <summary>
    /// After an edit of one movement of a payslip: a new date or status is the payslip's, and so is starting or stopping
    /// to repeat. Values and categories stay the edited line's own.
    /// </summary>
    private async Task ApplyToPayslipAsync(ICommandsAccountRepository repo, FinancialMovement edited, MovementState before,
        bool start, bool stop, Guid userId, DateTime now, CancellationToken cancellationToken)
    {
        var newDate = edited.Date != before.Date;
        var newStatus = edited.Status.Key != before.Status;
        if (!newDate && !newStatus && !start && !stop)
        {
            return;
        }

        foreach (var sibling in await PayslipSiblingsAsync(repo, edited, deleted: false, cancellationToken))
        {
            var previous = MovementState.Of(sibling);
            var previousRecurrence = sibling.RecurrenceId;
            var starts = start && previousRecurrence is null;
            var stops = stop && previousRecurrence is not null;
            var data = DataOf(sibling, previous) with
            {
                Date = newDate ? edited.Date : sibling.Date,
                Status = newStatus ? edited.Status : sibling.Status,
                RecurrenceId = RecurrenceAfterEdit(previousRecurrence, stops, starts),
            };
            var (_, details) = Resolve(data);
            if (details == null || _account!.ReviseFinancialMovement(sibling, details, userId, now).IsFailure)
            {
                continue;
            }

            await repo.UpsertFinancialMovement(sibling, cancellationToken);
            _account.RecordMovementHistory(sibling, Entry(MovementEventAction.Edited, userId, MovementEventOrigin.Web, now,
                MovementState.Diff(previous, MovementState.Of(sibling)), "payslip", before: previous));
            if (starts)
            {
                repo.AddRecurrence(RecurringMovement.FromMovement(sibling.RecurrenceId!.Value, sibling, userId, now));
            }
            else if (stops)
            {
                await StopRecurrenceAsync(repo, previousRecurrence!.Value, sibling.Date, userId, now, cancellationToken);
            }
        }
    }

    /// <summary>The movement as it is, to be revised with only what changes.</summary>
    private static MovementData DataOf(FinancialMovement movement, MovementState state)
        => new(state.Date, state.Name, state.Description, state.Value,
            MovementStatus.GetByKey<MovementStatus>(state.Status),
            state.SubCategoryId is { } sub ? SubCategoryId.Load(sub) : null,
            state.Lines.Count > 0
                ? state.Lines.Select(l => new MovementLineData(SubCategoryId.Load(l.SubCategoryId), l.Value, l.Description)).ToList()
                : null,
            PaymentMethodId.Load(state.PaymentMethodId),
            state.InvoiceYear is { } y && state.InvoiceMonth is { } m ? new InvoicePeriod.Invoice(y, m) : null,
            state.InvoiceCardId is { } card ? PaymentMethodId.Load(card) : null,
            movement.Installment, movement.RecurrenceId)
        {
            Type = movement.IsTransfer ? movement.Type : null,
            TransferKind = movement.TransferKind,
            Discount = state.Discount(),
            AssetId = movement.AssetId,
            AssetRole = movement.AssetRole,
            GoalId = movement.GoalId,
        };

    /// <summary>The recurrence itself and, for a payslip, the ones of its other movements.</summary>
    private async Task<IReadOnlyList<Guid>> RecurrencesStoppedWithAsync(ICommandsAccountRepository repo, RecurringMovement recurrence,
        CancellationToken cancellationToken)
        => recurrence.PayslipId is { } payslip
            ? (await repo.ActiveRecurrencesAsync(_account!.Id, cancellationToken))
                .Where(r => r.PayslipId == payslip)
                .Select(r => r.Id)
                .Append(recurrence.Id)
                .Distinct()
                .ToList()
            : [recurrence.Id];
}
