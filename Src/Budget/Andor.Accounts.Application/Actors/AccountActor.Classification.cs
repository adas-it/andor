using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Akka.Actor;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.Application.Actors;

/// <summary>Edit / delete / (de)activate the account's categories, subcategories and payment methods.</summary>
public partial class AccountActor
{
    private void ReadyClassification()
    {
        ReceiveAsync<ReorderClassificationCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(cmd.SubCategories
                ? _account!.ReorderSubCategories(cmd.Ids.Select(SubCategoryId.Load).ToList(), cmd.CurrentUser.UserId)
                : _account!.ReorderCategories(cmd.Ids.Select(CategoryId.Load).ToList(), cmd.CurrentUser.UserId))));

        ReceiveAsync<UpdateCategoryCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.UpdateCategory(cmd.CategoryId, cmd.Name, cmd.Description, cmd.Avatar, cmd.Color,
                cmd.CurrentUser.UserId))));

        ReceiveAsync<DeleteCategoryCommand>(cmd => RunAsync(cmd.CancellationToken, async repo =>
        {
            var subIds = _account!.SubCategories
                .Where(x => x.SubCategory is { IsDeleted: false } s && s.CategoryId == cmd.CategoryId)
                .Select(x => x.SubCategoryId)
                .ToList();
            var count = await repo.CountMovementsAsync(_account.Id, subIds, null, cmd.CancellationToken);
            return _account.DeleteCategory(cmd.CategoryId, count, cmd.CurrentUser.UserId);
        }));

        ReceiveAsync<SetCategoryActiveCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.SetCategoryActive(cmd.CategoryId, cmd.IsActive, cmd.CurrentUser.UserId))));

        ReceiveAsync<UpdateSubCategoryCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.UpdateSubCategory(cmd.SubCategoryId, cmd.Name, cmd.Description, cmd.CategoryId,
                cmd.DefaultPaymentMethodId, cmd.CurrentUser.UserId))));

        ReceiveAsync<DeleteSubCategoryCommand>(cmd => RunAsync(cmd.CancellationToken, async repo =>
        {
            var count = await repo.CountMovementsAsync(_account!.Id, [cmd.SubCategoryId], null, cmd.CancellationToken);
            return _account.DeleteSubCategory(cmd.SubCategoryId, count, cmd.CurrentUser.UserId);
        }));

        ReceiveAsync<SetSubCategoryActiveCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.SetSubCategoryActive(cmd.SubCategoryId, cmd.IsActive, cmd.CurrentUser.UserId))));

        ReceiveAsync<UpdatePaymentMethodCommand>(cmd => RunAsync(cmd.CancellationToken, async repo =>
        {
            var closingBefore = ClosingDayOf(cmd.PaymentMethodId);
            var result = _account!.UpdatePaymentMethod(cmd.PaymentMethodId, cmd.Name, cmd.Description, cmd.Card, cmd.Color,
                cmd.CurrentUser.UserId);
            if (result.IsSuccess && closingBefore is { } before && ClosingDayOf(cmd.PaymentMethodId) is { } after && before != after)
            {
                await ReassignCardInvoicesAsync(repo, cmd.PaymentMethodId, before, after, cmd.CurrentUser.UserId, cmd.CancellationToken);
            }

            return result;
        }));

        ReceiveAsync<SetPaymentMethodActiveCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.SetPaymentMethodActive(cmd.PaymentMethodId, cmd.IsActive, cmd.CurrentUser.UserId))));

        ReceiveAsync<DeletePaymentMethodCommand>(cmd => RunAsync(cmd.CancellationToken, async repo =>
        {
            var count = await repo.CountMovementsAsync(_account!.Id, null, cmd.PaymentMethodId, cmd.CancellationToken);
            return _account.DeletePaymentMethod(cmd.PaymentMethodId, count, cmd.CurrentUser.UserId);
        }));
    }

    private int? ClosingDayOf(PaymentMethodId id)
        => _account!.PaymentMethods.FirstOrDefault(x => x.PaymentMethodId == id)?.PaymentMethod?.ClosingDay;

    /// <summary>
    /// The card's closing day changed: its purchases go to the invoice of the new closing day (see
    /// <see cref="InvoiceReassignment"/>); the ones in an invoice already paid stay. Each one moved is an edit in its history.
    /// </summary>
    private async Task ReassignCardInvoicesAsync(ICommandsAccountRepository repo, PaymentMethodId cardId, int oldClosingDay,
        int newClosingDay, Guid userId, CancellationToken cancellationToken)
    {
        var movements = (await repo.CardInvoiceMovementsAsync(_account!.Id, cardId, cancellationToken))
            .Where(m => m.IsOnCardInvoice)
            .ToList();
        var paid = await repo.PaidInvoicesAsync(_account.Id, cardId, cancellationToken);
        var moved = InvoiceReassignment.Plan(
            movements.Select(m => new InvoiceReassignment.Purchase(m.Id.Value, DateOnly.FromDateTime(m.Date),
                new InvoicePeriod.Invoice(m.InvoiceYear!.Value, m.InvoiceMonth!.Value), m.Installment)).ToList(),
            paid, oldClosingDay, newClosingDay);

        var now = DateTime.UtcNow;
        foreach (var movement in movements)
        {
            if (!moved.TryGetValue(movement.Id.Value, out var invoice))
            {
                continue;
            }

            var before = MovementState.Of(movement);
            var (_, details) = Resolve(DataOf(movement, before));
            if (details is null)
            {
                continue;
            }

            if (_account.ReviseFinancialMovement(movement, details with { Invoice = invoice }, userId, now).IsSuccess)
            {
                await repo.UpsertFinancialMovement(movement, cancellationToken);
                _account.RecordMovementHistory(movement, Entry(MovementEventAction.Edited, userId, MovementEventOrigin.Web, now,
                    MovementState.Diff(before, MovementState.Of(movement)), "card_closing_day", before: before));
            }
        }
    }

    /// <summary>Runs a domain operation, persists it when it raised events, answers <c>(DomainResult, Account)</c>.</summary>
    private async Task RunAsync(CancellationToken cancellationToken, Func<ICommandsAccountRepository, Task<DomainResult>> operation)
    {
        using var scope = _serviceProvider.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();

        var result = await operation(repo);

        if (result.IsSuccess && _account!.Events.Count > 0)
        {
            await repo.PersistAsync(_account, cancellationToken);
        }

        Sender.Tell((result, _account));
    }
}
