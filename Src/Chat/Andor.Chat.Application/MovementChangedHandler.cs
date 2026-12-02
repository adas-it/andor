using Akka.Actor;
using Akka.Hosting;
using Andor.Authorizations.Domain;
using Andor.Chat.Contracts;
using Andor.Chat.Domain;

namespace Andor.Chat.Application;

/// <summary>
/// Body of Accounts' <c>AccountMovementChangedByOtherDomainEvent</c> (Accounts topic, subject = event name). <c>Id</c> is
/// the account, <c>UserId</c> the editor. Accounts only raises it when the editor is not the creator.
/// </summary>
public sealed record MovementChangedByOtherMessage
{
    public const string Subject = "AccountMovementChangedByOtherDomainEvent";

    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public Guid MovementId { get; init; }
    public string MovementName { get; init; } = string.Empty;
    public Guid CreatorUserId { get; init; }
    public string Action { get; init; } = "edited";
    public List<ChatChangeOutput> Changes { get; init; } = [];
    public DateTime? OccurredOn { get; init; }
}

public interface IMovementChangedHandler
{
    Task HandleAsync(MovementChangedByOtherMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// Writes the system line in the "Geral" ("Ana alterou a categoria de 'Jantar': Alimentação → Lazer"). Changes of the
/// same movement by the same editor within 5 minutes fold into one line (it is updated, not duplicated).
/// </summary>
public sealed class MovementChangedHandler(IChatNotifier notifier, TimeProvider clock, ActorRegistry registry) : IMovementChangedHandler
{
    public static readonly TimeSpan GroupWindow = TimeSpan.FromMinutes(5);
    private static readonly ApplicationUser System = new(Guid.Empty, "system", true, string.Empty);
    private readonly IActorRef _manager = registry.Get<ChatManagerActor>();

    public async Task HandleAsync(MovementChangedByOtherMessage message, CancellationToken cancellationToken)
    {
        if (message.UserId == message.CreatorUserId || message.Id == Guid.Empty)
        {
            return;
        }

        var incoming = new ChatSystemPayload(message.Action, message.UserId, message.CreatorUserId, message.MovementName, message.Changes);
        if (incoming.Action != "deleted" && incoming.Changes.Count == 0)
        {
            return;
        }

        var result = await _manager.Ask<ChatWriteResult>(new ChatAccountCommand(message.Id, System, async repo =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var recent = await repo.RecentSystemMessageAsync(message.Id, message.MovementId, message.UserId, now - GroupWindow, cancellationToken);
            if (recent is not null && ChatSystemPayload.Parse(recent.SystemPayload) is { } previous && previous.Action != "deleted")
            {
                var merged = previous.Merge(incoming);
                recent.MergeSystem(ChatSystemTexts.Describe(merged, null), merged.Serialize(), now);
                await repo.SaveChangesAsync(cancellationToken);
                return ChatWriteResult.Ok((recent, false));
            }

            var line = ChatMessage.FromSystem(message.Id, null, ChatSystemTexts.Describe(incoming, null), message.MovementId, incoming.Serialize(), now);
            repo.Add(line);
            await repo.SaveChangesAsync(cancellationToken);
            return ChatWriteResult.Ok((line, true));
        }, cancellationToken), TimeSpan.FromSeconds(30), cancellationToken);

        if (result.Value is not (ChatMessage saved, bool created))
        {
            return;
        }

        // Names are resolved by the screens from the payload (the consumer has no caller token to read the members).
        var output = ChatService.Output(saved, [], new Dictionary<Guid, ChatMovementOutput>(), new Dictionary<Guid, ChatTopic>());
        if (created)
        {
            await notifier.MessageCreatedAsync(message.Id, output, cancellationToken);
            await notifier.UnreadChangedAsync(message.Id, cancellationToken);
        }
        else
        {
            await notifier.MessageUpdatedAsync(message.Id, output, cancellationToken);
        }
    }
}
