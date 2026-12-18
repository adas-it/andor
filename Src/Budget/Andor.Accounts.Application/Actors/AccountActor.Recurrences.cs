using Akka.Actor;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.RecurringMovements;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.Application.Actors;

/// <summary>
/// "Repeat every month": generation of the planned movements of each recurrence (idempotent per recurrence + month),
/// realization of the card purchases whose day arrived, "este e os próximos" and stopping.
/// </summary>
public partial class AccountActor
{
    private void ReadyRecurrences()
    {
        ReceiveAsync<GenerateRecurringMovementsCommand>(async cmd =>
        {
            var changed = await GenerateRecurrencesAsync(DateOnly.FromDateTime(DateTime.UtcNow), cmd.CancellationToken);
            Sender.Tell((DomainResult.Success(), changed));
        });
        ReceiveAsync<StopRecurringMovementCommand>(HandleStopRecurrenceAsync);
        ReceiveAsync<RealizeDueMovementsCommand>(HandleRealizeDueAsync);
    }

    private static DateOnly MonthOf(DateTime date) => new(date.Year, date.Month, 1);

    /// <summary>Creates the missing planned movements and realizes the due card purchases. Returns how many changed.</summary>
    private async Task<int> GenerateRecurrencesAsync(DateOnly today, CancellationToken cancellationToken)
    {
        using var scope = _serviceProvider.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
        var recurrences = await repo.ActiveRecurrencesAsync(_account!.Id, cancellationToken);
        var now = DateTime.UtcNow;
        var changed = 0;

        foreach (var recurrence in recurrences)
        {
            var movements = await repo.RecurrenceMovementsAsync(recurrence.Id, cancellationToken);
            var existing = movements.Select(m => MonthOf(m.Date)).ToHashSet();
            existing.Add(recurrence.StartMonth);

            foreach (var month in recurrence.MonthsDue(today).Where(m => !existing.Contains(m)))
            {
                if (await CreatePlannedAsync(repo, recurrence, recurrence.DateIn(month), now, cancellationToken))
                {
                    changed++;
                }
            }

            // a planned card purchase becomes realized on its day
            foreach (var due in movements.Where(m => !m.IsDeleted && m.IsCreditPurchase && m.Status != MovementStatus.Accomplished &&
                                                     DateOnly.FromDateTime(m.Date) <= today))
            {
                await RealizeAsync(repo, due, recurrence.CreatedByUserId, now, cancellationToken);
                changed++;
            }
        }

        if (changed > 0)
        {
            await repo.PersistAsync(_account, cancellationToken);
        }

        return changed;
    }

    /// <summary>False when the movement could not be created: the person sees the gap and adds it by hand.</summary>
    private async Task<bool> CreatePlannedAsync(ICommandsAccountRepository repo, RecurringMovement recurrence, DateTime date, DateTime now,
        CancellationToken cancellationToken)
    {
        var data = new MovementData(date, recurrence.Name, recurrence.Description, recurrence.Value,
            MovementStatus.Expected,
            recurrence.SubCategoryId is { } sub ? SubCategoryId.Load(sub) : null,
            recurrence.Lines.Count > 0
                ? recurrence.Lines.Select(l => new MovementLineData(SubCategoryId.Load(l.SubCategoryId), l.Value, l.Description)).ToList()
                : null,
            PaymentMethodId.Load(recurrence.PaymentMethodId), null,
            recurrence.InvoiceCardId is { } card ? PaymentMethodId.Load(card) : null, null, recurrence.Id)
        {
            PayslipId = recurrence.PayslipIn(MonthOf(date)),
            AutoRealize = recurrence.AutoRealize,
        };
        var (_, details) = Resolve(data);
        if (details == null)
        {
            return false; // a subcategory or method left the account
        }

        var (_, movement) = FinancialMovement.Create(FinancialMovementId.New(), details, _account!, recurrence.CreatedByUserId, now,
            MovementOrigin.Recurrence);
        if (movement == null || _account!.AddFinancialMovement(movement, recurrence.CreatedByUserId).IsFailure)
        {
            return false;
        }

        await repo.UpsertFinancialMovement(movement, cancellationToken);
        _account.RecordMovementHistory(movement, Entry(MovementEventAction.Created, recurrence.CreatedByUserId,
            MovementEventOrigin.Recurrence, now, MovementState.Diff(null, MovementState.Of(movement))));
        return true;
    }

    private async Task RealizeAsync(ICommandsAccountRepository repo, FinancialMovement due, Guid userId, DateTime now,
        CancellationToken cancellationToken, string originDetail = "recurrence")
    {
        var before = MovementState.Of(due);
        var previous = due.Status;
        _ = due.MarkRealized(null, now);
        _account!.RecordStatusChange(due, previous, userId);
        await repo.UpsertFinancialMovement(due, cancellationToken);
        _account.RecordMovementHistory(due, Entry(MovementEventAction.StatusChanged, null, MovementEventOrigin.System, now,
            MovementState.Diff(before, MovementState.Of(due)), originDetail));
    }

    /// <summary>
    /// The planned movements that realize themselves: each goes through <see cref="RealizeAsync"/> (status, history as
    /// "Assistente Pessoal: Larito" and the events of any status change). Replies with what was realized.
    /// </summary>
    private async Task HandleRealizeDueAsync(RealizeDueMovementsCommand cmd)
    {
        using var scope = _serviceProvider.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
        var due = await repo.AutoRealizableMovementsAsync(_account!.Id, cmd.Today, cmd.CancellationToken);
        var now = DateTime.UtcNow;
        var realized = new List<RealizedMovement>();
        foreach (var movement in due.Where(m => m.IsDueForAutoRealize(cmd.Today)))
        {
            await RealizeAsync(repo, movement, movement.CreatedByUserId, now, cmd.CancellationToken, FinancialMovementOriginDetails.Larito);
            realized.Add(new RealizedMovement(movement.Id.Value, movement.Name, movement.Value, movement.Date));
        }

        if (realized.Count > 0)
        {
            _account.RaiseMovementsAutoRealized(cmd.Today,
                realized.Select(x => new AutoRealizedMovementItem(x.Id, x.Name, x.Value, x.Date)).ToList());
            await repo.PersistAsync(_account, cmd.CancellationToken);
        }

        Sender.Tell((DomainResult.Success(), (IReadOnlyList<RealizedMovement>)realized));
    }

    /// <summary>Stops after the month of <paramref name="lastDate"/> and deletes the later planned ones nobody edited.</summary>
    private async Task StopRecurrenceAsync(ICommandsAccountRepository repo, Guid recurrenceId, DateTime lastDate, Guid userId, DateTime now,
        CancellationToken cancellationToken)
    {
        var recurrence = await repo.GetRecurrenceAsync(recurrenceId, cancellationToken);
        if (recurrence == null || recurrence.AccountId != _account!.Id.Value)
        {
            return;
        }

        recurrence.Stop(lastDate, userId, now);
        repo.UpdateRecurrence(recurrence);
        var future = (await repo.RecurrenceMovementsAsync(recurrenceId, cancellationToken))
            .Where(m => !m.IsDeleted && m.Date > lastDate && m.Status != MovementStatus.Accomplished && m.UpdatedByUserId == null);
        foreach (var movement in future)
        {
            if (_account.RemoveFinancialMovement(movement, userId).IsSuccess)
            {
                await repo.UpsertFinancialMovement(movement, cancellationToken);
                _account.RecordMovementHistory(movement, Entry(MovementEventAction.Deleted, userId, MovementEventOrigin.System,
                    now, originDetail: "recurrence_stopped"));
            }
        }
    }

    /// <summary>"Este e os próximos": the template follows the edit, and so do the future planned movements.</summary>
    private async Task ApplyToFutureAsync(ICommandsAccountRepository repo, Guid recurrenceId, FinancialMovement edited,
        MovementDetails details, Guid userId, DateTime now, CancellationToken cancellationToken)
    {
        var recurrence = await repo.GetRecurrenceAsync(recurrenceId, cancellationToken);
        if (recurrence == null || recurrence.AccountId != _account!.Id.Value)
        {
            return;
        }

        recurrence.UpdateFrom(edited, userId, now);
        repo.UpdateRecurrence(recurrence);
        var future = (await repo.RecurrenceMovementsAsync(recurrenceId, cancellationToken))
            .Where(m => !m.IsDeleted && m.Id != edited.Id && m.Date > edited.Date && m.Status != MovementStatus.Accomplished);
        foreach (var movement in future)
        {
            var before = MovementState.Of(movement);
            var next = details with
            {
                Date = recurrence.DateIn(MonthOf(movement.Date)),
                Status = MovementStatus.Expected,
                Invoice = null,
            };
            if (_account.ReviseFinancialMovement(movement, next, userId, now).IsSuccess)
            {
                await repo.UpsertFinancialMovement(movement, cancellationToken);
                _account.RecordMovementHistory(movement, Entry(MovementEventAction.Edited, userId, MovementEventOrigin.Web, now,
                    MovementState.Diff(before, MovementState.Of(movement)), "apply_to_future", before: before));
            }
        }
    }

    private async Task HandleStopRecurrenceAsync(StopRecurringMovementCommand cmd)
    {
        using var scope = _serviceProvider.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
        var recurrence = await repo.GetRecurrenceAsync(cmd.RecurrenceId, cmd.CancellationToken);
        if (recurrence == null || recurrence.AccountId != _account!.Id.Value)
        {
            Sender.Tell((NotFound("recurrenceId", "Recurring movement not found.",
                Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.RecurrenceNotFound), 0));
            return;
        }

        var membership = _account.CheckMember(cmd.CurrentUser.UserId);
        if (membership.IsFailure)
        {
            Sender.Tell((membership, 0));
            return;
        }

        var now = DateTime.UtcNow;
        foreach (var id in await RecurrencesStoppedWithAsync(repo, recurrence, cmd.CancellationToken))
        {
            await StopRecurrenceAsync(repo, id, now, cmd.CurrentUser.UserId, now, cmd.CancellationToken);
        }

        await repo.PersistAsync(_account, cmd.CancellationToken);
        Sender.Tell((DomainResult.Success(), 1));
    }
}
