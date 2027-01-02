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
using Microsoft.Extensions.Logging;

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
            changed += await GenerateForRecurrenceAsync(repo, recurrence, today, now, extraOccupiedKeys: null, cancellationToken);
        }

        if (changed > 0)
        {
            await repo.PersistAsync(_account, cancellationToken);
        }

        return changed;
    }

    private async Task<int> GenerateForRecurrenceAsync(
        ICommandsAccountRepository repo,
        RecurringMovement recurrence,
        DateOnly today,
        DateTime now,
        IReadOnlySet<DateOnly>? extraOccupiedKeys,
        CancellationToken cancellationToken)
    {
        var movements = await repo.RecurrenceMovementsAsync(recurrence.Id, cancellationToken);
        var rule = recurrence.Rule;
        var occupied = movements.Select(m => rule.OccurrenceKey(m.EffectiveRecurrenceDate)).ToHashSet();
        occupied.Add(rule.OccurrenceKey(recurrence.EffectiveStartDate));
        if (extraOccupiedKeys is not null)
        {
            occupied.UnionWith(extraOccupiedKeys);
        }

        var changed = 0;
        foreach (var dueDate in recurrence.DatesDue(today))
        {
            var key = rule.OccurrenceKey(dueDate);
            if (!occupied.Add(key))
            {
                continue;
            }

            var dateTime = new DateTime(dueDate.Year, dueDate.Month, dueDate.Day, 12, 0, 0, DateTimeKind.Utc);
            if (await CreatePlannedAsync(repo, recurrence, dateTime, dueDate, now, cancellationToken))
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

        return changed;
    }

    /// <summary>False when the movement could not be created: the person sees the gap and adds it by hand.</summary>
    private async Task<bool> CreatePlannedAsync(ICommandsAccountRepository repo, RecurringMovement recurrence, DateTime date,
        DateOnly recurrenceDate, DateTime now, CancellationToken cancellationToken)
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
            Discount = recurrence.DiscountFor(recurrenceDate),
            RecurrenceDate = recurrenceDate,
        };
        var (resolved, details) = Resolve(data);
        if (details == null)
        {
            LogRecurrenceMaterializationFailure(recurrence, recurrenceDate, "resolve", resolved);
            return false; // a subcategory or method left the account
        }

        var (created, movement) = FinancialMovement.Create(FinancialMovementId.New(), details, _account!, recurrence.CreatedByUserId, now,
            MovementOrigin.Recurrence);
        if (movement == null)
        {
            LogRecurrenceMaterializationFailure(recurrence, recurrenceDate, "create", created);
            return false;
        }

        var added = _account!.AddFinancialMovement(movement, recurrence.CreatedByUserId);
        if (added.IsFailure)
        {
            LogRecurrenceMaterializationFailure(recurrence, recurrenceDate, "add", added);
            _account.ResetNotifications();
            return false;
        }

        await repo.UpsertFinancialMovement(movement, cancellationToken);
        _account.RecordMovementHistory(movement, Entry(MovementEventAction.Created, recurrence.CreatedByUserId,
            MovementEventOrigin.Recurrence, now, MovementState.Diff(null, MovementState.Of(movement))));
        var cashback = await SyncCashbackAsync(repo, movement, null, recurrence.CreatedByUserId, now,
            MovementOrigin.Recurrence, cancellationToken);
        if (cashback.IsFailure)
        {
            LogRecurrenceMaterializationFailure(recurrence, recurrenceDate, "cashback", cashback);
            _account.ResetNotifications();
        }

        return true;
    }

    private void LogRecurrenceMaterializationFailure(RecurringMovement recurrence, DateOnly recurrenceDate, string stage, DomainResult failure)
    {
        var logger = _serviceProvider.GetService<ILogger<AccountActor>>();
        if (logger is null)
        {
            return;
        }

        var errors = string.Join("; ", failure.Errors.Select(e => $"{e.FieldName}({e.Error}): {e.Message}"));
        logger.LogWarning(
            "Failed to materialize recurring movement {RecurrenceId} for account {AccountId} on {RecurrenceDate} at stage {Stage}: {Errors}",
            recurrence.Id, _account!.Id.Value, recurrenceDate, stage, errors);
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

    /// <summary>Stops after the occurrence of <paramref name="lastDate"/> and deletes the later planned ones nobody edited.</summary>
    private async Task StopRecurrenceAsync(ICommandsAccountRepository repo, Guid recurrenceId, DateTime lastDate, Guid userId, DateTime now,
        CancellationToken cancellationToken, DateOnly? lastOccurrenceDate = null)
    {
        var recurrence = await repo.GetRecurrenceAsync(recurrenceId, cancellationToken);
        if (recurrence == null || recurrence.AccountId != _account!.Id.Value)
        {
            return;
        }

        var cutoff = lastOccurrenceDate ?? DateOnly.FromDateTime(lastDate);
        recurrence.Stop(lastDate, userId, now);
        repo.UpdateRecurrence(recurrence);
        var future = (await repo.RecurrenceMovementsAsync(recurrenceId, cancellationToken))
            .Where(m => !m.IsDeleted && m.EffectiveRecurrenceDate > cutoff && m.Status != MovementStatus.Accomplished && m.UpdatedByUserId == null);
        foreach (var movement in future)
        {
            var children = await repo.GetChildMovementsAsync(movement.Id, cancellationToken);
            var (removed, deletedChildren) = _account.RemoveFinancialMovementWithChildren(movement, userId, children);
            if (removed.IsSuccess)
            {
                foreach (var deleted in deletedChildren.Prepend(movement))
                {
                    await repo.UpsertFinancialMovement(deleted, cancellationToken);
                    _account.RecordMovementHistory(deleted, Entry(MovementEventAction.Deleted, userId, MovementEventOrigin.System,
                        now, originDetail: "recurrence_stopped", before: MovementState.Of(deleted)));
                }
            }
            else
            {
                _account.ResetNotifications();
            }
        }
    }

    /// <summary>"Este e os próximos" (in place): the template follows the edit, and so do the future planned movements.</summary>
    private async Task ApplyToFutureAsync(ICommandsAccountRepository repo, Guid recurrenceId, FinancialMovement edited,
        MovementDetails details, bool keepDayAnchor, Guid userId, DateTime now, CancellationToken cancellationToken)
    {
        var recurrence = await repo.GetRecurrenceAsync(recurrenceId, cancellationToken);
        if (recurrence == null || recurrence.AccountId != _account!.Id.Value)
        {
            return;
        }

        recurrence.UpdateFrom(edited, userId, now, keepDayAnchor);
        repo.UpdateRecurrence(recurrence);
        var editedOccDate = edited.EffectiveRecurrenceDate;
        var future = (await repo.RecurrenceMovementsAsync(recurrenceId, cancellationToken))
            .Where(m => !m.IsDeleted && m.Id != edited.Id && m.EffectiveRecurrenceDate > editedOccDate && m.Status != MovementStatus.Accomplished);
        foreach (var movement in future)
        {
            var before = MovementState.Of(movement);
            var nextDate = keepDayAnchor ? movement.Date : recurrence.DateIn(MonthOf(movement.Date));
            var nextRecDate = keepDayAnchor ? movement.EffectiveRecurrenceDate : DateOnly.FromDateTime(nextDate);
            var next = details with
            {
                Date = nextDate,
                Status = MovementStatus.Expected,
                Invoice = null,
                RecurrenceDate = nextRecDate,
                Discount = recurrence.DiscountFor(DateOnly.FromDateTime(nextDate)),
            };
            if (_account.ReviseFinancialMovement(movement, next, userId, now).IsSuccess)
            {
                await repo.UpsertFinancialMovement(movement, cancellationToken);
                _account.RecordMovementHistory(movement, Entry(MovementEventAction.Edited, userId, MovementEventOrigin.Web, now,
                    MovementState.Diff(before, MovementState.Of(movement)), "apply_to_future", before: before));
                var cashback = await SyncCashbackAsync(repo, movement, await CashbackCreditOfAsync(repo, movement, cancellationToken),
                    userId, now, MovementOrigin.System, cancellationToken);
                if (cashback.IsFailure)
                {
                    _account.ResetNotifications();
                }
            }
            else
            {
                _account.ResetNotifications();
            }
        }
    }

    /// <summary>
    /// New series from <paramref name="edited"/> onwards: stops the old recurrence before this occurrence, moves later
    /// planned movements (including edited ones) to trash, creates the new recurrence, and generates its planned horizon
    /// while skipping keys occupied by later realized movements of the old recurrence. Saved in the same unit of work.
    /// </summary>
    private async Task ReplaceWithNewSeriesAsync(
        ICommandsAccountRepository repo,
        RecurringMovement? oldRecurrence,
        DateOnly oldOccurrenceDate,
        Guid newRecurrenceId,
        RecurrenceRule newRule,
        FinancialMovement edited,
        Guid userId,
        DateTime now,
        CancellationToken cancellationToken,
        Guid? payslipSeries = null)
    {
        var extraOccupied = new HashSet<DateOnly>();

        if (oldRecurrence is not null && oldRecurrence.AccountId == _account!.Id.Value)
        {
            oldRecurrence.StopBefore(oldOccurrenceDate, userId, now);
            repo.UpdateRecurrence(oldRecurrence);

            var oldMovements = await repo.RecurrenceMovementsAsync(oldRecurrence.Id, cancellationToken);
            foreach (var later in oldMovements.Where(m => !m.IsDeleted && m.Id != edited.Id && m.EffectiveRecurrenceDate > oldOccurrenceDate))
            {
                if (later.Status == MovementStatus.Accomplished)
                {
                    extraOccupied.Add(newRule.OccurrenceKey(later.EffectiveRecurrenceDate));
                    continue;
                }

                var children = await repo.GetChildMovementsAsync(later.Id, cancellationToken);
                var (removed, deletedChildren) = _account.RemoveFinancialMovementWithChildren(later, userId, children);
                if (removed.IsSuccess)
                {
                    foreach (var deleted in deletedChildren.Prepend(later))
                    {
                        await repo.UpsertFinancialMovement(deleted, cancellationToken);
                        _account.RecordMovementHistory(deleted, Entry(MovementEventAction.Deleted, userId, MovementEventOrigin.System,
                            now, originDetail: FinancialMovementOriginDetails.RecurrenceChanged, before: MovementState.Of(deleted)));
                    }
                }
                else
                {
                    _account.ResetNotifications();
                }
            }
        }

        var newRecurrence = RecurringMovement.FromMovement(newRecurrenceId, edited, userId, now, newRule, payslipSeries);
        repo.AddRecurrence(newRecurrence);
        await GenerateForRecurrenceAsync(repo, newRecurrence, DateOnly.FromDateTime(now), now, extraOccupied, cancellationToken);
    }

    /// <summary>
    /// <c>DELETE ?scope=following</c> on a repeating movement: stops the recurrence before this occurrence and returns
    /// every later non-realized occurrence (edited or not) to be deleted together.
    /// </summary>
    private async Task<IReadOnlyList<FinancialMovement>> FollowingRecurrenceMovementsAndStopAsync(
        ICommandsAccountRepository repo,
        FinancialMovement movement,
        Guid userId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (movement.RecurrenceId is not { } recurrenceId)
        {
            return [];
        }

        var recurrence = await repo.GetRecurrenceAsync(recurrenceId, cancellationToken);
        if (recurrence == null || recurrence.AccountId != _account!.Id.Value)
        {
            return [];
        }

        var thisOccurrenceDate = movement.EffectiveRecurrenceDate;
        var toDelete = new List<FinancialMovement>();
        foreach (var id in await RecurrencesStoppedWithAsync(repo, recurrence, cancellationToken))
        {
            var rec = id == recurrence.Id ? recurrence : await repo.GetRecurrenceAsync(id, cancellationToken);
            if (rec is null || rec.AccountId != _account.Id.Value)
            {
                continue;
            }

            rec.StopBefore(thisOccurrenceDate, userId, now);
            repo.UpdateRecurrence(rec);

            var laterPlanned = (await repo.RecurrenceMovementsAsync(id, cancellationToken))
                .Where(m => !m.IsDeleted && m.Id != movement.Id && m.EffectiveRecurrenceDate > thisOccurrenceDate &&
                            m.Status != MovementStatus.Accomplished);
            toDelete.AddRange(laterPlanned);
        }

        return toDelete;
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
