using System.Collections.Concurrent;
using System.Text.Json;
using Akka.Actor;
using Akka.Hosting;
using Andor.Authorizations.Domain;
using Andor.Chat.Contracts;
using Andor.Chat.Domain;
using Andor.Foundation.Contracts.Results;

namespace Andor.Chat.Application;

public interface IChatService
{
    Task<ApplicationResult<ChatMessagesOutput?>> GeneralAsync(Guid accountId, Guid? before, int take, CancellationToken cancellationToken);

    Task<ApplicationResult<ChatMessageOutput?>> PostAsync(Guid accountId, PostMessageInput input, CancellationToken cancellationToken);

    Task<ApplicationResult<List<ChatTopicListItemOutput>?>> TopicsAsync(Guid accountId, string? status, CancellationToken cancellationToken);

    Task<ApplicationResult<ChatTopicOutput?>> TopicAsync(Guid accountId, Guid topicId, CancellationToken cancellationToken);

    Task<ApplicationResult<ChatMessageOutput?>> ReplyAsync(Guid accountId, Guid topicId, PostMessageInput input, CancellationToken cancellationToken);

    Task<ApplicationResult<ChatTopicRefOutput?>> ResolveAsync(Guid accountId, Guid topicId, bool resolve, CancellationToken cancellationToken);

    Task<ApplicationResult<ChatMessageOutput?>> EditAsync(Guid accountId, Guid messageId, string text, CancellationToken cancellationToken);

    Task<ApplicationResult<ChatMessageOutput?>> DeleteAsync(Guid accountId, Guid messageId, CancellationToken cancellationToken);

    Task<ApplicationResult<ChatUnreadOutput?>> ReadAsync(Guid accountId, ReadInput input, CancellationToken cancellationToken);

    Task<ApplicationResult<ChatUnreadOutput?>> UnreadAsync(Guid accountId, CancellationToken cancellationToken);

    Task<ApplicationResult<object?>> PickerAsync(Guid accountId, string? q, CancellationToken cancellationToken);

    /// <summary>Hub: may the caller join the account's group?</summary>
    Task<bool> CanViewAsync(Guid accountId, CancellationToken cancellationToken);
}

/// <summary>30 messages per minute per user (spec chat-conta §1). In memory: per replica.</summary>
public sealed class ChatRateLimiter(TimeProvider clock)
{
    public const int PerMinute = 30;
    private readonly ConcurrentDictionary<Guid, Queue<DateTime>> _sent = new();

    public bool TryTake(Guid userId)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var queue = _sent.GetOrAdd(userId, _ => new Queue<DateTime>());
        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() > TimeSpan.FromMinutes(1))
            {
                queue.Dequeue();
            }

            if (queue.Count >= PerMinute)
            {
                return false;
            }

            queue.Enqueue(now);
            return true;
        }
    }
}

public static class ChatNotificationTypes
{
    /// <summary>"Lucas perguntou sobre um movimento seu" (app + e-mail) to the movement's creator.</summary>
    public const string TopicOpened = "chat.topic_opened";

    /// <summary>A reply in a topic, to its participants (app).</summary>
    public const string TopicReply = "chat.topic_reply";

    /// <summary>"@nome" in a message (app).</summary>
    public const string Mention = "chat.mention";
}

public sealed class ChatService(
    IChatRepository repository,
    IAccountsGateway accounts,
    IChatNotifier notifier,
    ICurrentUserService currentUser,
    ChatRateLimiter rateLimiter,
    TimeProvider clock,
    ActorRegistry registry) : IChatService
{
    private const int MaxPage = 100;
    private readonly IActorRef _manager = registry.Get<ChatManagerActor>();

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<bool> CanViewAsync(Guid accountId, CancellationToken cancellationToken)
        => (await accounts.AccessAsync(accountId, cancellationToken)).CanView;

    public async Task<ApplicationResult<ChatMessagesOutput?>> GeneralAsync(Guid accountId, Guid? before, int take, CancellationToken cancellationToken)
    {
        if (await DeniedAsync<ChatMessagesOutput>(accountId, false, cancellationToken) is { } denied)
        {
            return denied;
        }

        take = Math.Clamp(take, 1, MaxPage);
        var page = await repository.MessagesAsync(accountId, null, before, take + 1, cancellationToken);
        var items = page.Take(take).Reverse().ToList();
        var outputs = await OutputsAsync(accountId, items, cancellationToken);
        return ApplicationResult<ChatMessagesOutput?>.Success(Data: new ChatMessagesOutput(outputs, page.Count > take));
    }

    public async Task<ApplicationResult<ChatMessageOutput?>> PostAsync(Guid accountId, PostMessageInput input, CancellationToken cancellationToken)
    {
        if (await WriteCheckAsync<ChatMessageOutput>(accountId, input.Text, cancellationToken) is { } denied)
        {
            return denied;
        }

        ChatMovementOutput? movement = null;
        if (input.MovementId is { } movementId)
        {
            movement = (await accounts.MovementsAsync(accountId, [movementId], cancellationToken)).GetValueOrDefault(movementId);
            if (movement is null || movement.Deleted)
            {
                return ApplicationResult<ChatMessageOutput?>.Failure([ChatErrors.UnknownMovement()]);
            }
        }

        var user = currentUser.GetCurrentUser();
        var members = await accounts.MembersAsync(accountId, cancellationToken);
        var result = await WriteAsync(accountId, user, async repo =>
        {
            var now = Now;
            if (input.MovementId is not { } linked)
            {
                var plain = ChatMessage.FromUser(accountId, null, user.UserId, input.Text, null, null, now);
                repo.Add(plain);
                NotifyMentions(repo, plain, members, user.UserId);
                await repo.SaveChangesAsync(cancellationToken);
                return ChatWriteResult.Ok((plain, (ChatTopic?)null, false));
            }

            // An open topic about this movement takes the message as a reply; otherwise the message opens one.
            if (await repo.OpenTopicOfMovementAsync(accountId, linked, cancellationToken) is { } open)
            {
                var reply = ChatMessage.FromUser(accountId, open.Id, user.UserId, input.Text, linked, null, now);
                open.Touch(now, reply: true);
                repo.Add(reply);
                await NotifyParticipantsAsync(repo, open, reply, members, user.UserId, cancellationToken);
                NotifyMentions(repo, reply, members, user.UserId);
                await repo.SaveChangesAsync(cancellationToken);
                return ChatWriteResult.Ok((reply, (ChatTopic?)open, false));
            }

            var topic = ChatTopic.Open(accountId, linked, user.UserId, now);
            var opening = ChatMessage.FromUser(accountId, null, user.UserId, input.Text, linked, topic.Id, now);
            repo.Add(topic);
            repo.Add(opening);
            NotifyTopicOpened(repo, topic, opening, movement!, members, user.UserId);
            NotifyMentions(repo, opening, members, user.UserId);
            await repo.SaveChangesAsync(cancellationToken);
            return ChatWriteResult.Ok((opening, (ChatTopic?)topic, true));
        }, cancellationToken);

        if (result.Error != ChatError.None)
        {
            return ApplicationResult<ChatMessageOutput?>.Failure([ChatErrors.Of(result.Error)]);
        }

        var (message, topicOf, opened) = ((ChatMessage, ChatTopic?, bool))result.Value!;
        var output = Output(message, members, movement is null ? [] : new Dictionary<Guid, ChatMovementOutput> { [input.MovementId!.Value] = movement },
            topicOf is not null && opened ? new Dictionary<Guid, ChatTopic> { [topicOf.Id] = topicOf } : []);
        await notifier.MessageCreatedAsync(accountId, output, cancellationToken);
        if (topicOf is not null)
        {
            await notifier.TopicUpdatedAsync(accountId, Ref(topicOf), cancellationToken);
        }

        await notifier.UnreadChangedAsync(accountId, cancellationToken);
        return ApplicationResult<ChatMessageOutput?>.Success(Data: output);
    }

    public async Task<ApplicationResult<List<ChatTopicListItemOutput>?>> TopicsAsync(Guid accountId, string? status, CancellationToken cancellationToken)
    {
        if (await DeniedAsync<List<ChatTopicListItemOutput>>(accountId, false, cancellationToken) is { } denied)
        {
            return denied;
        }

        ChatTopicStatus? filter = status?.ToLowerInvariant() switch
        {
            "open" => ChatTopicStatus.Open,
            "resolved" => ChatTopicStatus.Resolved,
            _ => null,
        };

        var user = currentUser.GetCurrentUser();
        var topics = await repository.TopicsAsync(accountId, filter, cancellationToken);
        var last = await repository.LastMessagesAsync(accountId, topics.Select(t => t.Id).ToList(), cancellationToken);
        var marks = await repository.ReadStatesAsync(user.UserId, accountId, cancellationToken);
        var unread = await repository.UnreadAsync(user.UserId, accountId, marks, cancellationToken);
        var members = await accounts.MembersAsync(accountId, cancellationToken);
        var movements = await accounts.MovementsAsync(accountId, topics.Select(t => t.MovementId).Distinct().ToList(), cancellationToken);

        var items = topics
            .Select(t => new ChatTopicListItemOutput(
                t.Id.ToString(),
                StatusOf(t.Status),
                movements.GetValueOrDefault(t.MovementId),
                last.TryGetValue(t.Id, out var message) ? Preview(message, members) : null,
                t.LastMessageAt,
                unread.GetValueOrDefault(t.Id),
                t.ReplyCount))
            .OrderBy(t => t.Status == "open" ? 0 : 1)
            .ThenByDescending(t => t.LastMessageAt)
            .ToList();
        return ApplicationResult<List<ChatTopicListItemOutput>?>.Success(Data: items);
    }

    public async Task<ApplicationResult<ChatTopicOutput?>> TopicAsync(Guid accountId, Guid topicId, CancellationToken cancellationToken)
    {
        if (await DeniedAsync<ChatTopicOutput>(accountId, false, cancellationToken) is { } denied)
        {
            return denied;
        }

        var topic = await repository.TopicAsync(accountId, topicId, cancellationToken);
        if (topic is null)
        {
            return ApplicationResult<ChatTopicOutput?>.Failure([ChatErrors.Of(ChatError.TopicNotFound)]);
        }

        // The opening message lives in the "Geral"; the topic shows it first.
        var replies = await repository.MessagesAsync(accountId, topicId, null, 500, cancellationToken);
        var opening = await repository.OpeningMessageAsync(accountId, topicId, cancellationToken);
        var all = (opening is null ? replies : replies.Append(opening)).OrderBy(m => m.CreatedAt).ToList();

        var members = await accounts.MembersAsync(accountId, cancellationToken);
        var movements = await accounts.MovementsAsync(accountId, [topic.MovementId], cancellationToken);
        var topics = new Dictionary<Guid, ChatTopic> { [topic.Id] = topic };
        var messages = all.Select(m => Output(m, members, movements, topics)).ToList();

        return ApplicationResult<ChatTopicOutput?>.Success(Data: new ChatTopicOutput(
            topic.Id.ToString(),
            StatusOf(topic.Status),
            topic.MovementId.ToString(),
            Author(topic.CreatedBy, members),
            topic.ResolvedBy is { } by ? Author(by, members) : null,
            topic.ResolvedAt,
            movements.GetValueOrDefault(topic.MovementId),
            messages));
    }

    public async Task<ApplicationResult<ChatMessageOutput?>> ReplyAsync(Guid accountId, Guid topicId, PostMessageInput input,
        CancellationToken cancellationToken)
    {
        if (await WriteCheckAsync<ChatMessageOutput>(accountId, input.Text, cancellationToken) is { } denied)
        {
            return denied;
        }

        var user = currentUser.GetCurrentUser();
        var members = await accounts.MembersAsync(accountId, cancellationToken);
        var result = await WriteAsync(accountId, user, async repo =>
        {
            var topic = await repo.TopicAsync(accountId, topicId, cancellationToken);
            if (topic is null)
            {
                return ChatWriteResult.Fail(ChatError.TopicNotFound);
            }

            var now = Now;
            var reopened = false;
            if (topic.Status == ChatTopicStatus.Resolved)
            {
                // writing in a resolved topic reopens it
                topic.Reopen(now);
                repo.Add(SystemLine(accountId, topic, "reopened", user.UserId, members, now));
                reopened = true;
            }

            var reply = ChatMessage.FromUser(accountId, topic.Id, user.UserId, input.Text, topic.MovementId, null, now.AddTicks(reopened ? 1 : 0));
            topic.Touch(now, reply: true);
            repo.Add(reply);
            await NotifyParticipantsAsync(repo, topic, reply, members, user.UserId, cancellationToken);
            NotifyMentions(repo, reply, members, user.UserId);
            await repo.SaveChangesAsync(cancellationToken);
            return ChatWriteResult.Ok((reply, topic));
        }, cancellationToken);

        if (result.Error != ChatError.None)
        {
            return ApplicationResult<ChatMessageOutput?>.Failure([ChatErrors.Of(result.Error)]);
        }

        var (message, topicOf) = ((ChatMessage, ChatTopic))result.Value!;
        var output = Output(message, members, new Dictionary<Guid, ChatMovementOutput>(), new Dictionary<Guid, ChatTopic>());
        await notifier.MessageCreatedAsync(accountId, output, cancellationToken);
        await notifier.TopicUpdatedAsync(accountId, Ref(topicOf), cancellationToken);
        await notifier.UnreadChangedAsync(accountId, cancellationToken);
        return ApplicationResult<ChatMessageOutput?>.Success(Data: output);
    }

    public async Task<ApplicationResult<ChatTopicRefOutput?>> ResolveAsync(Guid accountId, Guid topicId, bool resolve,
        CancellationToken cancellationToken)
    {
        if (await DeniedAsync<ChatTopicRefOutput>(accountId, true, cancellationToken) is { } denied)
        {
            return denied;
        }

        var user = currentUser.GetCurrentUser();
        var members = await accounts.MembersAsync(accountId, cancellationToken);
        var result = await WriteAsync(accountId, user, async repo =>
        {
            var topic = await repo.TopicAsync(accountId, topicId, cancellationToken);
            if (topic is null)
            {
                return ChatWriteResult.Fail(ChatError.TopicNotFound);
            }

            var now = Now;
            var error = resolve ? topic.Resolve(user.UserId, now) : topic.Reopen(now);
            if (error != ChatError.None)
            {
                return ChatWriteResult.Fail(error);
            }

            var line = SystemLine(accountId, topic, resolve ? "resolved" : "reopened", user.UserId, members, now);
            repo.Add(line);
            await repo.SaveChangesAsync(cancellationToken);
            return ChatWriteResult.Ok((topic, line));
        }, cancellationToken);

        if (result.Error != ChatError.None)
        {
            return ApplicationResult<ChatTopicRefOutput?>.Failure([ChatErrors.Of(result.Error)]);
        }

        var (changed, systemLine) = ((ChatTopic, ChatMessage))result.Value!;
        await notifier.MessageCreatedAsync(accountId, Output(systemLine, members, new Dictionary<Guid, ChatMovementOutput>(), new Dictionary<Guid, ChatTopic>()), cancellationToken);
        await notifier.TopicUpdatedAsync(accountId, Ref(changed), cancellationToken);
        return ApplicationResult<ChatTopicRefOutput?>.Success(Data: Ref(changed));
    }

    public Task<ApplicationResult<ChatMessageOutput?>> EditAsync(Guid accountId, Guid messageId, string text, CancellationToken cancellationToken)
        => ChangeAsync(accountId, messageId, (message, userId, now) => message.Edit(userId, text, now), false, cancellationToken);

    public Task<ApplicationResult<ChatMessageOutput?>> DeleteAsync(Guid accountId, Guid messageId, CancellationToken cancellationToken)
        => ChangeAsync(accountId, messageId, (message, userId, now) => message.Delete(userId, now), true, cancellationToken);

    public async Task<ApplicationResult<ChatUnreadOutput?>> ReadAsync(Guid accountId, ReadInput input, CancellationToken cancellationToken)
    {
        if (await DeniedAsync<ChatUnreadOutput>(accountId, false, cancellationToken) is { } denied)
        {
            return denied;
        }

        var user = currentUser.GetCurrentUser();
        var message = await repository.MessageAsync(accountId, input.LastReadMessageId, cancellationToken);
        // a message of another topic (or of the general chat, when none is given) cannot move this marker
        if (message is null || message.TopicId != input.TopicId)
        {
            return ApplicationResult<ChatUnreadOutput?>.Failure([ChatErrors.Of(ChatError.MessageNotFound)]);
        }

        var state = await repository.ReadStateAsync(user.UserId, accountId, input.TopicId, cancellationToken);
        if (state is null)
        {
            state = ChatReadState.New(user.UserId, accountId, input.TopicId);
            repository.Add(state);
        }

        state.Read(message.Id, message.CreatedAt);
        await repository.SaveChangesAsync(cancellationToken);
        return await UnreadForAsync(user.UserId, accountId, cancellationToken);
    }

    public async Task<ApplicationResult<ChatUnreadOutput?>> UnreadAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (await DeniedAsync<ChatUnreadOutput>(accountId, false, cancellationToken) is { } denied)
        {
            return denied;
        }

        return await UnreadForAsync(currentUser.GetCurrentUser().UserId, accountId, cancellationToken);
    }

    public async Task<ApplicationResult<object?>> PickerAsync(Guid accountId, string? q, CancellationToken cancellationToken)
    {
        if (await DeniedAsync<object>(accountId, false, cancellationToken) is { } denied)
        {
            return denied;
        }

        var picker = await accounts.PickerAsync(accountId, q, 60, cancellationToken);
        return ApplicationResult<object?>.Success(Data: picker ?? JsonDocument.Parse("[]").RootElement);
    }

    private async Task<ApplicationResult<ChatUnreadOutput?>> UnreadForAsync(Guid userId, Guid accountId, CancellationToken cancellationToken)
    {
        var marks = await repository.ReadStatesAsync(userId, accountId, cancellationToken);
        var unread = await repository.UnreadAsync(userId, accountId, marks, cancellationToken);
        var general = unread.GetValueOrDefault(Guid.Empty);
        var topics = unread.Where(kv => kv.Key != Guid.Empty).Sum(kv => kv.Value);
        return ApplicationResult<ChatUnreadOutput?>.Success(Data: new ChatUnreadOutput(general, topics, general + topics));
    }

    private async Task<ApplicationResult<ChatMessageOutput?>> ChangeAsync(Guid accountId, Guid messageId,
        Func<ChatMessage, Guid, DateTime, ChatError> change, bool deleted, CancellationToken cancellationToken)
    {
        if (await DeniedAsync<ChatMessageOutput>(accountId, true, cancellationToken) is { } denied)
        {
            return denied;
        }

        var user = currentUser.GetCurrentUser();
        var result = await WriteAsync(accountId, user, async repo =>
        {
            var message = await repo.MessageAsync(accountId, messageId, cancellationToken);
            if (message is null)
            {
                return ChatWriteResult.Fail(ChatError.MessageNotFound);
            }

            var error = change(message, user.UserId, Now);
            if (error != ChatError.None)
            {
                return ChatWriteResult.Fail(error);
            }

            await repo.SaveChangesAsync(cancellationToken);
            return ChatWriteResult.Ok(message);
        }, cancellationToken);

        if (result.Error != ChatError.None)
        {
            return ApplicationResult<ChatMessageOutput?>.Failure([ChatErrors.Of(result.Error)]);
        }

        var changed = (ChatMessage)result.Value!;
        var outputs = await OutputsAsync(accountId, [changed], cancellationToken);
        if (deleted)
        {
            await notifier.MessageDeletedAsync(accountId, changed.Id, changed.TopicId, cancellationToken);
        }
        else
        {
            await notifier.MessageUpdatedAsync(accountId, outputs[0], cancellationToken);
        }

        return ApplicationResult<ChatMessageOutput?>.Success(Data: outputs[0]);
    }

    private async Task<ApplicationResult<T?>?> DeniedAsync<T>(Guid accountId, bool write, CancellationToken cancellationToken) where T : class
    {
        var access = await accounts.AccessAsync(accountId, cancellationToken);
        return access.CanView && (!write || access.CanWrite) ? null : ApplicationResult<T?>.Failure([ChatErrors.NoAccess()]);
    }

    private async Task<ApplicationResult<T?>?> WriteCheckAsync<T>(Guid accountId, string? text, CancellationToken cancellationToken) where T : class
    {
        if (await DeniedAsync<T>(accountId, true, cancellationToken) is { } denied)
        {
            return denied;
        }

        var invalid = ChatMessage.Validate(text);
        if (invalid != ChatError.None)
        {
            return ApplicationResult<T?>.Failure([ChatErrors.Of(invalid)]);
        }

        return rateLimiter.TryTake(currentUser.GetCurrentUser().UserId) ? null : ApplicationResult<T?>.Failure([ChatErrors.TooManyMessages()]);
    }

    private async Task<ChatWriteResult> WriteAsync(Guid accountId, ApplicationUser user, Func<IChatRepository, Task<ChatWriteResult>> work,
        CancellationToken cancellationToken)
        => await _manager.Ask<ChatWriteResult>(new ChatAccountCommand(accountId, user, work, cancellationToken), TimeSpan.FromSeconds(30),
            cancellationToken);

    private static ChatMessage SystemLine(Guid accountId, ChatTopic topic, string action, Guid userId, IReadOnlyList<ChatMember> members, DateTime now)
    {
        var payload = new ChatSystemPayload(action, userId, null, null, []);
        var name = members.FirstOrDefault(m => m.UserId == userId)?.Name;
        return ChatMessage.FromSystem(accountId, topic.Id, ChatSystemTexts.Describe(payload, name), topic.MovementId, payload.Serialize(), now);
    }

    private static void NotifyTopicOpened(IChatRepository repo, ChatTopic topic, ChatMessage opening, ChatMovementOutput movement,
        IReadOnlyList<ChatMember> members, Guid authorId)
    {
        if (!Guid.TryParse(movement.CreatedByUserId, out var creator) || creator == authorId || members.All(m => m.UserId != creator))
        {
            return;
        }

        repo.Notify(creator, ChatNotificationTypes.TopicOpened, Values(opening, members, authorId, movement.Name, topic.Id),
            $"chat-topic:{topic.Id:N}", ["in_app", "email"]);
    }

    private static async Task NotifyParticipantsAsync(IChatRepository repo, ChatTopic topic, ChatMessage reply, IReadOnlyList<ChatMember> members,
        Guid authorId, CancellationToken cancellationToken)
    {
        var participants = await repo.TopicParticipantsAsync(topic.Id, cancellationToken);
        foreach (var userId in participants.Append(topic.CreatedBy).Distinct().Where(id => id != authorId && members.Any(m => m.UserId == id)))
        {
            repo.Notify(userId, ChatNotificationTypes.TopicReply, Values(reply, members, authorId, null, topic.Id),
                $"chat-reply:{reply.Id:N}:{userId:N}", ["in_app"]);
        }
    }

    private static void NotifyMentions(IChatRepository repo, ChatMessage message, IReadOnlyList<ChatMember> members, Guid authorId)
    {
        foreach (var userId in ChatMentions.Find(message.Text, members).Where(id => id != authorId))
        {
            repo.Notify(userId, ChatNotificationTypes.Mention, Values(message, members, authorId, null, message.TopicId ?? message.OpenedTopicId),
                $"chat-mention:{message.Id:N}:{userId:N}", ["in_app"]);
        }
    }

    /// <summary>Notice values: no message text (free text does not leave the chat, spec §1 privacy).</summary>
    private static Dictionary<string, string> Values(ChatMessage message, IReadOnlyList<ChatMember> members, Guid authorId, string? movementName,
        Guid? topicId)
        => new()
        {
            ["<author>"] = members.FirstOrDefault(m => m.UserId == authorId)?.Name ?? string.Empty,
            ["<movement>"] = movementName ?? string.Empty,
            ["<account>"] = message.AccountId.ToString(),
            ["<link>"] = topicId is { } id ? $"/chat?topic={id}" : "/chat",
        };

    private async Task<List<ChatMessageOutput>> OutputsAsync(Guid accountId, IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken)
    {
        if (messages.Count == 0)
        {
            return [];
        }

        var members = await accounts.MembersAsync(accountId, cancellationToken);
        var movementIds = messages.Where(m => m.MovementId is not null && m.Kind == ChatMessageKind.User)
            .Select(m => m.MovementId!.Value).Distinct().ToList();
        var movements = movementIds.Count == 0
            ? new Dictionary<Guid, ChatMovementOutput>()
            : await accounts.MovementsAsync(accountId, movementIds, cancellationToken);
        var topics = new Dictionary<Guid, ChatTopic>();
        foreach (var topicId in messages.Where(m => m.OpenedTopicId is not null).Select(m => m.OpenedTopicId!.Value).Distinct())
        {
            if (await repository.TopicAsync(accountId, topicId, cancellationToken) is { } topic)
            {
                topics[topicId] = topic;
            }
        }

        return messages.Select(m => Output(m, members, movements, topics)).ToList();
    }

    internal static ChatMessageOutput Output(ChatMessage message, IReadOnlyList<ChatMember> members,
        IReadOnlyDictionary<Guid, ChatMovementOutput> movements, IReadOnlyDictionary<Guid, ChatTopic> topics)
    {
        ChatSystemOutput? system = null;
        if (message.Kind == ChatMessageKind.System && ChatSystemPayload.Parse(message.SystemPayload) is { } payload)
        {
            system = new ChatSystemOutput(payload.Action, payload.EditorUserId is { } editor ? Author(editor, members) : null,
                payload.MovementName, payload.Changes);
        }

        var deleted = message.DeletedAt is not null;
        return new ChatMessageOutput(
            message.Id.ToString(),
            message.TopicId?.ToString(),
            message.Kind == ChatMessageKind.System ? "system" : "user",
            message.AuthorUserId is { } author ? Author(author, members) : null,
            deleted ? string.Empty : message.Text,
            message.CreatedAt,
            message.EditedAt,
            deleted,
            // the card goes with the "Geral" messages; replies inside a topic do not repeat it
            message.TopicId is null && message.MovementId is { } movementId ? movements.GetValueOrDefault(movementId) : null,
            message.OpenedTopicId is { } opened && topics.TryGetValue(opened, out var topic) ? Ref(topic) : null,
            system);
    }

    internal static ChatAuthorOutput Author(Guid userId, IReadOnlyList<ChatMember> members)
        => members.FirstOrDefault(m => m.UserId == userId) is { } member
            ? new ChatAuthorOutput(userId.ToString(), member.Name, member.Initials)
            : new ChatAuthorOutput(userId.ToString(), string.Empty, "?");

    internal static ChatTopicRefOutput Ref(ChatTopic topic) => new(topic.Id.ToString(), StatusOf(topic.Status), topic.ReplyCount);

    internal static string StatusOf(ChatTopicStatus status) => status == ChatTopicStatus.Resolved ? "resolved" : "open";

    private static string Preview(ChatMessage message, IReadOnlyList<ChatMember> members)
    {
        if (message.DeletedAt is not null)
        {
            return string.Empty;
        }

        var text = message.Text.Length > 80 ? message.Text[..80] + "…" : message.Text;
        if (message.Kind == ChatMessageKind.System)
        {
            return text;
        }

        var name = members.FirstOrDefault(m => m.UserId == message.AuthorUserId)?.Name;
        var first = string.IsNullOrWhiteSpace(name) ? null : name.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        return first is null ? text : $"{first}: {text}";
    }
}
