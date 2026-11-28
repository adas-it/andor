using Akka.Actor;
using Andor.Communications.Application.Commands;

namespace Andor.Communications.Application.Actors;

public class NotificationTypeManagerActor : ReceiveActor
{
    public NotificationTypeManagerActor(IServiceProvider serviceProvider)
    {
        Receive<INotificationTypeCommand>(cmd =>
        {
            var childName = $"{nameof(NotificationTypeActor)}-{cmd.Id}";

            var child = Context.Child(childName);

            if (child.Equals(ActorRefs.Nobody))
            {
                child = Context.ActorOf(Props.Create(
                    () => new NotificationTypeActor(cmd.Id, serviceProvider)), childName);
            }

            child.Forward(cmd);
        });
    }
}
