namespace Andor.Accounts.Contracts.Assistant;

/// <summary>One message of the conversation. <c>Role</c>: user | assistant.</summary>
public record AssistantMessageInput(string Role, string Text);

/// <summary>The conversation so far, oldest first; the last message is the person's question.</summary>
public record AssistantAskInput(List<AssistantMessageInput>? Messages);

/// <summary>
/// <c>Status</c>: <c>ok</c> (with <c>Reply</c>) | <c>off_topic</c> (the app shows its own text) | <c>unavailable</c> |
/// <c>not_configured</c>. <c>Changes</c>: what the reply proposes to change, applied only if the person confirms.
/// </summary>
public record AssistantReplyOutput(string Status, string? Reply, IReadOnlyList<AssistantChangeOutput>? Changes = null);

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
