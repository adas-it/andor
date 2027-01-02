using Akka.Actor;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.RecurringMovements;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.Application.Actors;

/// <summary>A payslip edited as one thing: its incomes and deductions are changed, added and taken out in one save.</summary>
public partial class AccountActor
{
    /// <summary>What an edit of a payslip works with; <c>Repo</c> saves everything at the end.</summary>
    private sealed record PayslipEdit(EditPayslipCommand Cmd, IServiceProvider Services, ICommandsAccountRepository Repo, Guid PayslipId,
        IReadOnlyList<FinancialMovement> Live, DateTime Now)
    {
        public Guid UserId => Cmd.CurrentUser.UserId;

        public MovementEventOrigin Origin => Cmd.Mobile ? MovementEventOrigin.Mobile : MovementEventOrigin.Web;

        public bool Stops => Cmd.RepeatMonthly == false;

        /// <summary>The notices tell of one movement, not of each line.</summary>
        public bool Noticed { get; set; }

        public bool Direct()
        {
            var first = !Noticed;
            Noticed = true;
            return first;
        }
    }

    private static bool DeletedTogether(DateTime? one, DateTime? other)
        => one is { } a && other is { } b && (a - b).Duration() < TimeSpan.FromSeconds(5);

    private async Task HandleEditPayslipAsync(EditPayslipCommand cmd)
    {
        var (repo, movement, scope) = await LoadMovementAsync(cmd.FinancialMovementId, cmd.CancellationToken);
        using var _ = scope;
        if (movement is not { IsDeleted: false, PayslipId: { } payslipId })
        {
            Sender.Tell((MovementNotFound(), (FinancialMovement?)null));
            return;
        }

        var live = (await repo.PayslipMovementsAsync(_account!.Id, payslipId, cmd.CancellationToken)).Where(m => !m.IsDeleted).ToList();
        var edit = new PayslipEdit(cmd, scope.ServiceProvider, repo, payslipId, live, DateTime.UtcNow);
        var result = _account.CheckMember(edit.UserId);
        if (result.IsSuccess)
        {
            result = ValidatePayslipEdit(edit);
        }

        var generate = false;
        if (result.IsSuccess)
        {
            (result, generate) = await ApplyPayslipEditAsync(edit);
        }

        if (result.IsFailure)
        {
            _account.ClearEvents(); // nothing is saved: drop what the valid lines raised
            Sender.Tell((result, (FinancialMovement?)null));
            return;
        }

        await repo.PersistAsync(_account, cmd.CancellationToken);
        if (generate)
        {
            await GenerateRecurrencesAsync(DateOnly.FromDateTime(edit.Now), cmd.CancellationToken);
        }

        // the one it was opened from may be a line that left
        Sender.Tell((result, live.Find(m => m.Id == movement.Id && !m.IsDeleted) ?? live.Find(m => !m.IsDeleted)));
    }

    /// <summary>Every id is of this payslip, once, and an income stays in it.</summary>
    private DomainResult ValidatePayslipEdit(PayslipEdit edit)
    {
        var ids = edit.Live.Select(m => m.Id).ToHashSet();
        var sent = edit.Cmd.Movements.Where(m => m.FinancialMovementId is not null).Select(m => m.FinancialMovementId!.Value)
            .Concat(edit.Cmd.Removed).ToList();
        if (sent.Distinct().Count() != sent.Count || !sent.TrueForAll(ids.Contains))
        {
            return MovementNotFound();
        }

        var types = edit.Live.Where(m => !sent.Contains(m.Id)).Select(m => m.Type).ToList();
        foreach (var row in edit.Cmd.Movements)
        {
            var (resolved, details) = Resolve(DataOf(row, edit.Cmd));
            if (details is null)
            {
                return resolved;
            }

            types.Add(details.Lines is { Count: > 0 } lines ? lines[0].SubCategory.Type : details.SubCategory?.Type ?? MovementType.Undefined);
        }

        return types.Contains(MovementType.MoneyDeposit)
            ? DomainResult.Success()
            : Refused("movements", FinancialMovementErrorMessages.PayslipNeedsIncome, FinancialMovementErrorCode.PayslipNeedsIncome);
    }

    private async Task<(DomainResult Result, bool Generate)> ApplyPayslipEditAsync(PayslipEdit edit)
    {
        var main = edit.Live.Where(m => m.Type == MovementType.MoneyDeposit).OrderByDescending(m => m.Value).FirstOrDefault() ?? edit.Live[0];
        var recurrence = edit.Live.FirstOrDefault(m => m.RecurrenceId is not null) is { } repeating
            ? await edit.Repo.GetRecurrenceAsync(repeating.RecurrenceId!.Value, edit.Cmd.CancellationToken)
            : null;
        // read before the edit: "este e os próximos" changes the template it comes from
        var (series, rule) = (recurrence?.PayslipId ?? edit.PayslipId, RuleAfterPayslipEdit(recurrence?.Rule, main.Date, edit.Cmd.Date));
        var autoRealize = edit.Cmd.AutoRealize ?? main.AutoRealize;
        var starts = edit.Cmd.RepeatMonthly == true && recurrence is null;
        var rows = edit.Cmd.Movements.Where(m => m.FinancialMovementId is not null).ToDictionary(m => m.FinancialMovementId!.Value);

        foreach (var movement in edit.Live.OrderByDescending(m => m == main))
        {
            var result = edit.Cmd.Removed.Contains(movement.Id)
                ? await RemovePayslipLineAsync(edit, movement)
                : await RevisePayslipLineAsync(edit, movement, rows.GetValueOrDefault(movement.Id), starts, series, rule);
            if (result.IsFailure)
            {
                return (result, false);
            }
        }

        var added = edit.Cmd.Movements.Where(m => m.FinancialMovementId is null).ToList();
        var repeats = starts || (recurrence is { IsActive: true } && edit.Cmd.ApplyToFuture && !edit.Stops);
        var inserted = await AddPayslipLinesAsync(edit, added, repeats ? rule : null, series, autoRealize);
        return (inserted, starts || (repeats && added.Count > 0));
    }

    /// <summary>The rule of the payslip on the day it has after the edit.</summary>
    private static RecurrenceRule RuleAfterPayslipEdit(RecurrenceRule? current, DateTime before, DateTime after)
        => current is null || before.Date != after.Date ? RecurrenceRule.Monthly(after.Day) : current;

    private static MovementData DataOf(PayslipMovementData row, EditPayslipCommand cmd)
        => new(cmd.Date, row.Name, row.Description, row.Value, cmd.Status, row.SubCategoryId, row.Lines, row.PaymentMethodId);

    private static bool SameLines(IReadOnlyList<MovementLineData>? one, IReadOnlyList<MovementLineData>? other)
        => (one ?? []).Select(l => (l.SubCategoryId, l.Value, l.Description)).SequenceEqual((other ?? []).Select(l => (l.SubCategoryId, l.Value, l.Description)));

    private async Task<DomainResult> RevisePayslipLineAsync(PayslipEdit edit, FinancialMovement movement, PayslipMovementData? row, bool starts,
        Guid series, RecurrenceRule rule)
    {
        var cmd = edit.Cmd;
        var before = MovementState.Of(movement);
        var current = DataOf(movement, before);
        var data = current with
        {
            Date = cmd.Date,
            Status = cmd.Status ?? current.Status,
            AutoRealize = cmd.AutoRealize == movement.AutoRealize ? null : cmd.AutoRealize,
        };
        if (row is not null)
        {
            data = data with
            {
                Name = row.Name,
                Description = row.Description,
                Value = row.Value,
                SubCategoryId = row.SubCategoryId,
                Lines = row.Lines,
                PaymentMethodId = row.PaymentMethodId,
            };
        }

        var previousRecurrence = movement.RecurrenceId;
        var occurrence = movement.EffectiveRecurrenceDate;
        var stop = edit.Stops && previousRecurrence is not null;
        var start = starts && previousRecurrence is null;
        var changed = !SameLines(data.Lines, current.Lines) || data with { Lines = null } != current with { Lines = null };
        if (!changed && !stop && !start)
        {
            return DomainResult.Success();
        }

        var dayChanged = current.Date.Date != data.Date.Date;
        var monthChanged = MonthOf(current.Date) != MonthOf(data.Date);
        var follows = cmd.ApplyToFuture && changed && !stop && previousRecurrence is not null;
        // moved to another month: a new series starts there, as in the edit of a single movement
        var newSeries = follows && monthChanged;
        data = data with { RecurrenceId = RecurrenceAfterEdit(previousRecurrence, stop, start || newSeries) };
        var (resolved, details) = Resolve(data);
        if (details is null)
        {
            return resolved;
        }

        var result = _account!.ReviseFinancialMovement(movement, details, edit.UserId, edit.Now);
        if (result.IsFailure)
        {
            return result;
        }

        await edit.Repo.UpsertFinancialMovement(movement, cmd.CancellationToken);
        _account.RecordMovementHistory(movement, Entry(MovementEventAction.Edited, edit.UserId, edit.Origin, edit.Now,
            MovementState.Diff(before, MovementState.Of(movement)), before: before), direct: edit.Direct());

        if (stop)
        {
            await StopRecurrenceAsync(edit.Repo, previousRecurrence!.Value, movement.Date, edit.UserId, edit.Now, cmd.CancellationToken, occurrence);
        }
        else if (start)
        {
            edit.Repo.AddRecurrence(RecurringMovement.FromMovement(movement.RecurrenceId!.Value, movement, edit.UserId, edit.Now, rule, series));
        }
        else if (newSeries)
        {
            var old = await edit.Repo.GetRecurrenceAsync(previousRecurrence!.Value, cmd.CancellationToken);
            await ReplaceWithNewSeriesAsync(edit.Repo, old, occurrence, movement.RecurrenceId!.Value, rule, movement, edit.UserId, edit.Now,
                cmd.CancellationToken, series);
        }
        else if (follows)
        {
            await ApplyToFutureAsync(edit.Repo, previousRecurrence!.Value, movement, details, !dayChanged, edit.UserId, edit.Now, cmd.CancellationToken);
        }

        return result;
    }

    /// <summary>Takes a line out: with "este e os próximos" (or when the payslip stops repeating) it leaves the next months too.</summary>
    private async Task<DomainResult> RemovePayslipLineAsync(PayslipEdit edit, FinancialMovement movement)
    {
        var token = edit.Cmd.CancellationToken;
        var removed = new List<FinancialMovement> { movement };
        if (movement.RecurrenceId is { } recurrenceId && (edit.Cmd.ApplyToFuture || edit.Stops) &&
            await edit.Repo.GetRecurrenceAsync(recurrenceId, token) is { } recurrence)
        {
            var occurrence = movement.EffectiveRecurrenceDate;
            recurrence.StopBefore(occurrence, edit.UserId, edit.Now);
            edit.Repo.UpdateRecurrence(recurrence);
            removed.AddRange((await edit.Repo.RecurrenceMovementsAsync(recurrenceId, token))
                .Where(m => !m.IsDeleted && m.Id != movement.Id && m.EffectiveRecurrenceDate > occurrence && m.Status != MovementStatus.Accomplished));
        }

        foreach (var line in removed)
        {
            var result = _account!.RemoveFinancialMovement(line, edit.UserId);
            if (result.IsFailure)
            {
                return result;
            }

            await edit.Repo.UpsertFinancialMovement(line, token);
            _account.RecordMovementHistory(line, Entry(MovementEventAction.Deleted, edit.UserId, edit.Origin, line.DeletedAt ?? edit.Now,
                before: MovementState.Of(line)), direct: line == movement && edit.Direct());
        }

        return DomainResult.Success();
    }

    private async Task<DomainResult> AddPayslipLinesAsync(PayslipEdit edit, IReadOnlyList<PayslipMovementData> rows, RecurrenceRule? rule, Guid series,
        bool autoRealize)
    {
        if (rows.Count == 0)
        {
            return DomainResult.Success();
        }

        var cmd = edit.Cmd;
        var limit = await LimitAsync(edit.Services, _account!.BillingOwnerUserId, EntitlementCatalog.Limits.MonthlyTransactionsMax, cmd.CancellationToken);
        var inMonth = await edit.Services.GetRequiredService<IAccountUsageQueries>()
            .CountTransactionsInMonthAsync(_account.Id.Value, cmd.Date, cmd.CancellationToken);
        foreach (var row in rows)
        {
            var (resolved, details) = Resolve(DataOf(row, cmd) with
            {
                PayslipId = edit.PayslipId,
                AutoRealize = autoRealize,
                RecurrenceId = rule is null ? null : Guid.NewGuid(),
            });
            if (details is null)
            {
                return resolved;
            }

            var (created, movement) = FinancialMovement.Create(FinancialMovementId.New(), details, _account, edit.UserId, edit.Now,
                cmd.Mobile ? MovementOrigin.Mobile : MovementOrigin.Manual);
            if (movement is null)
            {
                return created;
            }

            var added = _account.AddFinancialMovement(movement, edit.UserId, limit, inMonth);
            if (added.IsFailure)
            {
                return added;
            }

            inMonth++;
            await edit.Repo.UpsertFinancialMovement(movement, cmd.CancellationToken);
            _account.RecordMovementHistory(movement, Entry(MovementEventAction.Created, edit.UserId, edit.Origin, edit.Now,
                MovementState.Diff(null, MovementState.Of(movement))), direct: edit.Direct());
            if (movement.RecurrenceId is { } recurrenceId)
            {
                edit.Repo.AddRecurrence(RecurringMovement.FromMovement(recurrenceId, movement, edit.UserId, edit.Now, rule, series));
            }
        }

        return DomainResult.Success();
    }
}
