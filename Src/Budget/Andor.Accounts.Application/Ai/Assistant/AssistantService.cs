using Andor.Accounts.Application.Ai.Documents;
using Andor.Accounts.Application.Budgets;
using Andor.Accounts.Application.Dashboard;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.Interfaces;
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

    /// <summary>Answers a question. A document is never read here: the question carries the id of its kept reading.</summary>
    Task<ApplicationResult<AssistantReplyOutput?>> AskAsync(AccountId accountId, AssistantAskInput input, CancellationToken cancellationToken);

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
    IDocumentReadingsService readings,
    IDocumentReadingRepository kept,
    IDocumentRulesService rules,
    IAccountPaymentMethodQueriesService paymentMethods,
    IAccountQueriesRepository accounts,
    IAiMeter meter,
    TimeProvider clock) : IAssistantService
{
    public const string Ok = "ok";
    public const string OffTopic = "off_topic";
    public const string Unavailable = "unavailable";
    public const string NotConfigured = "not_configured";
    public const string NoCredits = "no_credits";

    /// <summary>Starts the app's note about the file waiting in the chat (the system prompt explains it).</summary>
    public const string PendingFileMarker = "[file waiting to be attached]";

    /// <summary>Starts the app's note with the document of the conversation, already read, and the rules for it.</summary>
    public const string DocumentMarker = "[document already read]";

    private const int MaxFileIdLength = 64;
    private const int MaxFileNameLength = 200;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly AssistantOptions _options = options.Value;

    public AssistantStatusOutput Status() => new(model.IsConfigured);

    public async Task<ApplicationResult<AssistantReplyOutput?>> AskAsync(AccountId accountId, AssistantAskInput input, CancellationToken cancellationToken)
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

        // a reading the person sent must exist; the one of the session may have expired meanwhile, and the talk goes on
        var reading = (input.ReadingId ?? session?.ReadingId) is { } readingId
            ? await readings.FindAsync(accountId, userId, readingId, cancellationToken)
            : null;
        if (input.ReadingId is not null && reading is null)
        {
            return ApplicationResult<AssistantReplyOutput?>.Failure([AccountErrors.DocumentReadingNotFound()]);
        }

        if (!model.IsConfigured)
        {
            return Reply(NotConfigured);
        }

        if (await accounts.GetPartialAsync(accountId, AccountParts.None, cancellationToken) is not { } account)
        {
            return ApplicationResult<AssistantReplyOutput?>.Failure([AccountErrors.AccountNotFound()]);
        }

        var balance = await meter.BalanceAsync(account.BillingOwnerUserId, cancellationToken);
        if (!balance.HasCredits)
        {
            return Reply(new AssistantReplyOutput(NoCredits, null)
            {
                RenewsOn = balance.RenewsOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            });
        }

        var use = new AiUse(accountId.Value, account.BillingOwnerUserId, userId, AiUsageKinds.ChatQuestion);
        // only the models see the notes of the app: the session keeps what the person wrote
        var asked = file is null ? question : question + PendingFileNote(file);
        var previous = stored.Count > 0 && stored[^1].Role != "user" ? Cut(stored[^1].Text, _options.MaxReplyLength) : null;
        // a gate that fails lets the question through: the main prompt keeps the same scope
        var gate = await model.ClassifyAsync(previous, asked, cancellationToken);
        IReadOnlyList<AiCall> calls = gate.Call is { } sorted ? [sorted] : [];
        if (gate.Scope == AssistantScope.OffTopic)
        {
            await meter.RecordAsync(use, calls, charged: false);
            return Reply(OffTopic);
        }

        var canEdit = await permissions.HasAsync(accountId.Value, userId, AccountPermissions.Transactions.Edit, cancellationToken);
        var canCreate = await permissions.HasAsync(accountId.Value, userId, AccountPermissions.Transactions.Create, cancellationToken);
        // the same permissions the Tasks service asks for when the confirmed reminder is created
        var canPlan = await permissions.HasAsync(accountId.Value, userId, AccountPermissions.Budgets.View, cancellationToken)
                      && await permissions.HasAsync(accountId.Value, userId, AccountPermissions.Budgets.Edit, cancellationToken);
        var reminders = canPlan ? new ReminderAssistantTools() : null;
        var documents = new DocumentAssistantTools(accountId, new AssistantDocuments(reading, canCreate, canEdit), readings, rules, paymentMethods);
        var tools = new AccountAssistantToolbox(accountId, userId, dashboard, movements, budget, permissions,
            canEdit ? new AssistantEdits(subCategories, file, utcNow) : null, documents, reminders);
        var turns = TurnsOf(stored, reading is null ? asked : asked + await DocumentNoteAsync(accountId, reading, cancellationToken));
        var answer = await model.AnswerAsync(DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), turns, tools, cancellationToken);
        var answered = answer.Status == AssistantModelStatus.Ok && !string.IsNullOrWhiteSpace(answer.Text);
        await meter.RecordAsync(use, [.. calls, .. answer.Calls], answered);
        if (!answered)
        {
            return Reply(answer.Status == AssistantModelStatus.NotConfigured ? NotConfigured : Unavailable);
        }

        var text = answer.Text!.Trim();
        return Reply(new AssistantReplyOutput(Ok, text, tools.Proposals.Count > 0 ? tools.Proposals : null,
            await SaveAsync(accountId, userId, session, question, text, reading?.Id, utcNow, cancellationToken), tools.AttachmentProposal)
        {
            NewMovement = documents.NewMovement,
            Rules = documents.Rules.Count > 0 ? documents.Rules : null,
            Reread = documents.Reread,
            Reminders = reminders is { Proposals.Count: > 0 } ? reminders.Proposals : null,
        });
    }

    private static ApplicationResult<AssistantReplyOutput?> Reply(AssistantReplyOutput output)
        => ApplicationResult<AssistantReplyOutput?>.Success().SetData(output);

    private static ApplicationResult<AssistantReplyOutput?> Reply(string status) => Reply(new AssistantReplyOutput(status, null));

    /// <summary>
    /// The document as it was read, instead of the file, and the rules of the account for it. One line of JSON: nothing the
    /// document says can pass for another part of the message.
    /// </summary>
    private async Task<string> DocumentNoteAsync(AccountId accountId, DocumentReading reading, CancellationToken cancellationToken)
    {
        var output = await readings.OutputAsync(reading, true, cancellationToken);
        var active = output.Rules.Count == 0 ? [] : (await rules.ListAsync(accountId, cancellationToken)).Where(r => output.Rules.Any(a => a.Id == r.Id));
        return "\n\n" + DocumentMarker + " " + JsonSerializer.Serialize(new
        {
            file = reading.FileName,
            document = DocumentReadingsService.ContentOf(reading),
            output.Warnings,
            rules = active.Select(r => new
            {
                r.Id, r.Kind, r.Supplier, r.Text, r.SubCategory, r.Match, r.Name, r.PaymentMethod,
                parts = r.Parts.Select(p => new { p.Match, p.SubCategory }),
            }),
        }, Json);
    }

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
        if (session is null)
        {
            return null;
        }

        var reading = session.ReadingId is { } id
            ? await readings.FindAsync(accountId, session.UserId, id, cancellationToken)
            : null;
        return new AssistantSessionOutput(session.Id, session.Title, session.UpdatedAt, MessagesOf(session),
            reading is null ? null : await readings.OutputAsync(reading, true, cancellationToken));
    }

    /// <summary>What was read from its document goes too, unless another conversation still uses it.</summary>
    public async Task<bool> DeleteSessionAsync(AccountId accountId, Guid sessionId, CancellationToken cancellationToken)
    {
        var userId = currentUser.GetCurrentUser().UserId;
        var readingId = (await sessions.GetAsync(accountId.Value, userId, sessionId, clock.GetUtcNow().UtcDateTime, cancellationToken))?.ReadingId;
        var deleted = await sessions.DeleteAsync(accountId.Value, userId, sessionId, cancellationToken);
        if (deleted && readingId is { } id)
        {
            await kept.DeleteUnusedAsync(accountId.Value, userId, id, cancellationToken);
        }

        return deleted;
    }

    /// <summary>
    /// Only a good answer is saved: the question and the reply join the session (a new one when none was given). A new
    /// session pushes the oldest ones out, so the user never has more than <see cref="AssistantSession.MaxPerUser"/>
    /// (two first questions at the same instant can leave one more until the cleanup job runs). Null when the exchange
    /// could not be saved.
    /// </summary>
    private async Task<Guid?> SaveAsync(AccountId accountId, Guid userId, AssistantSession? session, string question, string reply,
        Guid? readingId, DateTime questionAt, CancellationToken cancellationToken)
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
            var last = messages.Count > AssistantSession.MaxMessages ? messages[^AssistantSession.MaxMessages..] : messages;
            session = await StoreAsync(accountId, userId, session, question, JsonSerializer.Serialize(last, Json), readingId, utcNow,
                cancellationToken);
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
        string json, Guid? readingId, DateTime utcNow, CancellationToken cancellationToken)
    {
        if (session is not null)
        {
            session.Update(json, utcNow, readingId);
            return session;
        }

        await sessions.TrimAsync(accountId.Value, userId, AssistantSession.MaxPerUser - 1, cancellationToken);
        var created = AssistantSession.New(accountId.Value, userId, question, json, utcNow, readingId);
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
