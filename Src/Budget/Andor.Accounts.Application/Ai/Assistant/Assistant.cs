using System.Text.Json;

namespace Andor.Accounts.Application.Ai.Assistant;

/// <summary>
/// Configuration section <c>Assistant</c> (Larito's chat). The API key is the one of <see cref="AiOptions"/>
/// (<c>anthropic-api-key</c> secret).
/// </summary>
public sealed class AssistantOptions
{
    public const string SectionName = "Assistant";

    /// <summary>Answers the questions, calls the tools and is the second try of a reading that does not add up.</summary>
    public string Model { get; set; } = "claude-sonnet-5-6";

    /// <summary>Only sorts each message into account / mixed / off topic before the answer.</summary>
    public string GateModel { get; set; } = "claude-haiku-5-5";

    /// <summary>low | medium | high. Chat answers need no more than low.</summary>
    public string Effort { get; set; } = "low";

    public int MaxTokens { get; set; } = 4000;

    /// <summary>Requests with tool results per question; past it the answer is "unavailable".</summary>
    public int MaxToolRounds { get; set; } = 6;

    /// <summary>The answer, tool rounds included.</summary>
    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>Reading a document, the second try included; keep it under the proxy timeout (YARP accounts_cluster).</summary>
    public int FileTimeoutSeconds { get; set; } = 120;

    /// <summary>The gate; past it the question goes on to the answer.</summary>
    public int GateTimeoutSeconds { get; set; } = 15;

    /// <summary>Messages of the conversation sent with a question (the newest ones are kept).</summary>
    public int MaxTurns { get; set; } = 20;

    public int MaxMessageLength { get; set; } = 1000;

    /// <summary>A reply of the assistant sent back as history is cut to this length.</summary>
    public int MaxReplyLength { get; set; } = 6000;

    /// <summary>Questions per user in <see cref="RateWindowMinutes"/> (all accounts together).</summary>
    public int RatePermitLimit { get; set; } = 30;

    public int RateWindowMinutes { get; set; } = 60;
}

/// <summary>What a message asks for, as the gate sees it.</summary>
public enum AssistantScope
{
    /// <summary>About the account or budgeting, a greeting or thanks.</summary>
    Account = 1,

    /// <summary>An account question together with something else: only the account part is answered.</summary>
    Mixed = 2,

    /// <summary>Nothing about the account: answered with a fixed text, the main model is not called.</summary>
    OffTopic = 3,
}

/// <summary>One message of the conversation, as the client keeps it.</summary>
public sealed record AssistantTurn(bool FromUser, string Text);

/// <summary>A tool (none of them writes): its name, what it does and the JSON schema of its input.</summary>
public sealed record AssistantToolSpec(string Name, string Description, IReadOnlyDictionary<string, JsonElement> Properties,
    IReadOnlyList<string> Required);

/// <summary>
/// The tools of one request. They are bound to the account of the route and the caller: no tool takes an account or
/// a user, so the model cannot ask for another account's data.
/// </summary>
public interface IAssistantToolbox
{
    IReadOnlyList<AssistantToolSpec> Specs { get; }

    /// <summary>Runs a tool and returns its result as JSON; an unknown tool or bad input is an <c>error</c> result.</summary>
    Task<string> RunAsync(string name, JsonElement input, CancellationToken cancellationToken);
}

public enum AssistantModelStatus
{
    Ok = 1,
    NotConfigured = 2,
    Unavailable = 3,
}

/// <summary><paramref name="Calls"/>: what each request to the model used, also when there is no answer.</summary>
public sealed record AssistantModelReply(AssistantModelStatus Status, string? Text, IReadOnlyList<AiCall> Calls);

/// <summary><paramref name="Scope"/> null: the gate could not answer.</summary>
public sealed record AssistantGateReply(AssistantScope? Scope, AiCall? Call);

/// <summary>The language model behind Larito (Claude). Never logs questions, tool results or answers.</summary>
public interface IAssistantModel
{
    bool IsConfigured { get; }

    /// <summary>Sorts the last user message.</summary>
    Task<AssistantGateReply> ClassifyAsync(string? previousReply, string message, CancellationToken cancellationToken);

    /// <summary>Answers the last user message.</summary>
    Task<AssistantModelReply> AnswerAsync(DateOnly today, IReadOnlyList<AssistantTurn> turns, IAssistantToolbox tools,
        CancellationToken cancellationToken);
}
