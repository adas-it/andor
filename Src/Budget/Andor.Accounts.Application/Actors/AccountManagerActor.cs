using Akka.Actor;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Foundation.Application.Commands;

namespace Andor.Accounts.Application.Actors;

public class AccountManagerActor : ReceiveActor
{
    public AccountManagerActor(IServiceProvider serviceProvider)
    {
        Receive<CreateAccountCommand>(cmd =>
        {
            Handler(serviceProvider, cmd);
        });

        Receive<SeedAccountDefaultsCommand>(cmd =>
        {
            Handler(serviceProvider, cmd);
        });

        Receive<AddFinancialMovementCommand>(cmd =>
        {
            Handler(serviceProvider, cmd);
        });

        Receive<PatchFinancialMovementCommand>(cmd =>
        {
            Handler(serviceProvider, cmd);
        });

        Receive<EditFinancialMovementCommand>(cmd =>
        {
            Handler(serviceProvider, cmd);
        });

        Receive<DeleteFinancialMovementCommand>(cmd =>
        {
            Handler(serviceProvider, cmd);
        });

        Receive<InviteMemberByEmailCommand>(cmd =>
        {
            Handler(serviceProvider, cmd);
        });

        Receive<InviteMemberByUserCommand>(cmd =>
        {
            Handler(serviceProvider, cmd);
        });

        Receive<AnswerInviteCommand>(cmd =>
        {
            Handler(serviceProvider, cmd);
        });

        Receive<CreateCustomCategoryCommand>(cmd =>
        {
            Handler(serviceProvider, cmd);
        });

        Receive<CreateCustomSubCategoryCommand>(cmd =>
        {
            Handler(serviceProvider, cmd);
        });

        Receive<CreateCustomPaymentMethodCommand>(cmd =>
        {
            Handler(serviceProvider, cmd);
        });

        Receive<UpdateAccountDetailsCommand>(cmd =>
        {
            Handler(serviceProvider, cmd);
        });

        Receive<ReorderClassificationCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<SetAccountOpeningBalanceCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<SetAccountStartMonthCommand>(cmd =>
        {
            Handler(serviceProvider, cmd);
        });

        Receive<RestoreFinancialMovementCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<EditPayslipCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<GenerateRecurringMovementsCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<RealizeDueMovementsCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<Andor.Accounts.Application.Import.ImportFinancialMovementsCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<StopRecurringMovementCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<Andor.Accounts.Application.Movements.AddMovementAttachmentCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<Andor.Accounts.Application.Movements.RemoveMovementAttachmentCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<Andor.Accounts.Application.Movements.RealizeMovementByReceiptCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<RevertFinancialMovementEditCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<UpdateCategoryCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<DeleteCategoryCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<UpdateSubCategoryCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<DeleteSubCategoryCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<UpdatePaymentMethodCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<ReassignCardInvoicesCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<SetPaymentMethodActiveCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<SetPaymentMethodPeriodCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<SetCategoryActiveCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<SetCategoryPeriodCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<SetSubCategoryActiveCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<SetSubCategoryPeriodCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<DeletePaymentMethodCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<CancelInviteCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<ResendInviteCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<AcceptInviteOnSignupCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<ChangeMemberRoleCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<RemoveMemberCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<LeaveAccountCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<DeleteAccountCommand>(cmd => Handler(serviceProvider, cmd));
        Receive<RequestUpgradeCommand>(cmd => Handler(serviceProvider, cmd));

    }

    private static void Handler(IServiceProvider serviceProvider, ICommands<AccountId> cmd)
    {
        var childName = $"{nameof(AccountActor)}-{cmd.Id.ToString()}";

        var child = Context.Child(childName);

        if (child.Equals(ActorRefs.Nobody))
        {
            child = Context.ActorOf(Props.Create(
                () => new AccountActor(cmd.Id, serviceProvider)), childName);
        }

        child.Forward(cmd);
    }
}
