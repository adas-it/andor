using Andor.Communications.Contracts.Responses;

namespace Andor.Communications.Contracts.Requests;

public record SaveDraftInput(string Name, List<TemplateDraftEntryDto> Entries);

/// <summary>
/// "Send a test": renders the editor's working copy and sends it to <see cref="RecipientEmail"/>.
/// <see cref="Values"/> fills the placeholders (for example <c>{{budget.name}}</c>).
/// </summary>
public record TestSendInput(
    string RecipientEmail,
    string? Language,
    List<string>? Channels,
    Dictionary<string, string>? Values);
