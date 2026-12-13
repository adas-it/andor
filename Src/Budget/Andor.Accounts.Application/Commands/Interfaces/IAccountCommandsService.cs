using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.Invites.Responses;
using Andor.Accounts.Contracts.SubCategories.Responses;
using Andor.Accounts.Contracts.Categories.Response;
using Andor.Accounts.Contracts.PaymentMethods.Responses;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Commands.Interfaces;

public interface IAccountCommandsService
{
    Task<ApplicationResult<AccountOutput?>> CreateAccountAsync(CreateAccountCommand command);

    Task<ApplicationResult<AccountOutput?>> SeedAccountDefaultsAsync(SeedAccountDefaultsCommand command);




    Task<ApplicationResult<AccountOutput?>> InviteMemberByEmailAsync(InviteMemberByEmailCommand command);

    Task<ApplicationResult<AccountOutput?>> InviteMemberByUserAsync(InviteMemberByUserCommand command);

    Task<ApplicationResult<AccountOutput?>> AnswerInviteAsync(AnswerInviteCommand command);

    Task<ApplicationResult<AccountOutput?>> CancelInviteAsync(CancelInviteCommand command);

    Task<ApplicationResult<InviteOutput?>> ResendInviteAsync(ResendInviteCommand command);

    Task<ApplicationResult<AccountOutput?>> AcceptInviteOnSignupAsync(AcceptInviteOnSignupCommand command);

    Task<ApplicationResult<AccountOutput?>> ChangeMemberRoleAsync(ChangeMemberRoleCommand command);

    Task<ApplicationResult<AccountOutput?>> RemoveMemberAsync(RemoveMemberCommand command);

    Task<ApplicationResult<AccountOutput?>> LeaveAccountAsync(LeaveAccountCommand command);

    Task<ApplicationResult<AccountOutput?>> DeleteAccountAsync(DeleteAccountCommand command);

    /// <summary>Creates a category and returns it (with its id).</summary>
    Task<ApplicationResult<CategoryOutput?>> CreateCustomCategoryAsync(CreateCustomCategoryCommand command);

    Task<ApplicationResult<CategoryOutput?>> UpdateCategoryAsync(UpdateCategoryCommand command);

    Task<ApplicationResult<object?>> DeleteCategoryAsync(DeleteCategoryCommand command);

    Task<ApplicationResult<SubCategoryOutput?>> UpdateSubCategoryAsync(UpdateSubCategoryCommand command);

    Task<ApplicationResult<object?>> DeleteSubCategoryAsync(DeleteSubCategoryCommand command);

    Task<ApplicationResult<PaymentMethodOutput?>> UpdatePaymentMethodAsync(UpdatePaymentMethodCommand command);

    Task<ApplicationResult<object?>> ReassignCardInvoicesAsync(ReassignCardInvoicesCommand command);

    Task<ApplicationResult<PaymentMethodOutput?>> SetPaymentMethodActiveAsync(SetPaymentMethodActiveCommand command);
    Task<ApplicationResult<PaymentMethodOutput?>> SetPaymentMethodPeriodAsync(SetPaymentMethodPeriodCommand command);

    Task<ApplicationResult<CategoryOutput?>> SetCategoryActiveAsync(SetCategoryActiveCommand command);
    Task<ApplicationResult<CategoryOutput?>> SetCategoryPeriodAsync(SetCategoryPeriodCommand command);

    Task<ApplicationResult<SubCategoryOutput?>> SetSubCategoryActiveAsync(SetSubCategoryActiveCommand command);
    Task<ApplicationResult<SubCategoryOutput?>> SetSubCategoryPeriodAsync(SetSubCategoryPeriodCommand command);

    Task<ApplicationResult<object?>> DeletePaymentMethodAsync(DeletePaymentMethodCommand command);

    /// <summary>Creates a subcategory of the account and returns it (with its id).</summary>
    Task<ApplicationResult<SubCategoryOutput?>> CreateCustomSubCategoryAsync(CreateCustomSubCategoryCommand command);

    /// <summary>Creates a payment method and returns it (with its id).</summary>
    Task<ApplicationResult<PaymentMethodOutput?>> CreateCustomPaymentMethodAsync(CreateCustomPaymentMethodCommand command);

    Task<ApplicationResult<AccountOutput?>> UpdateAccountDetailsAsync(UpdateAccountDetailsCommand command);

    Task<ApplicationResult<AccountOutput?>> SetStartMonthAsync(SetAccountStartMonthCommand command);

    Task<ApplicationResult<AccountOutput?>> ReorderAsync(ReorderClassificationCommand command);

    Task<ApplicationResult<AccountOutput?>> SetOpeningBalanceAsync(SetAccountOpeningBalanceCommand command);

    Task<ApplicationResult<AccountOutput?>> GetByIdAsync(AccountId id, CancellationToken cancellationToken);
}
