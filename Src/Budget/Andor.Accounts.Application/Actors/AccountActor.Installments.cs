using Akka.Actor;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.Application.Actors;

/// <summary>Card purchases in installments: created together, edited and deleted one or "this and the following".</summary>
public partial class AccountActor
{
    private async Task AddInstallmentPurchaseAsync(AddFinancialMovementCommand cmd, MovementDetails details)
    {
        var now = DateTime.UtcNow;
        var (built, movements) = _account!.BuildInstallmentPurchase(cmd.FinancialMovementId, details, cmd.Installments!,
            cmd.CurrentUser.UserId, now, cmd.Origin, cmd.OriginDetail);
        if (built.IsFailure)
        {
            Sender.Tell((built, (FinancialMovement?)null));
            return;
        }

        var first = movements[0];
        using var scope = _serviceProvider.CreateScope();
        var monthlyLimit = await LimitAsync(scope.ServiceProvider, _account.BillingOwnerUserId,
            EntitlementCatalog.Limits.MonthlyTransactionsMax, cmd.CancellationToken);
        var inMonth = await scope.ServiceProvider.GetRequiredService<IAccountUsageQueries>()
            .CountTransactionsInMonthAsync(_account.Id.Value, first.Date, cmd.CancellationToken);

        var result = _account.AddInstallmentPurchase(movements, cmd.CurrentUser.UserId, monthlyLimit, inMonth);
        if (result.IsSuccess)
        {
            var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
            foreach (var movement in movements)
            {
                await repo.UpsertFinancialMovement(movement, cmd.CancellationToken);
                // only the first one is "what the person did": one notice for the whole purchase
                _account.RecordMovementHistory(movement, Entry(MovementEventAction.Created, cmd.CurrentUser.UserId,
                    FinancialMovementEvent.OriginOf(cmd.Origin), now, MovementState.Diff(null, MovementState.Of(movement)),
                    cmd.OriginDetail), direct: movement == first);
            }

            var cashback = await SyncCashbackAsync(repo, first, null, cmd.CurrentUser.UserId, now, cmd.Origin, cmd.CancellationToken);
            if (cashback.IsFailure)
            {
                Sender.Tell((cashback, (FinancialMovement?)null));
                return;
            }

            await repo.PersistAsync(_account, cmd.CancellationToken);
        }

        Sender.Tell((result, result.IsSuccess ? first : null));
    }

    /// <summary>
    /// Before an edit that turns a movement into installments: refuses what cannot be, and prepares the edited movement as
    /// the first installment with the others ready to be added (a purchase); or marks the card cash advance as repaid in
    /// parts after checking the plan (the repayments are built once the advance has its new date).
    /// </summary>
    private (DomainResult Result, MovementDetails Details, IReadOnlyList<FinancialMovement> NewOnes) StartConversion(
        FinancialMovement movement, MovementDetails details, EditFinancialMovementCommand cmd, DateTime now)
    {
        if (cmd.Installments is not { } plan)
        {
            return (DomainResult.Success(), details, []);
        }

        DomainResult Refuse() => Refused("installments", FinancialMovementErrorMessages.InvalidInstallment,
            FinancialMovementErrorCode.InvalidInstallment);

        if (movement.IsCardCashAdvance)
        {
            var bankFees = _account!.TransferFeeSubCategory();
            if (bankFees is null)
            {
                return (Refused("installments", FinancialMovementErrorMessages.TransferFeeSubCategoryUnavailable,
                    FinancialMovementErrorCode.TransferFeeSubCategoryUnavailable), details, []);
            }

            var flagged = movement.RepayInInstallments();
            if (flagged.IsFailure)
            {
                return (flagged, details, []);
            }

            var (dry, _) = _account.BuildAdvanceRepayment(movement, plan, bankFees, cmd.CurrentUser.UserId, now);
            return (dry, details, []);
        }

        if (movement.Installment is not null || movement.IsTransfer || movement.IsAdvanceFee || movement.IsAdvanceRepayment ||
            movement.IsInvoicePayment || movement.IsCashbackCredit)
        {
            return (Refuse(), details, []);
        }

        var (built, series) = _account!.BuildInstallmentPurchase(movement.Id, details, plan, cmd.CurrentUser.UserId, now);
        if (built.IsFailure)
        {
            return (built, details, []);
        }

        var first = series[0];
        return (DomainResult.Success(), details with
        {
            Date = first.Date,
            Value = first.Value,
            Invoice = InvoiceOf(first),
            Installment = first.Installment,
            Discount = first.Discount,
        }, series.Skip(1).ToList());
    }

    /// <summary>After the edit: adds the other installments of the purchase, or the repayments of the advance.</summary>
    private async Task<DomainResult> AddConversionAsync(ICommandsAccountRepository repo, IServiceProvider services,
        FinancialMovement movement, EditFinancialMovementCommand cmd, IReadOnlyList<FinancialMovement> newOnes, DateTime now)
    {
        if (cmd.Installments is not { } plan)
        {
            return DomainResult.Success();
        }

        if (movement.IsCardCashAdvance)
        {
            var bankFees = _account!.TransferFeeSubCategory()!;
            (_, newOnes) = _account.BuildAdvanceRepayment(movement, plan, bankFees, cmd.CurrentUser.UserId, now);
        }

        var monthlyLimit = await LimitAsync(services, _account!.BillingOwnerUserId, EntitlementCatalog.Limits.MonthlyTransactionsMax,
            cmd.CancellationToken);
        var inMonth = await services.GetRequiredService<IAccountUsageQueries>()
            .CountTransactionsInMonthAsync(_account.Id.Value, movement.Date, cmd.CancellationToken);
        var result = movement.IsCardCashAdvance
            ? _account.AddAdvanceRepayments(movement, newOnes, cmd.CurrentUser.UserId, monthlyLimit, inMonth)
            : _account.AddInstallmentPurchase(newOnes, cmd.CurrentUser.UserId, monthlyLimit, inMonth);
        if (result.IsFailure)
        {
            return result;
        }

        var origin = cmd.Mobile ? MovementEventOrigin.Mobile : MovementEventOrigin.Web;
        foreach (var added in newOnes)
        {
            await repo.UpsertFinancialMovement(added, cmd.CancellationToken);
            _account.RecordMovementHistory(added, Entry(MovementEventAction.Created, cmd.CurrentUser.UserId, origin, now,
                MovementState.Diff(null, MovementState.Of(added))));
        }

        return DomainResult.Success();
    }

    /// <summary>A purchase paid with more than one method: one movement per payment, created together.</summary>
    private async Task AddSplitPurchaseAsync(AddFinancialMovementCommand cmd, MovementDetails details)
    {
        var payments = new List<Domain.Accounts.SplitPayment>();
        foreach (var request in cmd.Payments!)
        {
            var method = _account!.PaymentMethods.FirstOrDefault(x => x.PaymentMethodId == request.PaymentMethodId)?.RequiredPaymentMethod;
            if (method is null)
            {
                Sender.Tell((NotFound("payments", "PaymentMethod not found.", Domain.Accounts.Errors.AccountErrorCode.FinancialMovementPaymentMethodNotFound),
                    (FinancialMovement?)null));
                return;
            }

            payments.Add(new Domain.Accounts.SplitPayment(method, request.Value));
        }

        var now = DateTime.UtcNow;
        var (built, movements) = cmd.Installments is not null || cmd.RepeatMonthly || cmd.FeeValue is not null || cmd.ParentMovementId is not null
            ? (Refused("payments", FinancialMovementErrorMessages.InvalidSplitPayment, FinancialMovementErrorCode.InvalidSplitPayment),
                (IReadOnlyList<FinancialMovement>)[])
            : _account!.BuildSplitPurchase(cmd.FinancialMovementId, details, payments, cmd.CurrentUser.UserId, now, cmd.Origin, cmd.OriginDetail);
        if (built.IsFailure)
        {
            Sender.Tell((built, (FinancialMovement?)null));
            return;
        }

        var first = movements[0];
        using var scope = _serviceProvider.CreateScope();
        var monthlyLimit = await LimitAsync(scope.ServiceProvider, _account!.BillingOwnerUserId,
            EntitlementCatalog.Limits.MonthlyTransactionsMax, cmd.CancellationToken);
        var inMonth = await scope.ServiceProvider.GetRequiredService<IAccountUsageQueries>()
            .CountTransactionsInMonthAsync(_account.Id.Value, first.Date, cmd.CancellationToken);

        var result = _account.AddSplitPurchase(movements, cmd.CurrentUser.UserId, monthlyLimit, inMonth);
        if (result.IsSuccess)
        {
            var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
            foreach (var movement in movements)
            {
                await repo.UpsertFinancialMovement(movement, cmd.CancellationToken);
                // only the first one is "what the person did": one notice for the whole purchase
                _account.RecordMovementHistory(movement, Entry(MovementEventAction.Created, cmd.CurrentUser.UserId,
                    FinancialMovementEvent.OriginOf(cmd.Origin), now, MovementState.Diff(null, MovementState.Of(movement)),
                    cmd.OriginDetail), direct: movement == first);
            }

            var cashback = await SyncCashbackAsync(repo, first, null, cmd.CurrentUser.UserId, now, cmd.Origin, cmd.CancellationToken);
            if (cashback.IsFailure)
            {
                Sender.Tell((cashback, (FinancialMovement?)null));
                return;
            }

            await repo.PersistAsync(_account, cmd.CancellationToken);
        }

        Sender.Tell((result, result.IsSuccess ? first : null));
    }

    /// <summary>An edit keeps the place in the series and, with the same date and card, the invoice.</summary>
    private static MovementDetails KeepingInstallment(MovementDetails details, FinancialMovement movement)
    {
        if (movement.Installment is null)
        {
            return details;
        }

        var sameInvoice = details.Date.Date == movement.Date.Date && details.PaymentMethod.Id == movement.PaymentMethodId;
        return details with
        {
            Installment = movement.Installment,
            Invoice = details.Invoice ?? (sameInvoice ? InvoiceOf(movement) : null),
        };
    }

    private static Domain.PaymentMethods.InvoicePeriod.Invoice? InvoiceOf(FinancialMovement movement)
        => movement is { InvoiceYear: { } year, InvoiceMonth: { } month } ? new(year, month) : null;

    /// <summary>The live series of the movement, when the edit brings a plan; refused before anything changes.</summary>
    private async Task<(DomainResult Result, IReadOnlyList<FinancialMovement> Series)> PlanSeriesAsync(ICommandsAccountRepository repo,
        FinancialMovement movement, IReadOnlyList<Domain.Accounts.InstallmentPlanRow>? plan, CancellationToken cancellationToken)
    {
        if (plan is null)
        {
            return (DomainResult.Success(), []);
        }

        var series = movement.Installment is { } installment
            ? (await repo.InstallmentMovementsAsync(movement.AccountId, installment.GroupId, cancellationToken))
                .Where(m => !m.IsDeleted).ToList()
            : [];
        return (_account!.ValidatePlanEdit(series, plan), series);
    }

    /// <summary>The edited installment takes the date and value of its row; a new date picks its invoice.</summary>
    private static MovementDetails WithOwnRow(MovementDetails details, FinancialMovement movement,
        IReadOnlyList<Domain.Accounts.InstallmentPlanRow>? plan)
    {
        var row = plan?.FirstOrDefault(r => r.Number == movement.Installment?.Number);
        return row is null
            ? details
            : details with
            {
                Date = row.Date,
                Value = row.Value,
                Invoice = row.Date.Date == movement.Date.Date ? details.Invoice : null,
            };
    }

    /// <summary>The other installments of the plan, each one in the invoice its new date falls in.</summary>
    private async Task<DomainResult> ApplyPlanAsync(ICommandsAccountRepository repo, FinancialMovement edited,
        IReadOnlyList<FinancialMovement> series, IReadOnlyList<Domain.Accounts.InstallmentPlanRow>? plan, Guid userId, DateTime now,
        CancellationToken cancellationToken)
    {
        foreach (var row in plan ?? [])
        {
            var movement = series.First(m => m.Installment!.Number == row.Number);
            var sameDay = row.Date.Date == movement.Date.Date;
            if (movement.Id == edited.Id || (sameDay && row.Value == movement.Value))
            {
                continue;
            }

            var before = MovementState.Of(movement);
            var (resolved, details) = Resolve(DataOf(movement, before));
            if (details is null)
            {
                return resolved;
            }

            var result = _account!.ReviseFinancialMovement(movement, details with
            {
                Date = row.Date,
                Value = row.Value,
                Invoice = sameDay ? InvoiceOf(movement) : null,
                Installment = movement.Installment,
            }, userId, now);
            if (result.IsFailure)
            {
                return result;
            }

            await repo.UpsertFinancialMovement(movement, cancellationToken);
            _account.RecordMovementHistory(movement, Entry(MovementEventAction.Edited, userId, MovementEventOrigin.Web, now,
                MovementState.Diff(before, MovementState.Of(movement)), before: before));
        }

        return DomainResult.Success();
    }

    /// <summary>The live installments after this one.</summary>
    private static async Task<IReadOnlyList<FinancialMovement>> FollowingInstallmentsAsync(ICommandsAccountRepository repo,
        FinancialMovement movement, CancellationToken cancellationToken)
        => movement.Installment is not { } installment
            ? []
            : (await repo.InstallmentMovementsAsync(movement.AccountId, installment.GroupId, cancellationToken))
                .Where(m => !m.IsDeleted && m.Id != movement.Id && m.Installment!.Number > installment.Number)
                .OrderBy(m => m.Installment!.Number)
                .ToList();

    /// <summary>
    /// "This and the following": what the purchase is follows the edit; when each one is paid does not, and neither does
    /// its value unless the edit changed it (a bank plan has a different one in each).
    /// </summary>
    private async Task ApplyToFollowingInstallmentsAsync(ICommandsAccountRepository repo, FinancialMovement edited,
        MovementDetails details, decimal previousValue, Guid userId, DateTime now, CancellationToken cancellationToken)
    {
        foreach (var movement in await FollowingInstallmentsAsync(repo, edited, cancellationToken))
        {
            var before = MovementState.Of(movement);
            var next = details with
            {
                Date = movement.Date,
                Value = details.Value == previousValue ? movement.Value : details.Value,
                Status = movement.Status,
                Invoice = InvoiceOf(movement),
                Installment = movement.Installment,
                Discount = movement.Discount,
                RecurrenceId = null,
            };
            if (_account!.ReviseFinancialMovement(movement, next, userId, now).IsSuccess)
            {
                await repo.UpsertFinancialMovement(movement, cancellationToken);
                _account.RecordMovementHistory(movement, Entry(MovementEventAction.Edited, userId, MovementEventOrigin.Web, now,
                    MovementState.Diff(before, MovementState.Of(movement)), "apply_to_future", before: before));
            }
        }
    }
}
