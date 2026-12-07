using Akka.Actor;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.Application.Actors;

/// <summary>
/// Movement commands. Every change writes its history event (<see cref="FinancialMovementEvent"/>) in the same save as
/// the movement itself, so the history is never missing a step.
/// </summary>
public partial class AccountActor
{
    private static DomainResult NotFound(string field, string message, DomainErrorCode code)
        => DomainResult.Failure(errors: [new Notification(field, message, code)]);

    /// <summary>Resolves the ids of the request against the instances already hanging off the account.</summary>
    private (DomainResult, MovementDetails?) Resolve(MovementData data)
    {
        var errors = new List<Notification>();
        var pmLink = _account!.PaymentMethods.FirstOrDefault(x => x.PaymentMethodId == data.PaymentMethodId);
        if (pmLink == null)
        {
            errors.Add(new(nameof(data.PaymentMethodId), "PaymentMethod not found.", AccountErrorCode.FinancialMovementPaymentMethodNotFound));
        }

        Andor.Accounts.Domain.SubCategories.SubCategory? sub = null;
        if (data.SubCategoryId is { } subId)
        {
            sub = _account.SubCategories.FirstOrDefault(x => x.SubCategoryId == subId)?.SubCategory;
            if (sub == null)
            {
                errors.Add(new(nameof(data.SubCategoryId), "SubCategory not found.", AccountErrorCode.FinancialMovementSubCategoryNotFound));
            }
        }

        List<MovementLineValues>? lines = null;
        if (data.Lines is { Count: > 0 })
        {
            lines = [];
            foreach (var line in data.Lines)
            {
                var lineSub = _account.SubCategories.FirstOrDefault(x => x.SubCategoryId == line.SubCategoryId)?.SubCategory;
                if (lineSub == null)
                {
                    errors.Add(new("lines", "SubCategory not found.", AccountErrorCode.FinancialMovementSubCategoryNotFound));
                    continue;
                }

                lines.Add(new MovementLineValues(lineSub, line.Value, line.Description));
            }
        }

        Andor.Accounts.Domain.PaymentMethods.PaymentMethod? card = null;
        if (data.InvoiceCardId is { } cardId)
        {
            card = _account.PaymentMethods.FirstOrDefault(x => x.PaymentMethodId == cardId)?.PaymentMethod;
            if (card == null)
            {
                errors.Add(new(nameof(data.InvoiceCardId), "Card not found.", AccountErrorCode.FinancialMovementPaymentMethodNotFound));
            }
        }

        if (errors.Count > 0)
        {
            return (DomainResult.Failure(errors: errors), null);
        }

        return (DomainResult.Success(), new MovementDetails(data.Date, data.Name, data.Description, data.Value, pmLink!.RequiredPaymentMethod,
            data.Status, sub, lines, data.Type, data.Invoice, card, data.Installment, data.RecurrenceId, data.TransferKind));
    }

    private async Task HandleAddFinancialMovementAsync(AddFinancialMovementCommand cmd)
    {
        var (resolved, details) = Resolve(cmd.Data);
        if (details == null)
        {
            Sender.Tell((resolved, (FinancialMovement?)null));
            return;
        }

        if (details.Type == Andor.Accounts.Domain.MovementTypes.MovementType.Transfer || cmd.FeeValue is not null)
        {
            await AddTransferAsync(cmd, details);
            return;
        }

        if (cmd.ParentMovementId is { } parentId)
        {
            await AddFeeOfAdvanceAsync(cmd, details, parentId);
            return;
        }

        var now = DateTime.UtcNow;
        Guid? recurrenceId = cmd.RepeatMonthly ? Guid.NewGuid() : null;
        if (recurrenceId is not null)
        {
            details = details with { RecurrenceId = recurrenceId };
        }

        var (created, movement) = FinancialMovement.Create(cmd.FinancialMovementId, details, _account!, cmd.CurrentUser.UserId, now,
            cmd.Origin, cmd.OriginDetail);
        if (movement == null)
        {
            Sender.Tell((created, (FinancialMovement?)null));
            return;
        }

        using var scope = _serviceProvider.CreateScope();
        var monthlyLimit = await LimitAsync(scope.ServiceProvider, _account!.BillingOwnerUserId,
            EntitlementCatalog.Limits.MonthlyTransactionsMax, cmd.CancellationToken);
        var inMonth = await scope.ServiceProvider.GetRequiredService<IAccountUsageQueries>()
            .CountTransactionsInMonthAsync(_account.Id.Value, movement.Date, cmd.CancellationToken);

        var result = _account.AddFinancialMovement(movement, cmd.CurrentUser.UserId, monthlyLimit, inMonth);

        if (result.IsSuccess && _account.Events.Count > 0)
        {
            var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
            await repo.UpsertFinancialMovement(movement, cmd.CancellationToken);
            repo.AddMovementEvent(FinancialMovementEvent.New(movement, MovementEventAction.Created, cmd.CurrentUser.UserId,
                FinancialMovementEvent.OriginOf(cmd.Origin), now, MovementState.Diff(null, MovementState.Of(movement)), cmd.OriginDetail));
            if (recurrenceId is { } rid)
            {
                repo.AddRecurrence(Andor.Accounts.Domain.RecurringMovements.RecurringMovement.FromMovement(rid, movement,
                    cmd.CurrentUser.UserId, now));
            }

            await repo.PersistAsync(_account, cmd.CancellationToken);
            if (recurrenceId is not null)
            {
                await GenerateRecurrencesAsync(DateOnly.FromDateTime(now), cmd.CancellationToken);
            }
        }

        Sender.Tell((result, result.IsSuccess ? movement : null));
    }

    private async Task<(ICommandsAccountRepository Repo, FinancialMovement? Movement, IServiceScope Scope)> LoadMovementAsync(
        Andor.Accounts.Domain.FinancialMovements.ValueObjects.FinancialMovementId id, CancellationToken cancellationToken)
    {
        var scope = _serviceProvider.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
        var movement = await repo.GetFinancialMovementByIdAsync(id, cancellationToken);
        return (repo, movement is not null && movement.AccountId == _account!.Id ? movement : null, scope);
    }

    private static DomainResult MovementNotFound()
        => NotFound("financialMovementId", "Financial movement not found.", AccountErrorCode.FinancialMovementNotFound);

    /// <summary>The type never changes: without one in the request, the movement keeps its own.</summary>
    private static MovementData KeepingType(MovementData data, FinancialMovement movement) => data with
    {
        Type = data.Type ?? (movement.IsTransfer ? movement.Type : null),
        TransferKind = data.TransferKind ?? movement.TransferKind,
    };

    private static Guid? RecurrenceAfterEdit(Guid? previous, bool stop, bool start)
    {
        if (stop)
        {
            return null;
        }

        return start ? Guid.NewGuid() : previous;
    }

    private async Task ApplyIfAskedAsync(Andor.Accounts.Domain.Accounts.Repositories.ICommandsAccountRepository repo,
        EditFinancialMovementCommand cmd, Guid? recurrenceId, FinancialMovement movement, MovementDetails details, DateTime now)
    {
        if (cmd.ApplyToFuture && recurrenceId is { } id)
        {
            await ApplyToFutureAsync(repo, id, movement, details, cmd.CurrentUser.UserId, now, cmd.CancellationToken);
        }
    }

    private async Task HandleEditFinancialMovementAsync(EditFinancialMovementCommand cmd)
    {
        var (repo, movement, scope) = await LoadMovementAsync(cmd.FinancialMovementId, cmd.CancellationToken);
        using var _ = scope;
        if (movement == null || movement.IsDeleted)
        {
            Sender.Tell((MovementNotFound(), (FinancialMovement?)null));
            return;
        }

        var (resolved, details) = Resolve(KeepingType(cmd.Data, movement));
        if (details == null)
        {
            Sender.Tell((resolved, (FinancialMovement?)null));
            return;
        }

        var now = DateTime.UtcNow;
        var previousRecurrence = movement.RecurrenceId;
        var stop = previousRecurrence is not null && cmd.RepeatMonthly == false;
        var start = previousRecurrence is null && cmd.RepeatMonthly == true;
        var recurrenceId = RecurrenceAfterEdit(previousRecurrence, stop, start);
        details = details with { RecurrenceId = recurrenceId };

        var before = MovementState.Of(movement);
        var result = _account!.ReviseFinancialMovement(movement, details, cmd.CurrentUser.UserId, now);

        if (result.IsSuccess)
        {
            var after = MovementState.Of(movement);
            var diffs = MovementState.Diff(before, after);
            _account.RaiseMovementChangedByOther(movement, "edited", diffs, cmd.CurrentUser.UserId);
            await repo.UpsertFinancialMovement(movement, cmd.CancellationToken);
            repo.AddMovementEvent(FinancialMovementEvent.New(movement, MovementEventAction.Edited, cmd.CurrentUser.UserId,
                cmd.Mobile ? MovementEventOrigin.Mobile : MovementEventOrigin.Web, now, diffs, before: before));

            if (start)
            {
                repo.AddRecurrence(Andor.Accounts.Domain.RecurringMovements.RecurringMovement.FromMovement(recurrenceId!.Value, movement,
                    cmd.CurrentUser.UserId, now));
            }
            else if (stop)
            {
                await StopRecurrenceAsync(repo, previousRecurrence!.Value, movement.Date, cmd.CurrentUser.UserId, now, cmd.CancellationToken);
            }
            else
            {
                await ApplyIfAskedAsync(repo, cmd, recurrenceId, movement, details, now);
            }

            await repo.PersistAsync(_account, cmd.CancellationToken);
            if (start)
            {
                await GenerateRecurrencesAsync(DateOnly.FromDateTime(now), cmd.CancellationToken);
            }
        }

        Sender.Tell((result, result.IsSuccess ? movement : null));
    }

    private async Task HandleDeleteFinancialMovementAsync(DeleteFinancialMovementCommand cmd)
    {
        var (repo, movement, scope) = await LoadMovementAsync(cmd.FinancialMovementId, cmd.CancellationToken);
        using var _ = scope;
        if (movement == null || movement.IsDeleted)
        {
            Sender.Tell((MovementNotFound(), (FinancialMovement?)null));
            return;
        }

        var children = await repo.GetChildMovementsAsync(movement.Id, cmd.CancellationToken);
        var (result, deletedChildren) = _account!.RemoveFinancialMovementWithChildren(movement, cmd.CurrentUser.UserId, children);

        if (result.IsSuccess)
        {
            _account.RaiseMovementChangedByOther(movement, "deleted", [], cmd.CurrentUser.UserId);
            // the state goes with the event: after the 30-day purge it is all the 12-month account history has left
            foreach (var deleted in deletedChildren.Prepend(movement))
            {
                await repo.UpsertFinancialMovement(deleted, cmd.CancellationToken);
                repo.AddMovementEvent(FinancialMovementEvent.New(deleted, MovementEventAction.Deleted, cmd.CurrentUser.UserId,
                    cmd.Mobile ? MovementEventOrigin.Mobile : MovementEventOrigin.Web, deleted.DeletedAt ?? DateTime.UtcNow,
                    before: MovementState.Of(deleted)));
            }

            await repo.PersistAsync(_account, cmd.CancellationToken);
        }

        Sender.Tell((result, result.IsSuccess ? movement : null));
    }

    private async Task HandleRestoreFinancialMovementAsync(RestoreFinancialMovementCommand cmd)
    {
        var (repo, movement, scope) = await LoadMovementAsync(cmd.FinancialMovementId, cmd.CancellationToken);
        using var _ = scope;
        if (movement == null)
        {
            Sender.Tell((MovementNotFound(), (FinancialMovement?)null));
            return;
        }

        var now = DateTime.UtcNow;
        var parent = movement.ParentMovementId is { } parentId ? await repo.GetFinancialMovementByIdAsync(parentId, cmd.CancellationToken) : null;
        var children = await repo.GetChildMovementsAsync(movement.Id, cmd.CancellationToken);
        var (result, restoredChildren) = _account!.RestoreFinancialMovementWithChildren(movement, cmd.CurrentUser.UserId, now, parent, children);

        if (result.IsSuccess)
        {
            foreach (var restored in restoredChildren.Prepend(movement))
            {
                await repo.UpsertFinancialMovement(restored, cmd.CancellationToken);
                repo.AddMovementEvent(FinancialMovementEvent.New(restored, MovementEventAction.Restored, cmd.CurrentUser.UserId,
                    cmd.Mobile ? MovementEventOrigin.Mobile : MovementEventOrigin.Web, now));
            }

            await repo.PersistAsync(_account, cmd.CancellationToken);
        }

        Sender.Tell((result, result.IsSuccess ? movement : null));
    }

    /// <summary>
    /// Applies the "before" values of the latest edit that was not reverted yet, writes a Reverted event (with its own
    /// diffs) and raises <see cref="FinancialMovementEditRevertedDomainEvent"/> so the editor is told.
    /// </summary>
    private async Task HandleRevertFinancialMovementEditAsync(RevertFinancialMovementEditCommand cmd)
    {
        var (repo, movement, scope) = await LoadMovementAsync(cmd.FinancialMovementId, cmd.CancellationToken);
        using var _ = scope;
        if (movement == null || movement.IsDeleted)
        {
            Sender.Tell((MovementNotFound(), (FinancialMovement?)null));
            return;
        }

        var events = await repo.GetMovementEventsAsync(movement.Id, cmd.CancellationToken);
        var target = RevertableEdit(events);
        if (target == null || target.Id != cmd.EventId || target.Before is not { } state)
        {
            Sender.Tell((NotFound("eventId", FinancialMovementErrorMessages.NotRevertable, FinancialMovementErrorCode.NotRevertable),
                (FinancialMovement?)null));
            return;
        }

        var data = new MovementData(state.Date, state.Name, state.Description, state.Value,
            Andor.Accounts.Domain.MovementStatuses.MovementStatus.GetByKey<MovementStatus>(state.Status),
            state.SubCategoryId is { } sub ? SubCategoryId.Load(sub) : null,
            state.Lines.Count > 0 ? state.Lines.Select(l => new MovementLineData(SubCategoryId.Load(l.SubCategoryId), l.Value, l.Description)).ToList() : null,
            PaymentMethodId.Load(state.PaymentMethodId),
            state.InvoiceYear is { } y && state.InvoiceMonth is { } m ? new InvoicePeriod.Invoice(y, m) : null,
            state.InvoiceCardId is { } card ? PaymentMethodId.Load(card) : null,
            movement.Installment, movement.RecurrenceId)
        {
            Type = movement.IsTransfer ? movement.Type : null,
            TransferKind = movement.TransferKind,
        };

        var (resolved, details) = Resolve(data);
        if (details == null)
        {
            Sender.Tell((resolved, (FinancialMovement?)null));
            return;
        }

        var now = DateTime.UtcNow;
        var before = MovementState.Of(movement);
        var result = _account!.ReviseFinancialMovement(movement, details, cmd.CurrentUser.UserId, now);

        if (result.IsSuccess)
        {
            _account.RaiseFinancialMovementEditReverted(movement, target.ActorUserId, cmd.CurrentUser.UserId,
                target.Diffs.Select(d => d.Field).ToList());
            _account.RaiseMovementChangedByOther(movement, "reverted", MovementState.Diff(before, MovementState.Of(movement)), cmd.CurrentUser.UserId);
            await repo.UpsertFinancialMovement(movement, cmd.CancellationToken);
            repo.AddMovementEvent(FinancialMovementEvent.New(movement, MovementEventAction.Reverted, cmd.CurrentUser.UserId,
                MovementEventOrigin.Web, now, MovementState.Diff(before, MovementState.Of(movement)), revertOfEventId: target.Id,
                before: before));
            await repo.PersistAsync(_account, cmd.CancellationToken);
        }

        Sender.Tell((result, result.IsSuccess ? movement : null));
    }

    /// <summary>The newest edit, if it was not reverted already (a Reverted event pointing to it).</summary>
    public static FinancialMovementEvent? RevertableEdit(IReadOnlyList<FinancialMovementEvent> events)
    {
        var lastEdit = events.Where(e => e.Action is MovementEventAction.Edited).OrderByDescending(e => e.OccurredAt).FirstOrDefault();
        if (lastEdit == null || events.Any(e => e.RevertOfEventId == lastEdit.Id))
        {
            return null;
        }

        // Only while it is still the latest change of the values.
        var newerChange = events.Any(e => e.OccurredAt > lastEdit.OccurredAt && e.Action is MovementEventAction.Reverted);
        return newerChange ? null : lastEdit;
    }
}
