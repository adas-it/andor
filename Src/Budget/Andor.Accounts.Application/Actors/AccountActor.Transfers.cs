using Akka.Actor;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.Application.Actors;

/// <summary>
/// Card cash advances (spec transferencias): the advance and its optional fee (an expense, child of the advance) are
/// created in the same unit of work, each with its own event; a fee can also be launched later for an advance.
/// </summary>
public partial class AccountActor
{
    private static DomainResult Refused(string field, string message, Andor.Domain.Common.ValuesObjects.DomainErrorCode code)
        => DomainResult.Failure(errors: [new Notification(field, message, code)]);

    private async Task AddTransferAsync(AddFinancialMovementCommand cmd, MovementDetails details)
    {
        if (cmd.FeeValue is { } feeValue && (details.Type != Andor.Accounts.Domain.MovementTypes.MovementType.Transfer || feeValue <= 0 ||
                                             decimal.Round(feeValue, 2) != feeValue))
        {
            Sender.Tell((Refused("fee", FinancialMovementErrorMessages.TransferFeeInvalid, FinancialMovementErrorCode.TransferFeeInvalid),
                (FinancialMovement?)null));
            return;
        }

        var now = DateTime.UtcNow;
        // a transfer is never repeated: asking for it is refused by the transfer's own rules
        var (created, advance) = FinancialMovement.Create(cmd.FinancialMovementId,
            (cmd.RepeatMonthly ? details with { RecurrenceId = Guid.NewGuid() } : details) with
            {
                RepaidInInstallments = cmd.Installments is not null,
            },
            _account!, cmd.CurrentUser.UserId, now, cmd.Origin, cmd.OriginDetail);
        if (advance == null)
        {
            Sender.Tell((created, (FinancialMovement?)null));
            return;
        }

        FinancialMovement? fee = null;
        if (cmd.FeeValue is { } value)
        {
            var (feeResult, feeMovement) = CreateFee(advance, value, cmd.FeeName, cmd.CurrentUser.UserId, now, cmd.Origin,
                cmd.OriginDetail);
            if (feeMovement == null)
            {
                Sender.Tell((feeResult, (FinancialMovement?)null));
                return;
            }

            fee = feeMovement;
        }

        var (planned, repayments) = RepaymentOf(advance, cmd, now);
        if (planned.IsFailure)
        {
            Sender.Tell((planned, (FinancialMovement?)null));
            return;
        }

        using var scope = _serviceProvider.CreateScope();
        var monthlyLimit = await LimitAsync(scope.ServiceProvider, _account!.BillingOwnerUserId,
            EntitlementCatalog.Limits.MonthlyTransactionsMax, cmd.CancellationToken);
        var inMonth = await scope.ServiceProvider.GetRequiredService<IAccountUsageQueries>()
            .CountTransactionsInMonthAsync(_account.Id.Value, advance.Date, cmd.CancellationToken);

        var result = _account.AddCardCashAdvance(advance, fee, cmd.CurrentUser.UserId, monthlyLimit, inMonth, repayments);
        if (result.IsSuccess)
        {
            var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
            var origin = FinancialMovementEvent.OriginOf(cmd.Origin);
            await repo.UpsertFinancialMovement(advance, cmd.CancellationToken);
            var diffs = MovementState.Diff(null, MovementState.Of(advance)).ToList();
            if (fee is not null)
            {
                diffs.Add(MovementState.FeeDiff(fee.Value));
            }

            _account.RecordMovementHistory(advance, Entry(MovementEventAction.Created, cmd.CurrentUser.UserId, origin, now, diffs,
                cmd.OriginDetail), direct: true);
            if (fee is not null)
            {
                await repo.UpsertFinancialMovement(fee, cmd.CancellationToken);
                _account.RecordMovementHistory(fee, Entry(MovementEventAction.Created, cmd.CurrentUser.UserId, origin, now,
                    MovementState.Diff(null, MovementState.Of(fee)), cmd.OriginDetail));
            }

            foreach (var repayment in repayments)
            {
                await repo.UpsertFinancialMovement(repayment, cmd.CancellationToken);
                _account.RecordMovementHistory(repayment, Entry(MovementEventAction.Created, cmd.CurrentUser.UserId, origin, now,
                    MovementState.Diff(null, MovementState.Of(repayment)), cmd.OriginDetail));
            }

            await repo.PersistAsync(_account, cmd.CancellationToken);
        }

        Sender.Tell((result, result.IsSuccess ? advance : null));
    }

    /// <summary>The installments of an advance recorded to be repaid in parts; none otherwise.</summary>
    private (DomainResult, IReadOnlyList<FinancialMovement>) RepaymentOf(FinancialMovement advance, AddFinancialMovementCommand cmd,
        DateTime now)
    {
        if (cmd.Installments is not { } plan)
        {
            return (DomainResult.Success(), []);
        }

        var subCategory = _account!.TransferFeeSubCategory();
        return subCategory is null
            ? (Refused("installments", FinancialMovementErrorMessages.TransferFeeSubCategoryUnavailable,
                FinancialMovementErrorCode.TransferFeeSubCategoryUnavailable), [])
            : _account.BuildAdvanceRepayment(advance, plan, subCategory, cmd.CurrentUser.UserId, now, cmd.Origin, cmd.OriginDetail);
    }

    /// <summary>The fee of an advance: an expense in the bank fees template subcategory, same card, date and invoice.</summary>
    private (DomainResult, FinancialMovement?) CreateFee(FinancialMovement advance, decimal value, string name, Guid userId, DateTime now,
        MovementOrigin origin, string? originDetail)
    {
        var subCategory = _account!.TransferFeeSubCategory();
        if (subCategory == null)
        {
            return (Refused("fee", FinancialMovementErrorMessages.TransferFeeSubCategoryUnavailable,
                FinancialMovementErrorCode.TransferFeeSubCategoryUnavailable), null);
        }

        InvoicePeriod.Invoice? invoice = advance.InvoiceYear is { } year && advance.InvoiceMonth is { } month ? new InvoicePeriod.Invoice(year, month) : null;
        var details = new MovementDetails(advance.Date, name, null, value, advance.RequiredPaymentMethod, MovementStatus.Accomplished,
            SubCategory: subCategory, Invoice: invoice);
        return FinancialMovement.Create(FinancialMovementId.New(), details, _account, userId, now, origin, originDetail);
    }

    /// <summary>The fee typed in the edit of an advance: created, changed or (zero) removed in the same unit of work.</summary>
    private async Task<DomainResult> SetFeeAsync(ICommandsAccountRepository repo, IServiceProvider services, FinancialMovement advance,
        EditFinancialMovementCommand cmd, DateTime now)
    {
        if (cmd.FeeValue is not { } value || !advance.IsCardCashAdvance)
        {
            return DomainResult.Success();
        }

        var userId = cmd.CurrentUser.UserId;
        var origin = cmd.Mobile ? MovementEventOrigin.Mobile : MovementEventOrigin.Web;
        var children = await repo.GetChildMovementsAsync(advance.Id, cmd.CancellationToken);
        var fee = children.FirstOrDefault(x => x.IsAdvanceFee && !x.IsDeleted);
        if (fee is null)
        {
            return value == 0 ? DomainResult.Success() : await LaunchFeeAsync(repo, services, advance, value, children, cmd, now);
        }

        if (value == fee.Value)
        {
            return DomainResult.Success();
        }

        var before = MovementState.Of(fee);
        if (value == 0)
        {
            var (removed, _) = _account!.RemoveFinancialMovementWithChildren(fee, userId, []);
            if (removed.IsSuccess)
            {
                await repo.UpsertFinancialMovement(fee, cmd.CancellationToken);
                _account.RecordMovementHistory(fee, Entry(MovementEventAction.Deleted, userId, origin, fee.DeletedAt ?? now,
                    before: before));
            }

            return removed;
        }

        var (resolved, details) = Resolve(DataOf(fee, before));
        if (details is null)
        {
            return resolved;
        }

        var result = _account!.ReviseFinancialMovement(fee,
            Domain.Accounts.Account.FeeFollowing(details, advance) with { Value = value }, userId, now);
        if (result.IsSuccess)
        {
            await repo.UpsertFinancialMovement(fee, cmd.CancellationToken);
            _account.RecordMovementHistory(fee, Entry(MovementEventAction.Edited, userId, origin, now,
                MovementState.Diff(before, MovementState.Of(fee)), before: before));
        }

        return result;
    }

    private async Task<DomainResult> LaunchFeeAsync(ICommandsAccountRepository repo, IServiceProvider services, FinancialMovement advance,
        decimal value, IReadOnlyList<FinancialMovement> children, EditFinancialMovementCommand cmd, DateTime now)
    {
        var userId = cmd.CurrentUser.UserId;
        var (created, fee) = CreateFee(advance, value, cmd.FeeName, userId, now,
            cmd.Mobile ? MovementOrigin.Mobile : MovementOrigin.Manual, null);
        if (fee is null)
        {
            return created;
        }

        var attached = _account!.AttachFee(fee, advance, children);
        if (attached.IsFailure)
        {
            return attached;
        }

        var monthlyLimit = await LimitAsync(services, _account.BillingOwnerUserId, EntitlementCatalog.Limits.MonthlyTransactionsMax,
            cmd.CancellationToken);
        var inMonth = await services.GetRequiredService<IAccountUsageQueries>()
            .CountTransactionsInMonthAsync(_account.Id.Value, fee.Date, cmd.CancellationToken);
        var result = _account.AddFinancialMovement(fee, userId, monthlyLimit, inMonth);
        if (result.IsSuccess)
        {
            await repo.UpsertFinancialMovement(fee, cmd.CancellationToken);
            _account.RecordMovementHistory(fee, Entry(MovementEventAction.Created, userId, FinancialMovementEvent.OriginOf(fee.Origin),
                now, MovementState.Diff(null, MovementState.Of(fee))));
        }

        return result;
    }

    /// <summary>"Lançar taxa": an expense launched later as the fee of a live card cash advance that has none.</summary>
    private async Task AddFeeOfAdvanceAsync(AddFinancialMovementCommand cmd, MovementDetails details, FinancialMovementId parentId)
    {
        var now = DateTime.UtcNow;
        var (repo, parent, scope) = await LoadMovementAsync(parentId, cmd.CancellationToken);
        using var _ = scope;
        if (parent is { IsCardCashAdvance: true })
        {
            details = Domain.Accounts.Account.FeeFollowing(details, parent);
        }

        var (created, fee) = FinancialMovement.Create(cmd.FinancialMovementId,
            cmd.RepeatMonthly ? details with { RecurrenceId = Guid.NewGuid() } : details,
            _account!, cmd.CurrentUser.UserId, now, cmd.Origin, cmd.OriginDetail);
        if (fee == null)
        {
            Sender.Tell((created, (FinancialMovement?)null));
            return;
        }

        var children = parent is null ? [] : await repo.GetChildMovementsAsync(parent.Id, cmd.CancellationToken);
        var attached = _account!.AttachFee(fee, parent, children);
        if (attached.IsFailure || fee.RecurrenceId is not null)
        {
            Sender.Tell((attached.IsFailure ? attached : Refused("parentMovementId", FinancialMovementErrorMessages.TransferParentInvalid,
                FinancialMovementErrorCode.TransferParentInvalid), (FinancialMovement?)null));
            return;
        }

        var monthlyLimit = await LimitAsync(scope.ServiceProvider, _account.BillingOwnerUserId,
            EntitlementCatalog.Limits.MonthlyTransactionsMax, cmd.CancellationToken);
        var inMonth = await scope.ServiceProvider.GetRequiredService<IAccountUsageQueries>()
            .CountTransactionsInMonthAsync(_account.Id.Value, fee.Date, cmd.CancellationToken);

        var result = _account.AddFinancialMovement(fee, cmd.CurrentUser.UserId, monthlyLimit, inMonth);
        if (result.IsSuccess)
        {
            await repo.UpsertFinancialMovement(fee, cmd.CancellationToken);
            _account.RecordMovementHistory(fee, Entry(MovementEventAction.Created, cmd.CurrentUser.UserId,
                FinancialMovementEvent.OriginOf(cmd.Origin), now, MovementState.Diff(null, MovementState.Of(fee)), cmd.OriginDetail),
                direct: true);
            await repo.PersistAsync(_account, cmd.CancellationToken);
        }

        Sender.Tell((result, result.IsSuccess ? fee : null));
    }

    /// <summary>After a card cash advance changed, its live fee moves with it, in the same unit of work.</summary>
    private async Task<DomainResult> MoveFeeWithAsync(ICommandsAccountRepository repo, FinancialMovement advance, Guid userId,
        DateTime now, CancellationToken cancellationToken)
    {
        if (!advance.IsCardCashAdvance)
        {
            return DomainResult.Success();
        }

        var fee = (await repo.GetChildMovementsAsync(advance.Id, cancellationToken)).FirstOrDefault(x => x.IsAdvanceFee && !x.IsDeleted);
        // an advance in installments is on no invoice: its fee is in the one of its date
        if (fee is null || (fee.Date == advance.Date && fee.PaymentMethodId == advance.PaymentMethodId &&
                            (advance.IsRepaidInInstallments ||
                             (fee.InvoiceYear == advance.InvoiceYear && fee.InvoiceMonth == advance.InvoiceMonth))))
        {
            return DomainResult.Success();
        }

        var before = MovementState.Of(fee);
        var (resolved, details) = Resolve(DataOf(fee, before));
        if (details is null)
        {
            return resolved;
        }

        var result = _account!.ReviseFinancialMovement(fee, Domain.Accounts.Account.FeeFollowing(details, advance), userId, now);
        if (result.IsSuccess)
        {
            await repo.UpsertFinancialMovement(fee, cancellationToken);
            _account.RecordMovementHistory(fee, Entry(MovementEventAction.Edited, userId, MovementEventOrigin.Web, now,
                MovementState.Diff(before, MovementState.Of(fee)), before: before));
        }

        return result;
    }
}
