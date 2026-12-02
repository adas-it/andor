using System.Text.Json;
using System.Text.RegularExpressions;
using Andor.Chat.Contracts;

namespace Andor.Chat.Application;

/// <summary>What the chat stores of a system message (the screens render it in their language from this).</summary>
public sealed record ChatSystemPayload(
    string Action,
    Guid? EditorUserId,
    Guid? CreatorUserId,
    string? MovementName,
    List<ChatChangeOutput> Changes)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Serialize() => JsonSerializer.Serialize(this, Json);

    public static ChatSystemPayload? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ChatSystemPayload>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Folds a later change of the same movement and editor (5-minute grouping): each field keeps its first "from" and
    /// takes the latest "to"; a field that went back to where it started disappears.
    /// </summary>
    public ChatSystemPayload Merge(ChatSystemPayload later)
    {
        var byField = Changes.ToDictionary(c => c.Field, StringComparer.OrdinalIgnoreCase);
        foreach (var change in later.Changes)
        {
            byField[change.Field] = byField.TryGetValue(change.Field, out var first) ? first with { To = change.To } : change;
        }

        var action = later.Action == "deleted" ? "deleted" : Action;
        var changes = byField.Values.Where(c => c.From != c.To).ToList();
        return this with { Action = action, MovementName = later.MovementName ?? MovementName, Changes = changes };
    }
}

/// <summary>Plain-text fallback of the system messages (pt-BR, the product's default language).</summary>
public static class ChatSystemTexts
{
    private static readonly Dictionary<string, string> Fields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["category"] = "a categoria",
        ["subCategory"] = "a subcategoria",
        ["value"] = "o valor",
        ["date"] = "a data",
        ["paymentMethod"] = "a forma de pagamento",
        ["lines"] = "a divisão",
    };

    public static string Describe(ChatSystemPayload payload, string? editorName)
    {
        var who = string.IsNullOrWhiteSpace(editorName) ? "Alguém" : editorName;
        var name = payload.MovementName ?? string.Empty;
        return payload.Action switch
        {
            "deleted" => $"{who} excluiu \"{name}\"",
            "resolved" => $"Marcado como resolvido por {who}",
            "reopened" => $"Reaberto por {who}",
            "reverted" => $"{who} restaurou a versão anterior de \"{name}\"{Detail(payload)}",
            _ => payload.Changes.Count == 1
                ? $"{who} alterou {Fields.GetValueOrDefault(payload.Changes[0].Field, payload.Changes[0].Field)} de \"{name}\"{Detail(payload)}"
                : $"{who} alterou \"{name}\"{Detail(payload)}",
        };
    }

    private static string Detail(ChatSystemPayload payload)
        => payload.Changes.Count == 0
            ? string.Empty
            : ": " + string.Join("; ", payload.Changes.Select(c => $"{c.From ?? "—"} → {c.To ?? "—"}"));
}

public static partial class ChatMentions
{
    /// <summary>Members named with "@Nome" (first name or full name, case-insensitive).</summary>
    public static IReadOnlyList<Guid> Find(string text, IReadOnlyList<ChatMember> members)
    {
        var tokens = MentionRegex().Matches(text).Select(m => m.Groups[1].Value).ToList();
        if (tokens.Count == 0)
        {
            return [];
        }

        return members
            .Where(m => !string.IsNullOrWhiteSpace(m.Name) && tokens.Any(t =>
                m.Name.Equals(t, StringComparison.OrdinalIgnoreCase) ||
                m.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0].Equals(t, StringComparison.OrdinalIgnoreCase)))
            .Select(m => m.UserId)
            .Distinct()
            .ToList();
    }

    [GeneratedRegex(@"(?<![\w@])@([\p{L}][\p{L}\-']*)", RegexOptions.CultureInvariant)]
    private static partial Regex MentionRegex();
}
