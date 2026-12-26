using Andor.Accounts.Application.Budgets;
using Andor.Accounts.Application.Dashboard;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Assistant;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Permissions;
using Andor.Foundation.Contracts.Results;
using System.Text.Json;
using Andor.Accounts.Domain.Ai;
using Andor.Accounts.Domain.FinancialMovements;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.Application.Ai.Assistant;

public interface IAssistantService
{
    AssistantStatusOutput Status();

    /// <summary><paramref name="content"/>: what is in <c>input.Attachment</c>, when the app sent it to be read. It is not kept.</summary>
    Task<ApplicationResult<AssistantReplyOutput?>> AskAsync(AccountId accountId, AssistantAskInput input, byte[]? content,
        CancellationToken cancellationToken);

    /// <summary>The caller's newest sessions in the account.</summary>
    Task<IReadOnlyList<AssistantSessionSummaryOutput>> SessionsAsync(AccountId accountId, CancellationToken cancellationToken);

    /// <summary>One of the caller's sessions; null when it does not exist, expired or is someone else's.</summary>
    Task<AssistantSessionOutput?> SessionAsync(AccountId accountId, Guid sessionId, CancellationToken cancellationToken);

    /// <summary>False when the session does not exist, expired or is someone else's.</summary>
    Task<bool> DeleteSessionAsync(AccountId accountId, Guid sessionId, CancellationToken cancellationToken);
}

/// <summary>
/// Larito's chat: a gate sorts the question, an off-topic one gets a fixed answer, the others go to the model with
/// the tools of this account. The conversation is a session kept for the user (<see cref="AssistantSession"/>): the
/// client sends the question and the session id, never the history.
/// </summary>
public sealed class AssistantService(
    IAssistantModel model,
    IOptions<AssistantOptions> options,
    IDashboardService dashboard,
    IAccountFinancialMovementsQueriesService movements,
    IBudgetVsActualService budget,
    IMemberPermissions permissions,
    IAccountSubCategoriesQueriesService subCategories,
    ICurrentUserService currentUser,
    IAssistantSessionRepository sessions,
    TimeProvider clock) : IAssistantService
{
    public const string Ok = "ok";
    public const string OffTopic = "off_topic";
    public const string Unavailable = "unavailable";
    public const string NotConfigured = "not_configured";

    /// <summary>Starts the app's note about the file waiting in the chat (the system prompt explains it).</summary>
    public const string PendingFileMarker = "[file waiting to be attached]";

    private const int MaxFileIdLength = 64;
    private const int MaxFileNameLength = 200;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly AssistantOptions _options = options.Value;

    public AssistantStatusOutput Status() => new(model.IsConfigured);

    public async Task<ApplicationResult<AssistantReplyOutput?>> AskAsync(AccountId accountId, AssistantAskInput input, byte[]? content,
        CancellationToken cancellationToken)
    {
        var question = input.Text?.Trim();
        if (string.IsNullOrEmpty(question) || question.Length > _options.MaxMessageLength)
        {
            return ApplicationResult<AssistantReplyOutput?>.Failure([new ErrorModel(ApplicationErrorCode.New(12230),
                $"Send the question (up to {_options.MaxMessageLength} characters).")]);
        }

        var file = input.Attachment;
        if (file is not null && !IsValid(file))
        {
            return ApplicationResult<AssistantReplyOutput?>.Failure([AccountErrors.AttachmentInvalid()]);
        }

        var userId = currentUser.GetCurrentUser().UserId;
        var utcNow = clock.GetUtcNow().UtcDateTime;
        AssistantSession? session = null;
        var stored = new List<AssistantMessageOutput>();
        if (input.SessionId is { } sessionId)
        {
            session = await sessions.GetAsync(accountId.Value, userId, sessionId, utcNow, cancellationToken);
            if (session is null)
            {
                return ApplicationResult<AssistantReplyOutput?>.Failure([AccountErrors.AssistantSessionNotFound()]);
            }

            stored = MessagesOf(session);
        }

        // only the models see the note about the file: the session keeps what the person wrote
        var asked = file is null ? question : question + PendingFileNote(file);
        var turns = TurnsOf(stored, asked);

        if (!model.IsConfigured)
        {
            return Reply(NotConfigured);
        }

        var previous = turns.Count > 1 && !turns[^2].FromUser ? turns[^2].Text : null;
        // a gate that fails lets the question through: the main prompt keeps the same scope
        if (await model.ClassifyAsync(previous, asked, cancellationToken) == AssistantScope.OffTopic)
        {
            return Reply(OffTopic);
        }

        var canEdit = await permissions.HasAsync(accountId.Value, userId, AccountPermissions.Transactions.Edit, cancellationToken);
        var tools = new AccountAssistantToolbox(accountId, userId, dashboard, movements, budget, permissions,
            canEdit ? new AssistantEdits(subCategories, file, utcNow) : null);
        var answer = await model.AnswerAsync(DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), turns, tools,
            ReadableFile(file, content), cancellationToken);
        return answer.Status switch
        {
            AssistantModelStatus.Ok when !string.IsNullOrWhiteSpace(answer.Text)
                => Reply(Ok, answer.Text.Trim(), tools.Proposals.Count > 0 ? tools.Proposals : null,
                    await SaveAsync(accountId, userId, session, question, answer.Text.Trim(), utcNow, cancellationToken),
                    tools.AttachmentProposal),
            AssistantModelStatus.NotConfigured => Reply(NotConfigured),
            _ => Reply(Unavailable),
        };
    }

    private static ApplicationResult<AssistantReplyOutput?> Reply(string status, string? text = null,
        IReadOnlyList<AssistantChangeOutput>? changes = null, Guid? sessionId = null, AssistantAttachmentProposalOutput? attachment = null)
        => ApplicationResult<AssistantReplyOutput?>.Success()
            .SetData(new AssistantReplyOutput(status, text, changes, sessionId, attachment));

    private static bool IsValid(AssistantAttachmentInput file)
        => !string.IsNullOrWhiteSpace(file.FileId) && file.FileId.Length <= MaxFileIdLength && !string.IsNullOrWhiteSpace(file.FileName) &&
           FinancialMovementAttachment.Accepts(file.ContentType, file.SizeBytes);

    /// <summary>
    /// What the model knows of the waiting file. The name is JSON (line breaks and quotes escaped), so it cannot pass for
    /// another part of the message; the prompt says it is data.
    /// </summary>
    private static string PendingFileNote(AssistantAttachmentInput file)
        => "\n\n" + PendingFileMarker + " " +
           JsonSerializer.Serialize(new { name = Cut(file.FileName!, MaxFileNameLength), type = file.ContentType, bytes = file.SizeBytes }, Json);

    /// <summary>
    /// The file for the model to read; null when it cannot (HEIC, a PDF with too many pages): the answer then goes by the
    /// name of the file.
    /// </summary>
    private static DocumentFile? ReadableFile(AssistantAttachmentInput? file, byte[]? content)
        => file is not null && content is { Length: > 0 } && AiDraftService.AllowedContentTypes.Contains(file.ContentType!) &&
           AiDraftService.CountPdfPages(content) <= AiDraftService.MaxPages
            ? new DocumentFile(content, file.ContentType!, file.FileName!)
            : null;

    public async Task<IReadOnlyList<AssistantSessionSummaryOutput>> SessionsAsync(AccountId accountId, CancellationToken cancellationToken)
    {
        var list = await sessions.ListAsync(accountId.Value, currentUser.GetCurrentUser().UserId, clock.GetUtcNow().UtcDateTime,
            cancellationToken);
        return [.. list.Select(x => new AssistantSessionSummaryOutput(x.Id, x.Title, x.UpdatedAt))];
    }

    public async Task<AssistantSessionOutput?> SessionAsync(AccountId accountId, Guid sessionId, CancellationToken cancellationToken)
    {
        var session = await sessions.GetAsync(accountId.Value, currentUser.GetCurrentUser().UserId, sessionId,
            clock.GetUtcNow().UtcDateTime, cancellationToken);
        return session is null ? null : new AssistantSessionOutput(session.Id, session.Title, session.UpdatedAt, MessagesOf(session));
    }

    public async Task<bool> DeleteSessionAsync(AccountId accountId, Guid sessionId, CancellationToken cancellationToken)
        => await sessions.DeleteAsync(accountId.Value, currentUser.GetCurrentUser().UserId, sessionId, cancellationToken);

    /// <summary>
    /// Only a good answer is saved: the question and the reply join the session (a new one when none was given). A new
    /// session pushes the oldest ones out, so the user never has more than <see cref="AssistantSession.MaxPerUser"/>
    /// (two first questions at the same instant can leave one more until the cleanup job runs). Null when the exchange
    /// could not be saved.
    /// </summary>
    private async Task<Guid?> SaveAsync(AccountId accountId, Guid userId, AssistantSession? session, string question, string reply,
        DateTime questionAt, CancellationToken cancellationToken)
    {
        // the session is stamped with the time it is saved, not the time of the question
        var utcNow = clock.GetUtcNow().UtcDateTime > questionAt ? clock.GetUtcNow().UtcDateTime : questionAt;
        // the model took seconds: the session is read again before the exchange joins it, so one saved meanwhile (another
        // tab) is kept; a change between that read and the save is a conflict, and the exchange is added again
        for (var attempt = 0; attempt < 3; attempt++)
        {
            // a session deleted or trimmed meanwhile: the answer is not lost, it starts a new one
            var messages = session is not null && await sessions.RefreshAsync(session, cancellationToken) ? MessagesOf(session) : [];
            session = messages.Count > 0 ? session : null;
            messages.Add(new AssistantMessageOutput("user", question));
            messages.Add(new AssistantMessageOutput("assistant", Cut(reply, AssistantSession.MaxStoredReply)));
            var kept = messages.Count > AssistantSession.MaxMessages ? messages[^AssistantSession.MaxMessages..] : messages;
            session = await StoreAsync(accountId, userId, session, question, JsonSerializer.Serialize(kept, Json), utcNow, cancellationToken);
            if (await sessions.SaveChangesAsync(cancellationToken))
            {
                return session.Id;
            }
        }

        // three conflicts in a row (very rare): the answer is shown but not saved, and the reply carries no session
        return null;
    }

    /// <summary>Updates the session, or starts a new one (pushing the oldest out) when there is none.</summary>
    private async Task<AssistantSession> StoreAsync(AccountId accountId, Guid userId, AssistantSession? session, string question,
        string json, DateTime utcNow, CancellationToken cancellationToken)
    {
        if (session is not null)
        {
            session.Update(json, utcNow);
            return session;
        }

        await sessions.TrimAsync(accountId.Value, userId, AssistantSession.MaxPerUser - 1, cancellationToken);
        var created = AssistantSession.New(accountId.Value, userId, question, json, utcNow);
        sessions.Add(created);
        return created;
    }

    /// <summary>The start of a text, not in the middle of a surrogate pair (an emoji).</summary>
    private static string Cut(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        var length = Math.Max(max, 2);
        return text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
    }

    private static List<AssistantMessageOutput> MessagesOf(AssistantSession session)
        => JsonSerializer.Deserialize<List<AssistantMessageOutput>>(session.MessagesJson, Json) ?? [];

    /// <summary>
    /// The newest turns of the session plus the question, starting with a user message and ending with the question,
    /// replies cut to <see cref="AssistantOptions.MaxReplyLength"/>.
    /// </summary>
    private List<AssistantTurn> TurnsOf(List<AssistantMessageOutput> stored, string question)
    {
        var turns = new List<AssistantTurn>();
        foreach (var message in stored.Append(new AssistantMessageOutput("user", question)).TakeLast(Math.Max(_options.MaxTurns, 1)))
        {
            var fromUser = message.Role == "user";
            var text = message.Text;

            // a reply can be longer than the limit (the model is not cut by characters): keep its start, so the
            // conversation can go on
            if (!fromUser)
            {
                text = Cut(text, _options.MaxReplyLength);
            }

            // the conversation starts with the person
            if (turns.Count > 0 || fromUser)
            {
                turns.Add(new AssistantTurn(fromUser, text));
            }
        }

        return turns;
    }
}
