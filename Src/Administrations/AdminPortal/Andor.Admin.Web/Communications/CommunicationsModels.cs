using System.Text.RegularExpressions;

namespace Andor.Admin.Web.Communications;

/// <summary>Browser response wrapper returned by wwwroot/js/communications.js.</summary>
public sealed record BrowserResponse<TData>(bool Ok, int Status, TData? Data, string[]? Errors, string[]? Messages);

public sealed record TypeSummary(
    Guid Id,
    string Key,
    string Name,
    List<string>? Channels,
    List<string>? DraftChannels,
    List<string>? Languages,
    int PublishedVersion,
    bool HasDraft,
    string? LastChangedBy,
    DateTime? LastChangedAt,
    DateTime? UpdatedAt,
    DateTime CreatedAt)
{
    public IReadOnlyList<string> ShownChannels => DraftChannels is { Count: > 0 } ? DraftChannels : Channels ?? [];

    public DateTime? Changed => LastChangedAt ?? UpdatedAt ?? CreatedAt;
}

public sealed record CategoryItem(int Key, string Name);

public sealed record EditorEntry(
    string Channel,
    string Language,
    string Variant,
    string Subject,
    string? PreviewText,
    string Body,
    bool Enabled);

public sealed record EditorData(
    Guid Id,
    string Key,
    string Name,
    int PublishedVersion,
    DateTime? PublishedAt,
    bool HasDraft,
    string? LastChangedBy,
    DateTime? LastChangedAt,
    List<EditorEntry> Entries,
    List<string> Channels);

public sealed record SaveDraftBody(string Name, List<EditorEntry> Entries);

public sealed record CreateTypeBody(string Key, string Name, int Category, List<string> Channels);

public sealed record TestSendBody(string RecipientEmail, string? Language, List<string>? Channels, Dictionary<string, string>? Values);

public sealed record DeliveryItem(string Channel, string Status, string? LastError, DateTime? SentAt, DateTime? UpdatedAt);

public sealed record TestNotificationItem(
    Guid Id,
    string Type,
    string? RecipientEmail,
    string ContentLanguage,
    string Status,
    DateTime CreatedAt,
    List<DeliveryItem>? Deliveries);

/// <summary>Paged list; the item array is read from either <c>items</c> or <c>data</c> to match the API's pager shape.</summary>
public sealed record TestNotificationList(List<TestNotificationItem>? Items, List<TestNotificationItem>? Data)
{
    public List<TestNotificationItem> All => Items ?? Data ?? [];
}

/// <summary>An item of the signed-in user's in-app inbox (GET v1/communications/messages).</summary>
public sealed record InboxMessage(Guid Id, string Title, string Body, DateTimeOffset SentAt);

public sealed record TestSendResult(Guid NotificationId, string Status, List<DeliveryItem>? Deliveries);

/// <summary>Editable copy of one template, kept as a class so inputs can bind to it.</summary>
public sealed class EditEntry
{
    public required string Channel { get; init; }
    public required string Language { get; init; }
    public required string Variant { get; init; }
    public string Subject { get; set; } = "";
    public string PreviewText { get; set; } = "";
    public string Body { get; set; } = "";
    public bool Enabled { get; set; }

    /// <summary>It was part of the loaded content, so turning it off must be sent as a removal.</summary>
    public bool Existed { get; init; }
}

public static partial class CommunicationsFormat
{
    // Wire names of the API's NotificationChannel (email/push/in_app). The editor compares them ordinally,
    // so they must match exactly what the API returns in entries, channels and deliveries.
    public const string Email = "email";
    public const string Push = "push";
    public const string InApp = "in_app";
    public const string DefaultVariant = "default";
    public static readonly string[] Channels = [Email, Push, InApp];
    // Content languages of the platform (Andor.Shared.Lookups.Language.ISO): Portuguese is "br", not "pt".
    public static readonly string[] Languages = ["en", "br", "es"];

    public static string ChannelIcon(string channel) => channel switch
    {
        Email => "mail",
        Push => "smartphone",
        InApp => "bell",
        _ => "message-square"
    };

    public static string LanguageLabel(string code) => code.ToLowerInvariant() switch
    {
        "en" => "English",
        "br" => "Português",
        "es" => "Español",
        _ => code
    };

    /// <summary>
    /// Variables written as <c>{{budget.name}}</c> (or the legacy <c>&lt;name&gt;</c>) in the text. A legacy
    /// <c>&lt;name&gt;</c> is ignored when it is an HTML element or has a closing <c>&lt;/name&gt;</c>, so HTML
    /// e-mail templates keep their tags (otherwise the preview and test sends would replace &lt;head&gt; etc.).
    /// </summary>
    public static IEnumerable<string> FindVariables(params string?[] texts)
    {
        var all = string.Join("\n", texts.Where(t => !string.IsNullOrEmpty(t)));
        var found = new List<string>();
        foreach (Match m in Braces().Matches(all))
            found.Add(m.Value);
        foreach (Match m in Angles().Matches(all))
        {
            var name = m.Groups[1].Value;
            if (!HtmlElements.Contains(name) && !all.Contains($"</{name}", StringComparison.OrdinalIgnoreCase))
                found.Add(m.Value);
        }

        return found.Distinct(StringComparer.Ordinal);
    }

    /// <summary>True when the body is an HTML document/fragment that should be previewed as HTML.</summary>
    public static bool IsHtml(string? text)
        => !string.IsNullOrWhiteSpace(text)
           && (text.Contains("<html", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<!doctype", StringComparison.OrdinalIgnoreCase)
               || HtmlClose().IsMatch(text));

    private static readonly HashSet<string> HtmlElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "abbr", "address", "area", "article", "aside", "b", "base", "bdi", "bdo", "blockquote", "body", "br",
        "button", "caption", "center", "cite", "code", "col", "colgroup", "dd", "del", "details", "dfn", "div", "dl",
        "dt", "em", "font", "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6", "head", "header", "hr", "html", "i",
        "img", "input", "ins", "kbd", "label", "li", "link", "main", "mark", "meta", "nav", "noscript", "ol", "p",
        "picture", "pre", "q", "s", "samp", "section", "small", "source", "span", "strike", "strong", "style", "sub",
        "summary", "sup", "table", "tbody", "td", "tfoot", "th", "thead", "title", "tr", "u", "ul", "var", "wbr", "xml",
    };

    public static string SampleFor(string variable)
    {
        var name = variable.Trim('{', '}', '<', '>', ' ');
        var last = name.Split('.').Last().ToLowerInvariant();
        return last switch
        {
            "firstname" => "Mei",
            "name" => "Groceries",
            "spent" => "412.35",
            "limit" => "400.00",
            "period" => "October 2026",
            "id" => "b-1042",
            _ when last.EndsWith("url", StringComparison.Ordinal) => "https://example.com/" + last.Replace('_', '-'),
            _ when last.EndsWith("email", StringComparison.Ordinal) => "someone@example.com",
            _ when last.EndsWith("initials", StringComparison.Ordinal) => "MS",
            _ when last.EndsWith("full_name", StringComparison.Ordinal) => "Mei Sato",
            _ when last.EndsWith("_name", StringComparison.Ordinal) => last.StartsWith("account", StringComparison.Ordinal) ? "Family budget" : "Mei",
            _ when last.Contains("level", StringComparison.Ordinal) => "Editor",
            _ => "sample"
        };
    }

    /// <summary>Same literal-token replacement the API uses when it renders a template.</summary>
    public static string Render(string? template, IReadOnlyDictionary<string, string> values)
    {
        var result = template ?? "";
        foreach (var (key, value) in values)
            result = result.Replace(key, value, StringComparison.Ordinal);
        return result;
    }

    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_.\-]+)\s*\}\}")]
    private static partial Regex Braces();

    [GeneratedRegex(@"<([A-Za-z][A-Za-z0-9_]*)>")]
    private static partial Regex Angles();

    [GeneratedRegex(@"</(p|div|table|td|tr|span|a|body|h[1-6]|ul|li|strong|b|em)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlClose();
}
