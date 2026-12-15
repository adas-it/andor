using Akka.Actor;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.Application.Actors;

/// <summary>Purchases in installments: created together, edited and deleted one or "this and the following".</summary>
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

        await SaveMovementGroupAsync(cmd, movements, now, extraInMonth: 0);
    }

    /// <summary>
    /// Saves the movements of one purchase (installments, or payments with more than one method) in one unit of work; only
    /// the first one is "what the person did", so one notice for the whole purchase.
    /// </summary>
    private async Task SaveMovementGroupAsync(AddFinancialMovementCommand cmd, IReadOnlyList<FinancialMovement> movements, DateTime now,
        int extraInMonth)
    {
        var first = movements[0];
        using var scope = _serviceProvider.CreateScope();
        var monthlyLimit = await LimitAsync(scope.ServiceProvider, _account!.BillingOwnerUserId,
            EntitlementCatalog.Limits.MonthlyTransactionsMax, cmd.CancellationToken);
        var inMonth = await scope.ServiceProvider.GetRequiredService<IAccountUsageQueries>()
            .CountTransactionsInMonthAsync(_account.Id.Value, first.Date, cmd.CancellationToken);

        var result = _account.AddInstallmentPurchase(movements, cmd.CurrentUser.UserId, monthlyLimit, inMonth + extraInMonth);
        if (result.IsSuccess)
        {
            var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
            foreach (var movement in movements)
            {
                await repo.UpsertFinancialMovement(movement, cmd.CancellationToken);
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
            Lines = MovementLineValues.Apportion(details.Lines, first.Value),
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

    /// <summary>The payments of a request with their methods of the account; the failure when one is not found.</summary>
    private (List<Domain.Accounts.SplitPayment> Payments, DomainResult? Failure) ResolvePayments(IReadOnlyList<MovementPaymentRequest> requests)
    {
        var payments = new List<Domain.Accounts.SplitPayment>();
        foreach (var request in requests)
        {
            var method = _account!.PaymentMethods.FirstOrDefault(x => x.PaymentMethodId == request.PaymentMethodId)?.RequiredPaymentMethod;
            if (method is null)
            {
                return ([], NotFound("payments", "PaymentMethod not found.", Domain.Accounts.Errors.AccountErrorCode.FinancialMovementPaymentMethodNotFound));
            }

            payments.Add(new Domain.Accounts.SplitPayment(method, request.Value, request.Installments, request.Invoice));
        }

        return (payments, null);
    }

    /// <summary>
    /// The edit of a purchase paid with more than one method: the whole purchase is edited at once (its payments are a
    /// request of their own), only from its first movement.
    /// </summary>
    private async Task EditSplitPurchaseAsync(EditFinancialMovementCommand cmd, FinancialMovement root,
        Domain.Accounts.Repositories.ICommandsAccountRepository repo, IServiceProvider services)
    {
        if (root.IsExtraPayment)
        {
            Sender.Tell((Refused("financialMovementId", FinancialMovementErrorMessages.SplitPaymentIsFixed, FinancialMovementErrorCode.SplitPaymentIsFixed),
                (FinancialMovement?)null));
            return;
        }

        if (cmd.Payments is not { Count: > 0 } requests || cmd.Installments is not null || cmd.RepeatMonthly == true || cmd.Plan is not null ||
            cmd.FeeValue is not null)
        {
            Sender.Tell((Refused("payments", FinancialMovementErrorMessages.InvalidSplitPayment, FinancialMovementErrorCode.InvalidSplitPayment),
                (FinancialMovement?)null));
            return;
        }

        var (payments, missing) = ResolvePayments(requests);
        if (missing is not null)
        {
            Sender.Tell((missing, (FinancialMovement?)null));
            return;
        }

        // the purchase's own method is the first payment's
        var (resolved, details) = Resolve(KeepingType(cmd.Data with { PaymentMethodId = requests[0].PaymentMethodId }, root));
        if (details == null)
        {
            Sender.Tell((resolved, (FinancialMovement?)null));
            return;
        }

        var now = DateTime.UtcNow;
        var children = (await repo.GetChildMovementsAsync(root.Id, cmd.CancellationToken)).ToList();
        var before = children.Prepend(root).ToDictionary(m => m.Id, MovementState.Of);
        var monthlyLimit = await LimitAsync(services, _account!.BillingOwnerUserId, EntitlementCatalog.Limits.MonthlyTransactionsMax, cmd.CancellationToken);
        var inMonth = await services.GetRequiredService<IAccountUsageQueries>()
            .CountTransactionsInMonthAsync(_account.Id.Value, details.Date, cmd.CancellationToken);
        var (result, edit) = _account.EditSplitPurchase(root, children, details, payments, cmd.CurrentUser.UserId, now, monthlyLimit, inMonth);
        if (edit is null)
        {
            Sender.Tell((result, (FinancialMovement?)null));
            return;
        }

        var origin = cmd.Mobile ? MovementEventOrigin.Mobile : MovementEventOrigin.Web;
        foreach (var movement in edit.Removed.Concat(edit.Kept).Concat(edit.Added))
        {
            await repo.UpsertFinancialMovement(movement, cmd.CancellationToken);
        }

        foreach (var movement in edit.Kept)
        {
            var was = before[movement.Id];
            _account.RecordMovementHistory(movement, Entry(MovementEventAction.Edited, cmd.CurrentUser.UserId, origin, now,
                MovementState.Diff(was, MovementState.Of(movement)), before: was), direct: movement == root);
        }

        foreach (var movement in edit.Added)
        {
            _account.RecordMovementHistory(movement, Entry(MovementEventAction.Created, cmd.CurrentUser.UserId, origin, now,
                MovementState.Diff(null, MovementState.Of(movement))));
        }

        var cashback = await SyncCashbackAsync(repo, root, await CashbackCreditOfAsync(repo, root, cmd.CancellationToken), cmd.CurrentUser.UserId, now,
            MovementOrigin.System, cmd.CancellationToken);
        if (cashback.IsFailure)
        {
            Sender.Tell((cashback, (FinancialMovement?)null));
            return;
        }

        await repo.PersistAsync(_account, cmd.CancellationToken);
        Sender.Tell((result, root));
    }

    /// <summary>A purchase paid with more than one method: one movement per payment, created together.</summary>
    private async Task AddSplitPurchaseAsync(AddFinancialMovementCommand cmd, MovementDetails details)
    {
        var (payments, missing) = ResolvePayments(cmd.Payments!);
        if (missing is not null)
        {
            Sender.Tell((missing, (FinancialMovement?)null));
            return;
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

        await SaveMovementGroupAsync(cmd, movements, now, extraInMonth: 0);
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

    /// <summary>
    /// The live series of the movement, when the edit brings a plan or changes the amount of an advance in installments (they
    /// have to give back the new amount); refused before anything changes.
    /// </summary>
    private async Task<(DomainResult Result, IReadOnlyList<FinancialMovement> Series)> PlanSeriesAsync(ICommandsAccountRepository repo,
        FinancialMovement movement, IReadOnlyList<Domain.Accounts.InstallmentPlanRow>? plan, decimal newValue, CancellationToken cancellationToken)
    {
        var revalued = movement.IsRepaidInInstallments && newValue != movement.Value;
        if (plan is null && !revalued)
        {
            return (DomainResult.Success(), []);
        }

        IReadOnlyList<FinancialMovement> series = movement.IsRepaidInInstallments
            ? await RepaymentsOfAsync(repo, movement, cancellationToken)
            : movement.Installment is { } installment
                ? (await repo.InstallmentMovementsAsync(movement.AccountId, installment.GroupId, cancellationToken))
                    .Where(m => !m.IsDeleted).ToList()
                : [];
        // what they give back of the advance: what they carry today (less than the amount when one was deleted), by the change
        return (_account!.ValidatePlanEdit(series, plan ?? [], revalued ? series.Sum(m => m.PrincipalValue ?? 0) + newValue - movement.Value : null),
            series);
    }

    /// <summary>The live installments of a card cash advance.</summary>
    private static async Task<IReadOnlyList<FinancialMovement>> RepaymentsOfAsync(ICommandsAccountRepository repo,
        FinancialMovement advance, CancellationToken cancellationToken)
        => (await repo.GetChildMovementsAsync(advance.Id, cancellationToken))
            .Where(m => m.IsAdvanceRepayment && !m.IsDeleted)
            .OrderBy(m => m.Installment!.Number)
            .ToList();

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
                Lines = MovementLineValues.Apportion(details.Lines, row.Value),
                Invoice = row.Invoice ?? (row.Date.Date == movement.Date.Date ? details.Invoice : null),
            };
    }

    /// <summary>
    /// The other installments of the plan, each one in the invoice its new date falls in. Those the edit already reached
    /// (<paramref name="revised"/>) have their row.
    /// </summary>
    private async Task<DomainResult> ApplyPlanAsync(ICommandsAccountRepository repo, FinancialMovement edited,
        IReadOnlyList<FinancialMovement> series, IReadOnlyList<Domain.Accounts.InstallmentPlanRow>? plan,
        IReadOnlySet<FinancialMovementId> revised, Guid userId, DateTime now, CancellationToken cancellationToken)
    {
        foreach (var row in plan ?? [])
        {
            var movement = series.First(m => m.Installment!.Number == row.Number);
            if (movement.Id == edited.Id || revised.Contains(movement.Id) || IsAsPlanned(movement, row))
            {
                continue;
            }

            var result = await ReviseInstallmentAsync(repo, movement, row, userId, now, cancellationToken);
            if (result.IsFailure)
            {
                return result;
            }
        }

        return DomainResult.Success();
    }

    /// <summary>
    /// What an edit of a card cash advance takes to its installments: the rows of the plan, what they carry of the advance (by
    /// the change of its amount, when there is one) shared out again over the new values, and the new name (an installment
    /// renamed by itself keeps its own).
    /// </summary>
    private async Task<DomainResult> ApplyToRepaymentsAsync(ICommandsAccountRepository repo, FinancialMovement advance,
        string previousName, decimal previousValue, IReadOnlyList<Domain.Accounts.InstallmentPlanRow>? plan, Guid userId, DateTime now,
        CancellationToken cancellationToken)
    {
        var renamed = advance.Name != previousName;
        var revalued = advance.Value != previousValue;
        if (!advance.IsRepaidInInstallments || (plan is null && !renamed && !revalued))
        {
            return DomainResult.Success();
        }

        var repayments = await RepaymentsOfAsync(repo, advance, cancellationToken);
        var rows = repayments
            .Select(m => plan?.FirstOrDefault(r => r.Number == m.Installment!.Number) ??
                         new Domain.Accounts.InstallmentPlanRow(m.Installment!.Number, m.Date, m.Value))
            .ToList();
        var principals = plan is null && !revalued
            ? repayments.Select(m => m.PrincipalValue!.Value).ToList()
            : Domain.Accounts.Account.Principals(repayments.Sum(m => m.PrincipalValue!.Value) + advance.Value - previousValue,
                rows.Select(r => r.Value).ToList());

        for (var index = 0; index < repayments.Count; index++)
        {
            var movement = repayments[index];
            var name = renamed && movement.Name == previousName ? advance.Name : movement.Name;
            if (IsAsPlanned(movement, rows[index]) && principals[index] == movement.PrincipalValue && name == movement.Name)
            {
                continue;
            }

            var result = await ReviseInstallmentAsync(repo, movement, rows[index], userId, now, cancellationToken,
                principals[index], name);
            if (result.IsFailure)
            {
                return result;
            }
        }

        return DomainResult.Success();
    }

    private static bool IsAsPlanned(FinancialMovement movement, Domain.Accounts.InstallmentPlanRow row)
        => row.Date.Date == movement.Date.Date && row.Value == movement.Value &&
           (row.Invoice is null || row.Invoice == InvoiceOf(movement));

    /// <summary>One installment takes the date and value of its row, in the invoice chosen or the one of a new date.</summary>
    private async Task<DomainResult> ReviseInstallmentAsync(ICommandsAccountRepository repo, FinancialMovement movement,
        Domain.Accounts.InstallmentPlanRow row, Guid userId, DateTime now, CancellationToken cancellationToken,
        decimal? principal = null, string? name = null)
    {
        var before = MovementState.Of(movement);
        var (resolved, details) = Resolve(DataOf(movement, before));
        if (details is null)
        {
            return resolved;
        }

        var result = _account!.ReviseFinancialMovement(movement, details with
        {
            Name = name ?? details.Name,
            Date = row.Date,
            Value = row.Value,
            Lines = MovementLineValues.Apportion(details.Lines, row.Value),
            Invoice = row.Invoice ?? (row.Date.Date == movement.Date.Date ? InvoiceOf(movement) : null),
            Installment = movement.Installment,
            Principal = principal,
        }, userId, now);
        if (result.IsSuccess)
        {
            await repo.UpsertFinancialMovement(movement, cancellationToken);
            _account.RecordMovementHistory(movement, Entry(MovementEventAction.Edited, userId, MovementEventOrigin.Web, now,
                MovementState.Diff(before, MovementState.Of(movement)), before: before));
        }

        return result;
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
    /// The same edit on other installments: what the purchase is follows it; when each one is paid does not, and neither does
    /// its value unless the edit changed it (a bank plan has a different one in each). "This and the following" leaves the
    /// paid ones alone; "all" reaches them too, without moving their method or invoice.
    /// <para>
    /// An installment with a row in the plan takes it here, in the same revision: revising it twice in one save fails.
    /// Returns the installments revised.
    /// </para>
    /// </summary>
    private async Task<IReadOnlySet<FinancialMovementId>> ApplyToInstallmentsAsync(ICommandsAccountRepository repo,
        FinancialMovement edited, MovementDetails details, decimal previousValue, InstallmentScope scope,
        IReadOnlyList<Domain.Accounts.InstallmentPlanRow>? plan, Guid userId, DateTime now, CancellationToken cancellationToken)
    {
        var revised = new HashSet<FinancialMovementId>();
        var others = scope == InstallmentScope.All
            ? await OtherInstallmentsAsync(repo, edited, cancellationToken)
            : await FollowingInstallmentsAsync(repo, edited, cancellationToken);
        var paidInvoices = new Dictionary<PaymentMethodId, IReadOnlySet<Domain.PaymentMethods.InvoicePeriod.Invoice>>();
        foreach (var movement in others)
        {
            var paid = await IsPaidAsync(repo, movement, paidInvoices, cancellationToken);
            if (paid && scope != InstallmentScope.All)
            {
                continue;
            }

            var before = MovementState.Of(movement);
            var row = plan?.FirstOrDefault(r => r.Number == movement.Installment!.Number && !IsAsPlanned(movement, r));
            var date = row?.Date ?? movement.Date;
            var value = row?.Value ?? (details.Value == previousValue ? movement.Value : details.Value);
            var next = details with
            {
                Date = date,
                Value = value,
                Lines = MovementLineValues.Apportion(details.Lines, value),
                PaymentMethod = paid ? movement.RequiredPaymentMethod : details.PaymentMethod,
                Status = movement.Status,
                Invoice = row is null ? InvoiceOf(movement) : row.Invoice ?? (date.Date == movement.Date.Date ? InvoiceOf(movement) : null),
                InvoiceIsManual = row is null ? movement.InvoiceIsManual : null,
                Installment = movement.Installment,
                Discount = movement.Discount,
                RecurrenceId = null,
            };
            if (_account!.ReviseFinancialMovement(movement, next, userId, now).IsSuccess)
            {
                await repo.UpsertFinancialMovement(movement, cancellationToken);
                _account.RecordMovementHistory(movement, Entry(MovementEventAction.Edited, userId, MovementEventOrigin.Web, now,
                    MovementState.Diff(before, MovementState.Of(movement)), "apply_to_future", before: before));
                revised.Add(movement.Id);
            }
        }

        return revised;
    }

    /// <summary>The live installments of the purchase but this one.</summary>
    private static async Task<IReadOnlyList<FinancialMovement>> OtherInstallmentsAsync(ICommandsAccountRepository repo,
        FinancialMovement movement, CancellationToken cancellationToken)
        => movement.Installment is not { } installment
            ? []
            : (await repo.InstallmentMovementsAsync(movement.AccountId, installment.GroupId, cancellationToken))
                .Where(m => !m.IsDeleted && m.Id != movement.Id)
                .OrderBy(m => m.Installment!.Number)
                .ToList();

    /// <summary>On a card, paid when its invoice is; elsewhere, when it is realized.</summary>
    private async Task<bool> IsPaidAsync(ICommandsAccountRepository repo, FinancialMovement movement,
        Dictionary<PaymentMethodId, IReadOnlySet<Domain.PaymentMethods.InvoicePeriod.Invoice>> paidInvoices,
        CancellationToken cancellationToken)
    {
        if (InvoiceOf(movement) is not { } invoice)
        {
            return movement.Status == Domain.MovementStatuses.MovementStatus.Accomplished;
        }

        if (!paidInvoices.TryGetValue(movement.PaymentMethodId, out var paid))
        {
            paid = await repo.SettledInvoicesAsync(_account!.Id, movement.PaymentMethodId, cancellationToken);
            paidInvoices[movement.PaymentMethodId] = paid;
        }

        return paid.Contains(invoice);
    }
}
