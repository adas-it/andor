namespace Andor.Accounts.Contracts.Assistant;

/// <summary>One message of a session. <c>Role</c>: user | assistant.</summary>
public record AssistantMessageOutput(string Role, string Text);

/// <summary>
/// The person's question. Without <c>SessionId</c> a new session starts; with it the question continues that session
/// (the server keeps the conversation).
/// </summary>
public record AssistantAskInput(Guid? SessionId, string? Text);

/// <summary>A session in the list: the first question is its title.</summary>
public record AssistantSessionSummaryOutput(Guid Id, string Title, DateTime UpdatedAt);

/// <summary>A session with its messages, oldest first.</summary>
public record AssistantSessionOutput(Guid Id, string Title, DateTime UpdatedAt, IReadOnlyList<AssistantMessageOutput> Messages);

/// <summary>
/// <c>Status</c>: <c>ok</c> (with <c>Reply</c>) | <c>off_topic</c> (the app shows its own text) | <c>unavailable</c> |
/// <c>not_configured</c>. <c>Changes</c>: what the reply proposes to change, applied only if the person confirms.
/// <c>SessionId</c>: the session the exchange was saved in (only an <c>ok</c> answer is saved).
/// </summary>
public record AssistantReplyOutput(string Status, string? Reply, IReadOnlyList<AssistantChangeOutput>? Changes = null,
    Guid? SessionId = null);

public record AssistantStatusOutput(bool Enabled);

/// <summary>
/// A change to one movement: what it is now (name, date, value, category) and what would change (the <c>New*</c>
/// fields; null stays). <c>Scope</c> (installments): this | following | all.
/// </summary>
public record AssistantChangeOutput(
    Guid MovementId,
    string Name,
    string Date,
    decimal Value,
    string? SubCategory,
    string? NewName,
    string? NewDescription,
    decimal? NewValue,
    string? NewDate,
    Guid? NewSubCategoryId,
    string? NewSubCategory,
    string Scope);
