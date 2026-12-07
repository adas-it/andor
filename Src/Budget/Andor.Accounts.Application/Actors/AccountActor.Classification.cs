using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Akka.Actor;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Domain.Accounts.Repositories;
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

        ReceiveAsync<UpdatePaymentMethodCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.UpdatePaymentMethod(cmd.PaymentMethodId, cmd.Name, cmd.Description, cmd.Card, cmd.Color,
                cmd.CurrentUser.UserId))));

        ReceiveAsync<SetPaymentMethodActiveCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.SetPaymentMethodActive(cmd.PaymentMethodId, cmd.IsActive, cmd.CurrentUser.UserId))));

        ReceiveAsync<DeletePaymentMethodCommand>(cmd => RunAsync(cmd.CancellationToken, async repo =>
        {
            var count = await repo.CountMovementsAsync(_account!.Id, null, cmd.PaymentMethodId, cmd.CancellationToken);
            return _account.DeletePaymentMethod(cmd.PaymentMethodId, count, cmd.CurrentUser.UserId);
        }));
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
