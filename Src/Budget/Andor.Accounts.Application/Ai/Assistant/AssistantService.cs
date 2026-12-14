using Andor.Accounts.Application.Budgets;
using Andor.Accounts.Application.Dashboard;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Contracts.Assistant;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Permissions;
using Andor.Foundation.Contracts.Results;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.Application.Ai.Assistant;

public interface IAssistantService
{
    AssistantStatusOutput Status();

    Task<ApplicationResult<AssistantReplyOutput?>> AskAsync(AccountId accountId, AssistantAskInput input, CancellationToken cancellationToken);
}

/// <summary>
/// Larito's chat: a gate sorts the question, an off-topic one gets a fixed answer, the others go to the model with
/// the tools of this account. Stateless: the client sends the conversation.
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
    TimeProvider clock) : IAssistantService
{
    public const string Ok = "ok";
    public const string OffTopic = "off_topic";
    public const string Unavailable = "unavailable";
    public const string NotConfigured = "not_configured";

    private readonly AssistantOptions _options = options.Value;

    public AssistantStatusOutput Status() => new(model.IsConfigured);

    public async Task<ApplicationResult<AssistantReplyOutput?>> AskAsync(AccountId accountId, AssistantAskInput input,
        CancellationToken cancellationToken)
    {
        var turns = TurnsOf(input);
        if (turns is null)
        {
            return ApplicationResult<AssistantReplyOutput?>.Failure([new ErrorModel(ApplicationErrorCode.New(12230),
                $"Send the conversation, ending with the question (up to {_options.MaxMessageLength} characters).")]);
        }

        if (!model.IsConfigured)
        {
            return Reply(NotConfigured);
        }

        var question = turns[^1].Text;
        var previous = turns.Count > 1 && !turns[^2].FromUser ? turns[^2].Text : null;
        // a gate that fails lets the question through: the main prompt keeps the same scope
        if (await model.ClassifyAsync(previous, question, cancellationToken) == AssistantScope.OffTopic)
        {
            return Reply(OffTopic);
        }

        var userId = currentUser.GetCurrentUser().UserId;
        var canEdit = await permissions.HasAsync(accountId.Value, userId, AccountPermissions.Transactions.Edit, cancellationToken);
        var tools = new AccountAssistantToolbox(accountId, userId, dashboard, movements, budget, permissions,
            canEdit ? subCategories : null);
        var answer = await model.AnswerAsync(DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), turns, tools, cancellationToken);
        return answer.Status switch
        {
            AssistantModelStatus.Ok when !string.IsNullOrWhiteSpace(answer.Text)
                => Reply(Ok, answer.Text.Trim(), tools.Proposals.Count > 0 ? tools.Proposals : null),
            AssistantModelStatus.NotConfigured => Reply(NotConfigured),
            _ => Reply(Unavailable),
        };
    }

    private static ApplicationResult<AssistantReplyOutput?> Reply(string status, string? text = null,
        IReadOnlyList<AssistantChangeOutput>? changes = null)
        => ApplicationResult<AssistantReplyOutput?>.Success().SetData(new AssistantReplyOutput(status, text, changes));

    /// <summary>
    /// The newest turns, starting with a user message and ending with the question, replies cut to
    /// <see cref="AssistantOptions.MaxReplyLength"/>; null when the question is missing, a message is empty or a
    /// question is too long.
    /// </summary>
    private List<AssistantTurn>? TurnsOf(AssistantAskInput input)
    {
        var messages = input.Messages ?? [];
        if (messages.Count == 0 || messages.Any(m => m is null || m.Text is null))
        {
            return null;
        }

        var turns = new List<AssistantTurn>();
        foreach (var message in messages.TakeLast(Math.Max(_options.MaxTurns, 1)))
        {
            var fromUser = string.Equals(message.Role, "user", StringComparison.OrdinalIgnoreCase);
            if (!fromUser && !string.Equals(message.Role, "assistant", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var text = message.Text.Trim();
            if (text.Length == 0 || (fromUser && text.Length > _options.MaxMessageLength))
            {
                return null;
            }

            // a reply can be longer than the limit (the model is not cut by characters): keep its start, so the
            // conversation can go on
            if (!fromUser && text.Length > _options.MaxReplyLength)
            {
                var length = Math.Max(_options.MaxReplyLength, 2);
                // not in the middle of a surrogate pair (an emoji)
                text = text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
            }

            // the conversation starts with the person
            if (turns.Count > 0 || fromUser)
            {
                turns.Add(new AssistantTurn(fromUser, text));
            }
        }

        return turns.Count > 0 && turns[^1].FromUser ? turns : null;
    }
}
