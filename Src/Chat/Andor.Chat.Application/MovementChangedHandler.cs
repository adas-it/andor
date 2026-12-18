using System.Text.Json;
using Akka.Actor;
using Akka.Hosting;
using Andor.Authorizations.Domain;
using Andor.Chat.Contracts;
using Andor.Chat.Domain;

namespace Andor.Chat.Application;

/// <summary>
/// A movement changed by someone, as the chat talks about it. <c>Id</c> is the account, <c>UserId</c> the editor.
/// </summary>
public sealed record MovementChangedByOtherMessage
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public Guid MovementId { get; init; }
    public string MovementName { get; init; } = string.Empty;
    public Guid CreatorUserId { get; init; }
    public string Action { get; init; } = "edited";
    public List<ChatChangeOutput> Changes { get; init; } = [];
    public DateTime? OccurredOn { get; init; }
}

/// <summary>
/// Reads Accounts' movement events (Accounts topic, subject = event name): the chat talks about a movement edited,
/// deleted or reverted by a person, and only about some of its fields.
/// </summary>
public static class MovementEventReader
{
    private const string Edited = "AccountFinancialMovementEditedDomainEvent";
    private const string Removed = "AccountFinancialMovementRemovedDomainEvent";

    // MovementEventAction of Accounts
    private const int EditedAction = 2;
    private const int DeletedAction = 6;
    private const int RevertedAction = 8;

    private static readonly HashSet<string> ChatFields =
        new(StringComparer.OrdinalIgnoreCase) { "category", "subCategory", "value", "date", "paymentMethod", "lines" };

    private sealed record Body(Guid Id, Guid UserId, Guid FinancialMovementId, string? MovementName, Guid CreatorUserId,
        bool DirectChange, History? MovementHistory);

    private sealed record History(int Action, List<ChatChangeOutput>? Diffs);

    public static bool Reads(string subject) => subject is Edited or Removed;

    /// <summary>Null when the chat has nothing to say about it.</summary>
    public static MovementChangedByOtherMessage? Read(string body)
    {
        var message = JsonSerializer.Deserialize<Body>(body);
        if (message is not { DirectChange: true, MovementHistory: { } history } || message.CreatorUserId == Guid.Empty)
        {
            return null;
        }

        var action = history.Action switch
        {
            EditedAction => "edited",
            DeletedAction => "deleted",
            RevertedAction => "reverted",
            _ => null,
        };

        return action is null
            ? null
            : new MovementChangedByOtherMessage
            {
                Id = message.Id,
                UserId = message.UserId,
                MovementId = message.FinancialMovementId,
                MovementName = message.MovementName ?? string.Empty,
                CreatorUserId = message.CreatorUserId,
                Action = action,
                Changes = action == "deleted" ? [] : (history.Diffs ?? []).Where(d => ChatFields.Contains(d.Field)).ToList(),
            };
    }
}

public interface IMovementChangedHandler
{
    Task HandleAsync(MovementChangedByOtherMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// Writes the system line in the "Geral" ("Ana alterou a categoria de 'Jantar': Alimentação → Lazer"). Changes of the
/// same movement by the same editor within 5 minutes fold into one line (it is updated, not duplicated).
/// Real-time SignalR push is handled asynchronously by <see cref="ChatRealtimeHandler"/> consuming the Outbox event.
/// </summary>
public sealed class MovementChangedHandler(TimeProvider clock, ActorRegistry registry) : IMovementChangedHandler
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

        await _manager.Ask<ChatWriteResult>(new ChatAccountCommand(message.Id, System, async repo =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var recent = await repo.RecentSystemMessageAsync(message.Id, message.MovementId, message.UserId, now - GroupWindow, cancellationToken);
            if (recent is not null && ChatSystemPayload.Parse(recent.SystemPayload) is { } previous && previous.Action != "deleted")
            {
                var merged = previous.Merge(incoming);
                recent.MergeSystem(ChatSystemTexts.Describe(merged, null), merged.Serialize(), now);
                // Names are resolved by the screens from the payload (the consumer has no caller token to read the members).
                var updatedOutput = ChatService.Output(recent, [], new Dictionary<Guid, ChatMovementOutput>(), new Dictionary<Guid, ChatTopic>());
                repo.Publish(new ChatMessageUpdatedEvent(message.Id, updatedOutput));
                await repo.SaveChangesAsync(cancellationToken);
                return ChatWriteResult.Ok((recent, false));
            }

            var line = ChatMessage.FromSystem(message.Id, null, ChatSystemTexts.Describe(incoming, null), message.MovementId, incoming.Serialize(), now);
            repo.Add(line);
            var createdOutput = ChatService.Output(line, [], new Dictionary<Guid, ChatMovementOutput>(), new Dictionary<Guid, ChatTopic>());
            repo.Publish(new ChatMessagePostedEvent(
                message.Id, createdOutput, null, false, null, string.Empty, null, null, [], [], NotifyUnread: true));
            await repo.SaveChangesAsync(cancellationToken);
            return ChatWriteResult.Ok((line, true));
        }, cancellationToken), TimeSpan.FromSeconds(30), cancellationToken);
    }
}
