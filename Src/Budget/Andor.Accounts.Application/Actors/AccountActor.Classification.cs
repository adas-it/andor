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
            return await DeleteWithTrashAsync(repo, subIds, null, cmd.DiscardTrashed, cmd.CurrentUser.UserId,
                trashed => _account.DeleteCategory(cmd.CategoryId, count, cmd.CurrentUser.UserId, trashed), cmd.CancellationToken);
        }));

        ReceiveAsync<SetCategoryPeriodCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.SetCategoryPeriod(cmd.CategoryId, cmd.From, cmd.To, cmd.CurrentUser.UserId))));

        ReceiveAsync<SetCategoryActiveCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.SetCategoryActive(cmd.CategoryId, cmd.IsActive, cmd.CurrentUser.UserId))));

        ReceiveAsync<UpdateSubCategoryCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.UpdateSubCategory(cmd.SubCategoryId, cmd.Name, cmd.Description, cmd.CategoryId,
                cmd.DefaultPaymentMethodId, cmd.CurrentUser.UserId))));

        ReceiveAsync<DeleteSubCategoryCommand>(cmd => RunAsync(cmd.CancellationToken, async repo =>
        {
            var count = await repo.CountMovementsAsync(_account!.Id, [cmd.SubCategoryId], null, cmd.CancellationToken);
            return await DeleteWithTrashAsync(repo, [cmd.SubCategoryId], null, cmd.DiscardTrashed, cmd.CurrentUser.UserId,
                trashed => _account.DeleteSubCategory(cmd.SubCategoryId, count, cmd.CurrentUser.UserId, trashed), cmd.CancellationToken);
        }));

        ReceiveAsync<SetSubCategoryPeriodCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.SetSubCategoryPeriod(cmd.SubCategoryId, cmd.From, cmd.To, cmd.CurrentUser.UserId))));

        ReceiveAsync<SetSubCategoryActiveCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.SetSubCategoryActive(cmd.SubCategoryId, cmd.IsActive, cmd.CurrentUser.UserId))));

        ReceiveAsync<UpdatePaymentMethodCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.UpdatePaymentMethod(cmd.PaymentMethodId, cmd.Name, cmd.Description, cmd.Card, cmd.Color,
                cmd.CurrentUser.UserId))));

        // CardInvoicesReassigner, after a card's closing day changed
        ReceiveAsync<ReassignCardInvoicesCommand>(cmd => RunAsync(cmd.CancellationToken, async repo =>
        {
            await ReassignCardInvoicesAsync(repo, cmd.PaymentMethodId, cmd.CurrentUser.UserId, cmd.CancellationToken);
            return DomainResult.Success();
        }));

        ReceiveAsync<SetPaymentMethodPeriodCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.SetPaymentMethodPeriod(cmd.PaymentMethodId, cmd.From, cmd.To, cmd.CurrentUser.UserId))));

        ReceiveAsync<SetPaymentMethodActiveCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.SetPaymentMethodActive(cmd.PaymentMethodId, cmd.IsActive, cmd.CurrentUser.UserId))));

        ReceiveAsync<DeletePaymentMethodCommand>(cmd => RunAsync(cmd.CancellationToken, async repo =>
        {
            var count = await repo.CountMovementsAsync(_account!.Id, null, cmd.PaymentMethodId, cmd.CancellationToken);
            return await DeleteWithTrashAsync(repo, null, cmd.PaymentMethodId, cmd.DiscardTrashed, cmd.CurrentUser.UserId,
                trashed => _account.DeletePaymentMethod(cmd.PaymentMethodId, count, cmd.CurrentUser.UserId, trashed), cmd.CancellationToken);
        }));
    }

    /// <summary>
    /// Deletes subcategories or a payment method. The movements in the trash that use them could only come back to something
    /// that no longer exists: unless <paramref name="discardTrashed"/>, the delete is refused with their number; with it they
    /// are gone for good. The recurrences that use them stop.
    /// </summary>
    private async Task<DomainResult> DeleteWithTrashAsync(ICommandsAccountRepository repo, IReadOnlyCollection<SubCategoryId>? subCategoryIds,
        PaymentMethodId? paymentMethodId, bool discardTrashed, Guid userId, Func<long, DomainResult> delete, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var trashed = await repo.TrashedMovementsAsync(_account!.Id, subCategoryIds, paymentMethodId, now, cancellationToken);
        // a purchase and its other payments are one item of the trash
        var items = trashed.Count(m => m.ParentMovementId is not { } parent || trashed.All(p => p.Id != parent));
        var result = delete(discardTrashed ? 0 : items);
        if (result.IsFailure)
        {
            return result;
        }

        foreach (var movement in trashed)
        {
            movement.Discard(userId, now);
            await repo.UpsertFinancialMovement(movement, cancellationToken);
        }

        var subs = (subCategoryIds ?? []).Select(x => x.Value).ToHashSet();
        foreach (var recurrence in await repo.ActiveRecurrencesAsync(_account.Id, cancellationToken))
        {
            if (recurrence.Uses(subs, paymentMethodId?.Value))
            {
                await StopRecurrenceAsync(repo, recurrence.Id, now, userId, now, cancellationToken);
            }
        }

        return result;
    }

    private int? ClosingDayOf(PaymentMethodId id)
        => _account!.PaymentMethods.FirstOrDefault(x => x.PaymentMethodId == id)?.PaymentMethod?.ClosingDay;

    /// <summary>
    /// The card's purchases go to the invoices of its closing day (see <see cref="InvoiceReassignment"/>); the ones in an
    /// invoice already paid stay. Each one moved is an edit in its history.
    /// </summary>
    private async Task ReassignCardInvoicesAsync(ICommandsAccountRepository repo, PaymentMethodId cardId, Guid userId,
        CancellationToken cancellationToken)
    {
        if (ClosingDayOf(cardId) is not { } closingDay)
        {
            return;
        }

        var movements = (await repo.CardInvoiceMovementsAsync(_account!.Id, cardId, cancellationToken))
            .Where(m => m.IsOnCardInvoice)
            .ToList();
        var paid = await repo.PaidInvoicesAsync(_account.Id, cardId, cancellationToken);
        var moved = InvoiceReassignment.Plan(
            movements.Select(m => new InvoiceReassignment.Purchase(m.Id.Value, DateOnly.FromDateTime(m.Date),
                new InvoicePeriod.Invoice(m.InvoiceYear!.Value, m.InvoiceMonth!.Value), m.Installment, m.InvoiceIsManual)).ToList(),
            paid, closingDay);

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
