using Akka.Actor;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.RecurringMovements;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.Application.Actors;

/// <summary>
/// Movement commands. A command saves the movement and one domain event per movement changed; the history (whose entry
/// travels in the event), balance, chat and notices are done by the consumers of that event.
/// </summary>
public partial class AccountActor
{
    private static DomainResult NotFound(string field, string message, DomainErrorCode code)
        => DomainResult.Failure(errors: [new Notification(field, message, code)]);

    private static MovementHistoryEntry Entry(MovementEventAction action, Guid? actor, MovementEventOrigin origin, DateTime at,
        IReadOnlyList<MovementDiff>? diffs = null, string? originDetail = null, string? fileName = null, Guid? revertOf = null,
        MovementState? before = null)
        => new()
        {
            Action = action,
            ActorUserId = actor,
            Origin = origin,
            OccurredAt = at,
            Diffs = diffs ?? [],
            OriginDetail = originDetail,
            FileName = fileName,
            RevertOfEventId = revertOf,
            Before = before,
        };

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
            data.Status, sub, lines, data.Type, data.Invoice, card, data.Installment, data.RecurrenceId, data.TransferKind, data.Discount, data.PayslipId,
            AutoRealize: data.AutoRealize, CardCredit: data.CardCredit, AssetId: data.AssetId, AssetRole: data.AssetRole, GoalId: data.GoalId, PlanningTaskId: data.PlanningTaskId,
            RecurrenceDate: data.RecurrenceDate));
    }

    private static DomainResult RepeatRuleInvalid()
        => Refused("repeat", FinancialMovementErrorMessages.RepeatRuleInvalid, FinancialMovementErrorCode.RepeatRuleInvalid);

    private static bool TryParseRepeatInput(Contracts.FinancialMovements.Resquests.MovementRepeatInput? input, bool repeatMonthlyDisabled,
        out RecurrenceRule? rule, out DomainResult? error)
    {
        rule = null;
        error = null;
        if (input is null)
        {
            return true;
        }

        if (repeatMonthlyDisabled || !RecurrenceRule.TryCreate(input.Unit, input.Every, input.Weekdays, input.MonthBy, input.EndDate, input.Count, out rule))
        {
            error = RepeatRuleInvalid();
            return false;
        }

        return true;
    }

    private static bool TryAdjustDateForRule(MovementDetails details, RecurrenceRule rule, DateTime now,
        out MovementDetails adjusted, out DateOnly occurrenceDate)
    {
        var typedDate = DateOnly.FromDateTime(details.Date);
        var firstDate = rule.FirstDateOnOrAfter(typedDate);
        if (firstDate is null)
        {
            adjusted = details;
            occurrenceDate = typedDate;
            return false;
        }

        occurrenceDate = firstDate.Value;
        if (firstDate.Value != typedDate)
        {
            var movedDate = new DateTime(firstDate.Value.Year, firstDate.Value.Month, firstDate.Value.Day, 12, 0, 0, DateTimeKind.Utc);
            var movedStatus = firstDate.Value > DateOnly.FromDateTime(now) && details.Status == MovementStatus.Accomplished
                ? MovementStatus.Expected
                : details.Status;
            adjusted = details with { Date = movedDate, Status = movedStatus };
        }
        else
        {
            adjusted = details;
        }

        return true;
    }

    private async Task<(DomainResult Result, MovementDetails Details)> ApplyPlanningLinksAsync(
        IServiceProvider services, MovementDetails details, CancellationToken cancellationToken)
    {
        if (details.SubCategory is null)
        {
            return (DomainResult.Success(), details);
        }

        var linksRepo = services.GetService<Andor.Accounts.Domain.CategoryLinks.Repositories.ICategoryLinkRepository>();
        if (linksRepo is null)
        {
            return (DomainResult.Success(), details);
        }

        var links = await linksRepo.GetBySubCategoryAsync(_account!.Id, details.SubCategory.Id, cancellationToken);
        if (links.Count == 0)
        {
            return (DomainResult.Success(), details);
        }

        var assetIds = links.Where(x => x.AssetId is not null).Select(x => x.AssetId!.Value).Distinct().ToList();
        var goalIds = links.Where(x => x.GoalId is not null).Select(x => x.GoalId!.Value).Distinct().ToList();

        var resolvedAssetId = details.AssetId;
        if (resolvedAssetId is null)
        {
            if (assetIds.Count == 1)
            {
                resolvedAssetId = assetIds[0];
            }
            else if (assetIds.Count > 1)
            {
                return (DomainResult.Failure(errors:
                [
                    new Notification("assetId",
                        "Subcategory is linked to multiple assets; specify which asset receives this movement.",
                        AccountErrorCode.FinancialMovementAssetRequired),
                ]), details);
            }
        }

        var resolvedGoalId = details.GoalId;
        if (resolvedGoalId is null && goalIds.Count == 1)
        {
            resolvedGoalId = goalIds[0];
        }

        return (DomainResult.Success(), details with { AssetId = resolvedAssetId, GoalId = resolvedGoalId });
    }

    private async Task HandleAddFinancialMovementAsync(AddFinancialMovementCommand cmd)
    {
        // the purchase's own method is the first payment's
        var (resolved, details) = Resolve(cmd.Payments is { Count: > 0 } first ? cmd.Data with { PaymentMethodId = first[0].PaymentMethodId } : cmd.Data);
        if (details == null)
        {
            Sender.Tell((resolved, (FinancialMovement?)null));
            return;
        }

        if (details.CardCredit is not null)
        {
            // a credit is a movement of its own: never split, repeated or a fee; what it refers to is a card purchase here
            if (cmd.Payments is { Count: > 0 } || cmd.Installments is not null || cmd.HasRepeat || cmd.FeeValue is not null ||
                cmd.ParentMovementId is not null || !await IsOwnCardPurchaseAsync(details.CardCredit.OriginalPurchaseId, cmd.CancellationToken))
            {
                Sender.Tell((InvalidCardCredit(), (FinancialMovement?)null));
                return;
            }
        }

        if (cmd.Payments is { Count: > 0 })
        {
            await AddSplitPurchaseAsync(cmd, details);
            return;
        }

        if (cmd.Installments is not null && details.Type != Andor.Accounts.Domain.MovementTypes.MovementType.Transfer)
        {
            // a repeating or fee-carrying purchase is refused by the domain through these details
            await AddInstallmentPurchaseAsync(cmd, cmd.HasRepeat || cmd.FeeValue is not null || cmd.ParentMovementId is not null
                ? details with { RecurrenceId = Guid.NewGuid() }
                : details);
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

        if (!TryParseRepeatInput(cmd.Repeat, cmd.RepeatMonthlyDisabled, out var parsedRule, out var repeatError))
        {
            Sender.Tell((repeatError!, (FinancialMovement?)null));
            return;
        }

        var now = DateTime.UtcNow;
        var effectiveRule = parsedRule ?? (cmd.RepeatMonthly ? RecurrenceRule.Monthly(details.Date.Day) : null);
        Guid? recurrenceId = null;
        if (effectiveRule is not null)
        {
            if (!TryAdjustDateForRule(details, effectiveRule, now, out details, out var occDate))
            {
                Sender.Tell((RepeatRuleInvalid(), (FinancialMovement?)null));
                return;
            }

            recurrenceId = Guid.NewGuid();
            details = details with { RecurrenceId = recurrenceId, RecurrenceDate = occDate };
        }

        using var scope = _serviceProvider.CreateScope();
        var (linksResult, linkedDetails) = await ApplyPlanningLinksAsync(scope.ServiceProvider, details, cmd.CancellationToken);
        if (linksResult.IsFailure)
        {
            Sender.Tell((linksResult, (FinancialMovement?)null));
            return;
        }

        details = linkedDetails;

        var (created, movement) = FinancialMovement.Create(cmd.FinancialMovementId, details, _account!, cmd.CurrentUser.UserId, now,
            cmd.Origin, cmd.OriginDetail);
        if (movement == null)
        {
            Sender.Tell((created, (FinancialMovement?)null));
            return;
        }

        var monthlyLimit = await LimitAsync(scope.ServiceProvider, _account!.BillingOwnerUserId,
            EntitlementCatalog.Limits.MonthlyTransactionsMax, cmd.CancellationToken);
        var inMonth = await scope.ServiceProvider.GetRequiredService<IAccountUsageQueries>()
            .CountTransactionsInMonthAsync(_account.Id.Value, movement.Date, cmd.CancellationToken);

        var result = _account.AddFinancialMovement(movement, cmd.CurrentUser.UserId, monthlyLimit, inMonth);

        if (result.IsSuccess && _account.Events.Count > 0)
        {
            var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
            await repo.UpsertFinancialMovement(movement, cmd.CancellationToken);
            _account.RecordMovementHistory(movement, Entry(MovementEventAction.Created, cmd.CurrentUser.UserId,
                FinancialMovementEvent.OriginOf(cmd.Origin), now, MovementState.Diff(null, MovementState.Of(movement)), cmd.OriginDetail),
                direct: true);
            var cashback = await SyncCashbackAsync(repo, movement, null, cmd.CurrentUser.UserId, now, cmd.Origin, cmd.CancellationToken);
            if (cashback.IsFailure)
            {
                Sender.Tell((cashback, (FinancialMovement?)null));
                return;
            }

            if (recurrenceId is { } rid)
            {
                repo.AddRecurrence(RecurringMovement.FromMovement(rid, movement, cmd.CurrentUser.UserId, now, effectiveRule));
            }

            await repo.PersistAsync(_account, cmd.CancellationToken);
            if (recurrenceId is not null)
            {
                await GenerateRecurrencesAsync(DateOnly.FromDateTime(now), cmd.CancellationToken);
            }
        }

        Sender.Tell((result, result.IsSuccess ? movement : null));
    }

    private static DomainResult InvalidCardCredit()
        => DomainResult.Failure(errors:
        [
            new Notification(nameof(FinancialMovement.CardCredit),
                Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorMessages.InvalidCardCredit,
                Andor.Accounts.Domain.FinancialMovements.Errors.FinancialMovementErrorCode.InvalidCardCredit),
        ]);

    private async Task<bool> IsOwnCardPurchaseAsync(Guid? purchaseId, CancellationToken cancellationToken)
    {
        if (purchaseId is not { } id)
        {
            return true;
        }

        using var scope = _serviceProvider.CreateScope();
        var purchase = await scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>()
            .GetFinancialMovementByIdAsync(Andor.Accounts.Domain.FinancialMovements.ValueObjects.FinancialMovementId.Load(id), cancellationToken);
        return purchase is { IsDeleted: false, IsCreditPurchase: true, CardCreditKind: null } && purchase.AccountId == _account!.Id;
    }

    private static async Task<FinancialMovement?> CashbackCreditOfAsync(ICommandsAccountRepository repo, FinancialMovement purchase,
        CancellationToken cancellationToken)
        => (await repo.GetChildMovementsAsync(purchase.Id, cancellationToken)).FirstOrDefault(x => x.IsCashbackCredit && !x.IsDeleted);

    /// <summary>Keeps the cashback credit of the purchase, with its history, in the same unit of work.</summary>
    private async Task<DomainResult> SyncCashbackAsync(ICommandsAccountRepository repo, FinancialMovement purchase, FinancialMovement? credit,
        Guid userId, DateTime utcNow, MovementOrigin origin, CancellationToken cancellationToken)
    {
        var before = credit is null ? null : MovementState.Of(credit);
        var sync = _account!.SyncCashbackCredit(purchase, credit, userId, utcNow);
        if (sync.Result.IsFailure || sync.Change == Andor.Accounts.Domain.Accounts.CashbackChange.None)
        {
            return sync.Result;
        }

        var changed = sync.Credit!;
        await repo.UpsertFinancialMovement(changed, cancellationToken);
        var action = sync.Change switch
        {
            Andor.Accounts.Domain.Accounts.CashbackChange.Created => MovementEventAction.Created,
            Andor.Accounts.Domain.Accounts.CashbackChange.Removed => MovementEventAction.Deleted,
            _ => MovementEventAction.Edited,
        };
        var after = MovementState.Of(changed);
        _account.RecordMovementHistory(changed, Entry(action, userId, FinancialMovementEvent.OriginOf(origin), utcNow,
            action == MovementEventAction.Deleted ? null : MovementState.Diff(before, after),
            before: action == MovementEventAction.Deleted ? after : before));
        return sync.Result;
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

    private async Task HandleEditFinancialMovementAsync(EditFinancialMovementCommand cmd)
    {
        var (repo, movement, scope) = await LoadMovementAsync(cmd.FinancialMovementId, cmd.CancellationToken);
        using var _ = scope;
        if (movement == null || movement.IsDeleted)
        {
            Sender.Tell((MovementNotFound(), (FinancialMovement?)null));
            return;
        }

        if (movement.IsMultiPayment)
        {
            await EditSplitPurchaseAsync(cmd, movement, repo, scope.ServiceProvider);
            return;
        }

        var (resolved, details) = Resolve(KeepingType(cmd.Data, movement));
        if (details == null)
        {
            Sender.Tell((resolved, (FinancialMovement?)null));
            return;
        }

        var (linksResult, linkedDetails) = await ApplyPlanningLinksAsync(
            scope.ServiceProvider, details, cmd.CancellationToken);
        if (linksResult.IsFailure)
        {
            Sender.Tell((linksResult, (FinancialMovement?)null));
            return;
        }
        details = linkedDetails;

        if (!TryParseRepeatInput(cmd.Repeat, cmd.RepeatMonthly == false, out var parsedRule, out var repeatError))
        {
            Sender.Tell((repeatError!, (FinancialMovement?)null));
            return;
        }

        if (movement.PayslipId is not null && parsedRule is not null && !parsedRule.IsPayslipCompatible)
        {
            Sender.Tell((Refused("repeat", FinancialMovementErrorMessages.RepeatPayslipMonthlyOnly,
                FinancialMovementErrorCode.RepeatPayslipMonthlyOnly), (FinancialMovement?)null));
            return;
        }

        var now = DateTime.UtcNow;
        var previousRecurrence = movement.RecurrenceId;
        var oldRecurrence = previousRecurrence is { } prevRecId
            ? await repo.GetRecurrenceAsync(prevRecId, cmd.CancellationToken)
            : null;
        var oldOccurrenceDate = movement.EffectiveRecurrenceDate;
        var oldDate = DateOnly.FromDateTime(movement.Date);
        var newDate = DateOnly.FromDateTime(details.Date);
        var dateUnchanged = oldDate == newDate;

        var stop = previousRecurrence is not null && cmd.Repeat is null && cmd.RepeatMonthly == false;
        var start = previousRecurrence is null && (parsedRule is not null || cmd.RepeatMonthly == true);
        var newSeries = false;
        RecurrenceRule? targetRule = null;

        if (start)
        {
            targetRule = parsedRule ?? RecurrenceRule.Monthly(details.Date.Day);
        }
        else if (previousRecurrence is not null && !stop)
        {
            if (parsedRule is not null && (oldRecurrence is null || !parsedRule.SameRuleAs(oldRecurrence.Rule)))
            {
                newSeries = true;
                targetRule = parsedRule;
            }
            else if (cmd.ApplyToFuture && oldRecurrence is not null)
            {
                var sameMonthDayRule = oldDate.Year == newDate.Year && oldDate.Month == newDate.Month &&
                                       oldRecurrence.RepeatUnit == RecurrenceUnit.Month &&
                                       oldRecurrence.RepeatMonthBy == RecurrenceMonthBy.Day;
                if (!dateUnchanged && !sameMonthDayRule)
                {
                    newSeries = true;
                    targetRule = oldRecurrence.Rule;
                }
            }
        }

        if (newSeries && oldRecurrence is not null && targetRule is not null)
        {
            var oldRule = oldRecurrence.Rule;
            if (targetRule.Unit == oldRule.Unit && targetRule.MonthBy == oldRule.MonthBy && dateUnchanged)
            {
                targetRule = targetRule with { DayOfMonth = oldRule.DayOfMonth, WeekOrdinal = oldRule.WeekOrdinal };
            }

            if (oldRule.Count is { } oldCount && targetRule.Count == oldCount)
            {
                var beforeCount = oldRule.DatesUntil(oldRecurrence.EffectiveStartDate, oldOccurrenceDate.AddDays(-1)).Count;
                targetRule = targetRule with { Count = Math.Max(1, oldCount - beforeCount) };
            }
        }

        var recurrenceId = RecurrenceAfterEdit(previousRecurrence, stop, start || newSeries);
        var (planned, series) = await PlanSeriesAsync(repo, movement, cmd.Plan, details.Value, cmd.CancellationToken);
        if (planned.IsFailure)
        {
            Sender.Tell((planned, (FinancialMovement?)null));
            return;
        }

        if ((start || newSeries) && targetRule is not null)
        {
            if (!TryAdjustDateForRule(details, targetRule, now, out details, out var occDate))
            {
                Sender.Tell((RepeatRuleInvalid(), (FinancialMovement?)null));
                return;
            }

            details = details with { RecurrenceId = recurrenceId, RecurrenceDate = occDate };
        }
        else
        {
            details = details with { RecurrenceId = recurrenceId };
        }

        details = WithOwnRow(KeepingInstallment(details, movement), movement, cmd.Plan);
        if (movement.IsAdvanceFee)
        {
            details = details with { Invoice = details.Invoice ?? InvoiceOf(movement) };
            var placed = _account!.ValidateFeeEdit(movement, details);
            if (placed.IsFailure)
            {
                Sender.Tell((placed, (FinancialMovement?)null));
                return;
            }
        }

        var (started, converted, newOnes) = StartConversion(movement, details, cmd, now);
        if (started.IsFailure)
        {
            Sender.Tell((started, (FinancialMovement?)null));
            return;
        }

        details = converted;
        var before = MovementState.Of(movement);
        var result = _account!.ReviseFinancialMovement(movement, details, cmd.CurrentUser.UserId, now);

        if (result.IsSuccess)
        {
            var after = MovementState.Of(movement);
            var diffs = MovementState.Diff(before, after);
            await repo.UpsertFinancialMovement(movement, cmd.CancellationToken);
            _account.RecordMovementHistory(movement, Entry(MovementEventAction.Edited, cmd.CurrentUser.UserId,
                cmd.Mobile ? MovementEventOrigin.Mobile : MovementEventOrigin.Web, now, diffs, cmd.OriginDetail, before: before),
                direct: true);
            var cashback = await SyncCashbackAsync(repo, movement, await CashbackCreditOfAsync(repo, movement, cmd.CancellationToken),
                cmd.CurrentUser.UserId, now, MovementOrigin.System, cmd.CancellationToken);
            if (cashback.IsFailure)
            {
                Sender.Tell((cashback, (FinancialMovement?)null));
                return;
            }

            var moved = await MoveFeeWithAsync(repo, movement, cmd.CurrentUser.UserId, now, cmd.CancellationToken);
            if (moved.IsSuccess)
            {
                moved = await SetFeeAsync(repo, scope.ServiceProvider, movement, cmd, now);
            }

            if (moved.IsFailure)
            {
                Sender.Tell((moved, (FinancialMovement?)null));
                return;
            }

            IReadOnlySet<FinancialMovementId> reached = new HashSet<FinancialMovementId>();
            if (cmd.Scope != InstallmentScope.This)
            {
                // with a plan the values come from it, so the others keep theirs here
                reached = await ApplyToInstallmentsAsync(repo, movement, details, cmd.Plan is null ? before.Value : details.Value,
                    before.PaymentMethodId, cmd.Scope, cmd.Plan, cmd.CurrentUser.UserId, now, cmd.CancellationToken);
            }

            var converting = await AddConversionAsync(repo, scope.ServiceProvider, movement, cmd, newOnes, now);
            if (converting.IsFailure)
            {
                Sender.Tell((converting, (FinancialMovement?)null));
                return;
            }

            var replanned = movement.IsRepaidInInstallments
                // one just turned into installments already has what the edit says
                ? cmd.Installments is null
                    ? await ApplyToRepaymentsAsync(repo, movement, before.Name, before.Value, cmd.Plan, cmd.CurrentUser.UserId, now, cmd.CancellationToken)
                    : DomainResult.Success()
                : await ApplyPlanAsync(repo, movement, series, cmd.Plan, reached, cmd.CurrentUser.UserId, now, cmd.CancellationToken);
            if (replanned.IsFailure)
            {
                Sender.Tell((replanned, (FinancialMovement?)null));
                return;
            }

            await ApplyToPayslipAsync(repo, movement, before, start, stop, cmd.CurrentUser.UserId, now, cmd.CancellationToken);

            if (start)
            {
                repo.AddRecurrence(RecurringMovement.FromMovement(recurrenceId!.Value, movement, cmd.CurrentUser.UserId, now, targetRule));
            }
            else if (stop)
            {
                await StopRecurrenceAsync(repo, previousRecurrence!.Value, movement.Date, cmd.CurrentUser.UserId, now, cmd.CancellationToken,
                    oldOccurrenceDate);
            }
            else if (newSeries)
            {
                await ReplaceWithNewSeriesAsync(repo, oldRecurrence, oldOccurrenceDate, recurrenceId!.Value, targetRule!, movement,
                    cmd.CurrentUser.UserId, now, cmd.CancellationToken);
            }
            else if (cmd.ApplyToFuture && recurrenceId is { } id)
            {
                await ApplyToFutureAsync(repo, id, movement, details, dateUnchanged, cmd.CurrentUser.UserId, now, cmd.CancellationToken);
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
            var removed = deletedChildren.Prepend(movement).ToList();
            IReadOnlyList<FinancialMovement> following = [];
            if (cmd.FollowingInstallments)
            {
                if (movement.InstallmentGroupId is not null)
                {
                    following = await FollowingInstallmentsAsync(repo, movement, cmd.CancellationToken);
                }
                else if (movement.RecurrenceId is not null)
                {
                    following = await FollowingRecurrenceMovementsAndStopAsync(repo, movement, cmd.CurrentUser.UserId, DateTime.UtcNow, cmd.CancellationToken);
                }
            }

            var payslip = await PayslipSiblingsAsync(repo, movement, deleted: false, cmd.CancellationToken);
            foreach (var next in following.Concat(payslip))
            {
                var (nextResult, nextChildren) = _account.RemoveFinancialMovementWithChildren(next, cmd.CurrentUser.UserId,
                    await repo.GetChildMovementsAsync(next.Id, cmd.CancellationToken));
                if (nextResult.IsSuccess)
                {
                    removed.AddRange(nextChildren.Prepend(next));
                }
            }

            // the state goes with the event: after the 30-day purge it is all the 12-month account history has left
            foreach (var deleted in removed)
            {
                await repo.UpsertFinancialMovement(deleted, cmd.CancellationToken);
                _account.RecordMovementHistory(deleted, Entry(MovementEventAction.Deleted, cmd.CurrentUser.UserId,
                    cmd.Mobile ? MovementEventOrigin.Mobile : MovementEventOrigin.Web, deleted.DeletedAt ?? DateTime.UtcNow,
                    before: MovementState.Of(deleted)), direct: deleted == movement);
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
        var deletedAt = movement.DeletedAt;
        var (result, restoredChildren) = _account!.RestoreFinancialMovementWithChildren(movement, cmd.CurrentUser.UserId, now, parent, children);

        if (result.IsSuccess)
        {
            var all = restoredChildren.Prepend(movement).ToList();
            // a line taken out of the payslip earlier, in an edit, stays in the trash
            foreach (var sibling in (await PayslipSiblingsAsync(repo, movement, deleted: true, cmd.CancellationToken))
                     .Where(s => DeletedTogether(s.DeletedAt, deletedAt)))
            {
                var (siblingResult, siblingChildren) = _account.RestoreFinancialMovementWithChildren(sibling, cmd.CurrentUser.UserId, now,
                    null, await repo.GetChildMovementsAsync(sibling.Id, cmd.CancellationToken));
                if (siblingResult.IsSuccess)
                {
                    all.AddRange(siblingChildren.Prepend(sibling));
                }
            }

            foreach (var restored in all)
            {
                await repo.UpsertFinancialMovement(restored, cmd.CancellationToken);
                _account.RecordMovementHistory(restored, Entry(MovementEventAction.Restored, cmd.CurrentUser.UserId,
                    cmd.Mobile ? MovementEventOrigin.Mobile : MovementEventOrigin.Web, now), direct: restored == movement);
            }

            await repo.PersistAsync(_account, cmd.CancellationToken);
        }

        Sender.Tell((result, result.IsSuccess ? movement : null));
    }

    /// <summary>
    /// Applies the "before" values of the latest edit that was not reverted yet, with a Reverted history entry (its own
    /// diffs) and the editor whose change was undone, so the notices consumer tells them.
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
        if (target == null || target.Id != cmd.EventId || target.Before is not { } state ||
            !StillAsEdited(target, state, MovementState.Of(movement)))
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
            movement.Installment, state.RecurrenceId ?? movement.RecurrenceId)
        {
            Type = movement.IsTransfer ? movement.Type : null,
            TransferKind = movement.TransferKind,
            Discount = state.Discount(),
            RecurrenceDate = state.RecurrenceDate ?? movement.RecurrenceDate,
        };

        var (resolved, details) = Resolve(data);
        if (details == null)
        {
            Sender.Tell((resolved, (FinancialMovement?)null));
            return;
        }

        // reverting what the advance did to its fee would move the fee away from it
        var placed = _account!.ValidateFeeEdit(movement, details);
        if (placed.IsFailure)
        {
            Sender.Tell((placed, (FinancialMovement?)null));
            return;
        }

        var now = DateTime.UtcNow;
        var before = MovementState.Of(movement);
        var result = _account.ReviseFinancialMovement(movement, details, cmd.CurrentUser.UserId, now);

        if (result.IsSuccess)
        {
            await repo.UpsertFinancialMovement(movement, cmd.CancellationToken);
            _account.RecordMovementHistory(movement, Entry(MovementEventAction.Reverted, cmd.CurrentUser.UserId, MovementEventOrigin.Web,
                    now, MovementState.Diff(before, MovementState.Of(movement)), revertOf: target.Id, before: before),
                direct: true, revertedEditor: target.ActorUserId);
            var cashback = await SyncCashbackAsync(repo, movement, await CashbackCreditOfAsync(repo, movement, cmd.CancellationToken),
                cmd.CurrentUser.UserId, now, MovementOrigin.System, cmd.CancellationToken);
            if (cashback.IsFailure)
            {
                Sender.Tell((cashback, (FinancialMovement?)null));
                return;
            }

            var moved = await MoveFeeWithAsync(repo, movement, cmd.CurrentUser.UserId, now, cmd.CancellationToken);
            if (moved.IsFailure)
            {
                Sender.Tell((moved, (FinancialMovement?)null));
                return;
            }

            await repo.PersistAsync(_account, cmd.CancellationToken);
        }

        Sender.Tell((result, result.IsSuccess ? movement : null));
    }

    /// <summary>
    /// The movement still has what that edit left. The history is written after the save, so its latest edit may not be
    /// the latest change yet: reverting it would undo the newer one. Status changes and renamed classifications aside.
    /// </summary>
    public static bool StillAsEdited(FinancialMovementEvent edit, MovementState before, MovementState current)
    {
        var sameLines = before.Lines.Select(l => (l.SubCategoryId, l.Value, l.Description))
            .SequenceEqual(current.Lines.Select(l => (l.SubCategoryId, l.Value, l.Description)));

        HashSet<(string, string?)> Changed(IEnumerable<MovementDiff> diffs) => diffs
            .Where(d => d.Field != "status" && !(d.ToId is not null && d.FromId == d.ToId) && !(sameLines && d.Field == "lines"))
            .Select(d => (d.Field, d.ToId ?? d.To))
            .ToHashSet();

        return Changed(MovementState.Diff(before, current)).SetEquals(Changed(edit.Diffs));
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
