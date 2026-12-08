using Akka.Actor;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.FinancialMovements;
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
