using Akka.Actor;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Commands;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Chat.Application;

/// <summary>The outcome of a write: the error (if any) and what to push to the clients.</summary>
public sealed record ChatWriteResult(Domain.ChatError Error, object? Value = null)
{
    public static ChatWriteResult Ok(object? value = null) => new(Domain.ChatError.None, value);

    public static ChatWriteResult Fail(Domain.ChatError error) => new(error);
}

/// <summary>
/// A write to the chat of one account. The work runs inside the account's actor, one at a time, with a fresh scope (its
/// own <see cref="IChatRepository"/>), so a topic is never opened twice for the same movement by concurrent messages.
/// </summary>
public sealed record ChatAccountCommand(
    Guid Id,
    ApplicationUser CurrentUser,
    Func<IChatRepository, Task<ChatWriteResult>> Work,
    CancellationToken CancellationToken) : ICommands<Guid>;

/// <summary>Routes each command to the actor of its account (created on first use).</summary>
public sealed class ChatManagerActor : ReceiveActor
{
    public ChatManagerActor(IServiceProvider serviceProvider)
        => Receive<ChatAccountCommand>(cmd =>
        {
            var name = $"chat-{cmd.Id:N}";
            var child = Context.Child(name);
            if (child.Equals(ActorRefs.Nobody))
            {
                child = Context.ActorOf(Props.Create(() => new ChatAccountActor(serviceProvider)), name);
            }

            child.Forward(cmd);
        });
}

/// <summary>Serializes the writes of one account's chat.</summary>
public sealed class ChatAccountActor : ReceiveActor
{
    public ChatAccountActor(IServiceProvider serviceProvider)
        => ReceiveAsync<ChatAccountCommand>(async cmd =>
        {
            using var scope = serviceProvider.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IChatRepository>();
            try
            {
                Sender.Tell(await cmd.Work(repository));
            }
            catch (Exception ex)
            {
                Sender.Tell(new Status.Failure(ex));
            }
        });
}
