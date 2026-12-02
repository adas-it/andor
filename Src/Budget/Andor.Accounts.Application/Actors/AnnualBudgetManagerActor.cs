using Akka.Actor;
using Andor.Accounts.Application.Commands.Contracts;

namespace Andor.Accounts.Application.Actors;

/// <summary>Routes each budget command to the actor of its (account, year): saves of the same year run one at a time.</summary>
public class AnnualBudgetManagerActor : ReceiveActor
{
    public AnnualBudgetManagerActor(IServiceProvider serviceProvider)
    {
        Receive<SaveAnnualBudgetCommand>(cmd =>
        {
            var childName = $"{nameof(AnnualBudgetActor)}-{cmd.AccountId}-{cmd.Year}";

            var child = Context.Child(childName);

            if (child.Equals(ActorRefs.Nobody))
            {
                child = Context.ActorOf(Props.Create(
                    () => new AnnualBudgetActor(cmd.AccountId, cmd.Year, serviceProvider)), childName);
            }

            child.Forward(cmd);
        });
    }
}
