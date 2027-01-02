namespace Andor.Accounts.Contracts.Assistant;

/// <summary>One message of a session. <c>Role</c>: user | assistant.</summary>
public record AssistantMessageOutput(string Role, string Text);

/// <summary>
/// The person's question. Without <c>SessionId</c> a new session starts; with it the question continues that session
/// (the server keeps the conversation). <c>Attachment</c>: the file waiting in the chat, sent with every question while it
/// waits; only what describes it. <c>ReadingId</c>: what was read from it (<c>POST .../assistant/documents</c>); the session keeps
/// it, so later questions need not send it.
/// </summary>
public record AssistantAskInput(Guid? SessionId, string? Text, AssistantAttachmentInput? Attachment = null, Guid? ReadingId = null);

/// <summary>A file the person picked in the chat. <c>FileId</c> is the app's own id for it and comes back in the proposal.</summary>
public record AssistantAttachmentInput(string? FileId, string? FileName, string? ContentType, long SizeBytes);

/// <summary>A session in the list: the first question is its title.</summary>
public record AssistantSessionSummaryOutput(Guid Id, string Title, DateTime UpdatedAt);

/// <summary>A session with its messages, oldest first. <c>Document</c>: the one the conversation is about, while its reading is kept.</summary>
public record AssistantSessionOutput(Guid Id, string Title, DateTime UpdatedAt, IReadOnlyList<AssistantMessageOutput> Messages,
    DocumentReadingOutput? Document = null);

/// <summary>
/// <c>Status</c>: <c>ok</c> (with <c>Reply</c>) | <c>off_topic</c> (the app shows its own text) | <c>unavailable</c> |
/// <c>not_configured</c> | <c>no_credits</c> (with <c>RenewsOn</c>, yyyy-MM-dd). <c>Changes</c>: what the reply proposes to change, applied only if the person confirms.
/// <c>SessionId</c>: the session the exchange was saved in (only an <c>ok</c> answer is saved). <c>Attachment</c>: where the
/// reply proposes to attach the waiting file; the app uploads it only if the person confirms.
/// </summary>
public record AssistantReplyOutput(string Status, string? Reply, IReadOnlyList<AssistantChangeOutput>? Changes = null,
    Guid? SessionId = null, AssistantAttachmentProposalOutput? Attachment = null)
{
    /// <summary>Movements to create from the document, saved only if the person confirms.</summary>
    public MovementProposalOutput? NewMovement { get; init; }

    /// <summary>Rules to keep for the account, saved only if the person confirms.</summary>
    public IReadOnlyList<AssistantRuleProposalOutput>? Rules { get; init; }

    /// <summary>The app may offer to read the file again for a detail the kept reading does not have.</summary>
    public AssistantRereadOutput? Reread { get; init; }

    /// <summary>Tasks with a reminder, created only if the person confirms.</summary>
    public IReadOnlyList<AssistantReminderProposalOutput>? Reminders { get; init; }

    public string? RenewsOn { get; init; }
}

/// <summary>
/// The movement the file would be attached to. <c>Kind</c>: invoice | receipt (the person may switch it).
/// <c>ReceiptRealizes</c>: as a receipt, the file would also mark the movement as realized. <c>ExistingKinds</c>: the kinds
/// of file the movement already has.
/// </summary>
public record AssistantAttachmentProposalOutput(
    string FileId,
    Guid MovementId,
    string Name,
    string Date,
    decimal Value,
    string Kind,
    bool ReceiptRealizes,
    IReadOnlyList<string> ExistingKinds);

/// <summary>
/// A task with a reminder to create. <c>Date</c>: the due date (yyyy-MM-dd). <c>Repeat</c>: none | monthly | yearly.
/// <c>Time</c> (HH:mm) is in the time zone of the device that confirms. <c>Text</c> null: the reminder says the title.
/// </summary>
public record AssistantReminderProposalOutput(string Title, string Date, string Repeat, string Time, int DaysBefore, string? Text);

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
