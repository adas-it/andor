namespace Andor.Accounts.Contracts.Assistant;

/// <summary>One message of the conversation. <c>Role</c>: user | assistant.</summary>
public record AssistantMessageInput(string Role, string Text);

/// <summary>The conversation so far, oldest first; the last message is the person's question.</summary>
public record AssistantAskInput(List<AssistantMessageInput>? Messages);

/// <summary>
/// <c>Status</c>: <c>ok</c> (with <c>Reply</c>) | <c>off_topic</c> (the app shows its own text) | <c>unavailable</c> |
/// <c>not_configured</c>.
/// </summary>
public record AssistantReplyOutput(string Status, string? Reply);

public record AssistantStatusOutput(bool Enabled);
