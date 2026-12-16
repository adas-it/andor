using Akka.Actor;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Domain.Accounts.ValueObjects;

namespace Andor.Accounts.Application.Actors;

/// <summary>Routes each budget-area command to the actor of its account: the saves of one account run one at a time.</summary>
public class BudgetAreasManagerActor : ReceiveActor
{
    public BudgetAreasManagerActor(IServiceProvider serviceProvider)
    {
        Receive<SaveBudgetAreasCommand>(cmd => Child(cmd.AccountId, serviceProvider).Forward(cmd));
        Receive<ResetBudgetAreasCommand>(cmd => Child(cmd.AccountId, serviceProvider).Forward(cmd));
    }

    private static IActorRef Child(AccountId accountId, IServiceProvider serviceProvider)
    {
        var childName = $"{nameof(BudgetAreasActor)}-{accountId}";
        var child = Context.Child(childName);
        return child.Equals(ActorRefs.Nobody)
            ? Context.ActorOf(Props.Create(() => new BudgetAreasActor(accountId, serviceProvider)), childName)
            : child;
    }
}
