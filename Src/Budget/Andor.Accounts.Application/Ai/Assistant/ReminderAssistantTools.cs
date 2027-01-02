using System.Globalization;
using System.Text.Json;
using Andor.Accounts.Contracts.Assistant;

namespace Andor.Accounts.Application.Ai.Assistant;

/// <summary>
/// The assistant's tool for reminders: it only proposes a task with a reminder. The app creates it in the Tasks service, with
/// the time zone of the device, when the person confirms.
/// </summary>
public sealed class ReminderAssistantTools : IAssistantToolbox
{
    public const string ProposeReminder = "propose_reminder";
    public const int MaxReminders = 5;
    public const int TitleMaxLength = 160;
    public const int TextMaxLength = 200;
    public const int MaxDaysBefore = 60;
    private const string DefaultTime = "09:00";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly List<AssistantReminderProposalOutput> _proposals = [];

    /// <summary>The reminders waiting for the person's confirmation.</summary>
    public IReadOnlyList<AssistantReminderProposalOutput> Proposals => _proposals;

    private static JsonElement Schema(object value) => JsonSerializer.SerializeToElement(value);

    public IReadOnlyList<AssistantToolSpec> Specs { get; } =
    [
        new(ProposeReminder,
            "Proposes a task with a reminder: nothing is created until the person presses Confirm under your answer. The reminder " +
            "goes to the person who confirms. Call it once per reminder.",
            new Dictionary<string, JsonElement>
            {
                ["title"] = Schema(new { type = "string", description = $"What has to be done, short, up to {TitleMaxLength} characters." }),
                ["date"] = Schema(new { type = "string", description = "The day it has to be done, yyyy-MM-dd; with repeat, the first one." }),
                ["repeat"] = Schema(new { type = "string", @enum = new[] { "none", "monthly", "yearly" }, description = "none when left out." }),
                ["time"] = Schema(new { type = "string", description = $"Time of the reminder, HH:mm; {DefaultTime} when left out." }),
                ["days_before"] = Schema(new { type = "integer", minimum = 0, maximum = MaxDaysBefore,
                    description = "How many days before the date to remind; 0 (the same day) when left out." }),
                ["text"] = Schema(new { type = "string",
                    description = $"What the reminder says, up to {TextMaxLength} characters, only when the person wants something other than the title." }),
            }, ["title", "date"]),
    ];

    public Task<string> RunAsync(string name, JsonElement input, CancellationToken cancellationToken)
        => Task.FromResult(name == ProposeReminder ? Propose(input) : Error("unknown_tool"));

    private string Propose(JsonElement input)
    {
        if (Text(input, "title") is not { Length: <= TitleMaxLength } title)
        {
            return Error("invalid_title");
        }

        if (!DateOnly.TryParseExact(Text(input, "date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return Error("invalid_date");
        }

        var repeat = Text(input, "repeat") ?? "none";
        if (repeat is not ("none" or "monthly" or "yearly"))
        {
            return Error("invalid_repeat");
        }

        if (!TimeOnly.TryParseExact(Text(input, "time") ?? DefaultTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            return Error("invalid_time");
        }

        var daysBefore = 0;
        if (input.TryGetProperty("days_before", out var days)
            && (days.ValueKind != JsonValueKind.Number || !days.TryGetInt32(out daysBefore) || daysBefore is < 0 or > MaxDaysBefore))
        {
            return Error("invalid_days_before");
        }

        var text = Text(input, "text");
        if (text?.Length > TextMaxLength)
        {
            return Error("text_too_long");
        }

        if (_proposals.Count == MaxReminders)
        {
            return Error("too_many_reminders");
        }

        _proposals.Add(new AssistantReminderProposalOutput(title, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), repeat,
            time.ToString("HH:mm", CultureInfo.InvariantCulture), daysBefore, text));
        return Serialize(new { proposed = true, waitingFor = "the person's confirmation" });
    }

    private static string? Text(JsonElement input, string name)
        => input.ValueKind == JsonValueKind.Object && input.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
           !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;

    private static string Serialize(object value) => JsonSerializer.Serialize(value, Json);

    private static string Error(string code) => Serialize(new { error = code });
}
