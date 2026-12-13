using Akka.Actor;
using Akka.Hosting;
using Andor.Accounts.Application.Actors;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Commands.Interfaces;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.Invites.Responses;
using Andor.Accounts.Contracts.SubCategories.Responses;
using Andor.Accounts.Contracts.Categories.Response;
using Andor.Accounts.Contracts.PaymentMethods.Responses;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Foundation.Application.Commands;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Commands;

public class AccountCommandsService(ActorRegistry registry, ICommandsAccountRepository repository) : IAccountCommandsService
{
    private readonly IActorRef _accountActor = registry.Get<AccountManagerActor>();

    public Task<ApplicationResult<AccountOutput?>> CreateAccountAsync(CreateAccountCommand command)
        => Handler(command);

    public Task<ApplicationResult<AccountOutput?>> SeedAccountDefaultsAsync(SeedAccountDefaultsCommand command)
        => Handler(command);

    public Task<ApplicationResult<AccountOutput?>> InviteMemberByEmailAsync(InviteMemberByEmailCommand command)
        => Handler(command);

    public Task<ApplicationResult<AccountOutput?>> InviteMemberByUserAsync(InviteMemberByUserCommand command)
        => Handler(command);

    public Task<ApplicationResult<AccountOutput?>> AnswerInviteAsync(AnswerInviteCommand command)
        => Handler(command);

    public Task<ApplicationResult<AccountOutput?>> CancelInviteAsync(CancelInviteCommand command) => Handler(command);

    public Task<ApplicationResult<InviteOutput?>> ResendInviteAsync(ResendInviteCommand command)
        => Handler<Account, InviteOutput?>(command, account => account.Invites
            .FirstOrDefault(x => x.Id == command.InviteId).ToInviteOutput());

    public Task<ApplicationResult<AccountOutput?>> AcceptInviteOnSignupAsync(AcceptInviteOnSignupCommand command) => Handler(command);

    public Task<ApplicationResult<AccountOutput?>> ChangeMemberRoleAsync(ChangeMemberRoleCommand command) => Handler(command);

    public Task<ApplicationResult<AccountOutput?>> RemoveMemberAsync(RemoveMemberCommand command) => Handler(command);

    public Task<ApplicationResult<AccountOutput?>> LeaveAccountAsync(LeaveAccountCommand command) => Handler(command);

    public Task<ApplicationResult<AccountOutput?>> DeleteAccountAsync(DeleteAccountCommand command) => Handler(command);

    public Task<ApplicationResult<CategoryOutput?>> CreateCustomCategoryAsync(CreateCustomCategoryCommand command)
        => Handler<Account, CategoryOutput?>(command, account => CategoryOf(account, command.CategoryId));

    public Task<ApplicationResult<CategoryOutput?>> UpdateCategoryAsync(UpdateCategoryCommand command)
        => Handler<Account, CategoryOutput?>(command, account => CategoryOf(account, command.CategoryId));

    public Task<ApplicationResult<CategoryOutput?>> SetCategoryPeriodAsync(SetCategoryPeriodCommand command)
        => Handler<Account, CategoryOutput?>(command, account => CategoryOf(account, command.CategoryId));

    public Task<ApplicationResult<CategoryOutput?>> SetCategoryActiveAsync(SetCategoryActiveCommand command)
        => Handler<Account, CategoryOutput?>(command, account => CategoryOf(account, command.CategoryId));

    public Task<ApplicationResult<object?>> DeleteCategoryAsync(DeleteCategoryCommand command)
        => Handler<Account, object?>(command, _ => null);

    public Task<ApplicationResult<SubCategoryOutput?>> UpdateSubCategoryAsync(UpdateSubCategoryCommand command)
        => Handler<Account, SubCategoryOutput?>(command, account => account.ActiveSubCategories()
            .FirstOrDefault(x => x.SubCategoryId == command.SubCategoryId)?.ToSubCategoryOutput(account));

    public Task<ApplicationResult<SubCategoryOutput?>> SetSubCategoryPeriodAsync(SetSubCategoryPeriodCommand command)
        => Handler<Account, SubCategoryOutput?>(command, account => account.ActiveSubCategories()
            .FirstOrDefault(x => x.SubCategoryId == command.SubCategoryId)?.ToSubCategoryOutput(account));

    public Task<ApplicationResult<SubCategoryOutput?>> SetSubCategoryActiveAsync(SetSubCategoryActiveCommand command)
        => Handler<Account, SubCategoryOutput?>(command, account => account.ActiveSubCategories()
            .FirstOrDefault(x => x.SubCategoryId == command.SubCategoryId)?.ToSubCategoryOutput(account));

    public Task<ApplicationResult<object?>> DeleteSubCategoryAsync(DeleteSubCategoryCommand command)
        => Handler<Account, object?>(command, _ => null);

    public Task<ApplicationResult<PaymentMethodOutput?>> UpdatePaymentMethodAsync(UpdatePaymentMethodCommand command)
        => Handler<Account, PaymentMethodOutput?>(command, account => PaymentMethodOf(account, command.PaymentMethodId));

    public Task<ApplicationResult<object?>> ReassignCardInvoicesAsync(ReassignCardInvoicesCommand command)
        => Handler<Account, object?>(command, _ => null);

    public Task<ApplicationResult<PaymentMethodOutput?>> SetPaymentMethodPeriodAsync(SetPaymentMethodPeriodCommand command)
        => Handler<Account, PaymentMethodOutput?>(command, account => PaymentMethodOf(account, command.PaymentMethodId));

    public Task<ApplicationResult<PaymentMethodOutput?>> SetPaymentMethodActiveAsync(SetPaymentMethodActiveCommand command)
        => Handler<Account, PaymentMethodOutput?>(command, account => PaymentMethodOf(account, command.PaymentMethodId));

    public Task<ApplicationResult<object?>> DeletePaymentMethodAsync(DeletePaymentMethodCommand command)
        => Handler<Account, object?>(command, _ => null);

    private static CategoryOutput? CategoryOf(Account account, Andor.Accounts.Domain.Categories.ValueObjects.CategoryId id)
        => account.ActiveCategories().FirstOrDefault(x => x.CategoryId == id)?.ToCategoryOutput(account);

    private static PaymentMethodOutput? PaymentMethodOf(Account account, Andor.Accounts.Domain.PaymentMethods.ValueObjects.PaymentMethodId id)
        => account.ActivePaymentMethodLinks().FirstOrDefault(x => x.PaymentMethodId == id)?.ToPaymentMethodOutput(account);

    public Task<ApplicationResult<SubCategoryOutput?>> CreateCustomSubCategoryAsync(CreateCustomSubCategoryCommand command)
        => Handler<Account, SubCategoryOutput?>(command, account => account.SubCategories
            .Where(x => x.SubCategoryId == command.SubCategoryId)
            .Select(x => x.SubCategory.ToSubCategoryOutput(x.Order))
            .FirstOrDefault());

    public Task<ApplicationResult<PaymentMethodOutput?>> CreateCustomPaymentMethodAsync(CreateCustomPaymentMethodCommand command)
        => Handler<Account, PaymentMethodOutput?>(command, account => PaymentMethodOf(account, command.PaymentMethodId));

    public Task<ApplicationResult<AccountOutput?>> UpdateAccountDetailsAsync(UpdateAccountDetailsCommand command)
        => Handler(command);

    public Task<ApplicationResult<AccountOutput?>> SetStartMonthAsync(SetAccountStartMonthCommand command)
        => Handler(command);

    public Task<ApplicationResult<AccountOutput?>> ReorderAsync(ReorderClassificationCommand command)
        => Handler(command);

    public Task<ApplicationResult<AccountOutput?>> SetOpeningBalanceAsync(SetAccountOpeningBalanceCommand command)
        => Handler(command);

    public async Task<ApplicationResult<AccountOutput?>> GetByIdAsync(AccountId id, CancellationToken cancellationToken)
    {
        var response = ApplicationResult<AccountOutput?>.Success();

        var account = await repository.GetByIdAsync(id, cancellationToken);

        if (account != null)
        {
            _ = response.SetData(account.ToAccountOutput());
        }

        return response;
    }

    private Task<ApplicationResult<AccountOutput?>> Handler(ICommands<AccountId> command)
        => Handler<Account, AccountOutput?>(command, x => x.ToAccountOutput());

    private async Task<ApplicationResult<TResponse>> Handler<TResult, TResponse>(
        ICommands<AccountId> command, Func<TResult, TResponse> mapper)
        where TResult : class?
        where TResponse : class?
    {
        var response = ApplicationResult<TResponse>.Success();

        var (result, account) = await _accountActor.Ask<(DomainResult, TResult)>(command,
            command.CancellationToken);

        if (result.IsFailure)
        {
            await HandleAccountResult.HandleResultAccount(result, response);
            return response;
        }

        if (account != null)
        {
            _ = response.SetData(mapper(account));
        }

        return response;
    }
}
