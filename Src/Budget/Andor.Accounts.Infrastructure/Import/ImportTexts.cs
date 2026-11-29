using System.Text.Json;
using System.Text.Json.Serialization;

namespace Andor.Accounts.Infrastructure.Import;

/// <summary>
/// Texts of one language of the spreadsheet import (<c>Import/Templates/movimentos.{lang}.texts.json</c>). The same
/// file feeds the base-template generator (<c>tools/ImportTemplateGenerator</c>) and the reader (headers and values).
/// </summary>
public sealed record ImportTexts
{
    public const string ColumnDate = "date";
    public const string ColumnName = "name";
    public const string ColumnValue = "value";
    public const string ColumnType = "type";
    public const string ColumnCategory = "category";
    public const string ColumnSubCategory = "subCategory";
    public const string ColumnPayment = "payment";
    public const string ColumnStatus = "status";
    public const string ColumnDescription = "description";

    /// <summary>Column order of the data sheet.</summary>
    public static readonly string[] ColumnOrder =
        [ColumnDate, ColumnName, ColumnValue, ColumnType, ColumnCategory, ColumnSubCategory, ColumnPayment, ColumnStatus, ColumnDescription];

    public static readonly string[] RequiredColumns = [ColumnDate, ColumnName, ColumnValue, ColumnType];

    public static readonly string[] Languages = ["pt-BR", "en", "es"];

    public string Lang { get; init; } = "pt-BR";
    public string CsvSeparator { get; init; } = ";";
    public SheetNames Sheets { get; init; } = new();
    public Dictionary<string, string> Columns { get; init; } = [];
    public Dictionary<string, string> Types { get; init; } = [];
    public Dictionary<string, string> Statuses { get; init; } = [];

    /// <summary>"Crédito {0}": how a card shows in the Payment list.</summary>
    public string CreditLabel { get; init; } = "{0}";
    public string Required { get; init; } = string.Empty;
    public Dictionary<string, string> Validation { get; init; } = [];
    public InstructionTexts Instructions { get; init; } = new();
    public List<List<string>> Examples { get; init; } = [];

    public sealed record SheetNames
    {
        public string Data { get; init; } = string.Empty;
        public string Instructions { get; init; } = string.Empty;
        public string Lists { get; init; } = string.Empty;
    }

    public sealed record InstructionTexts
    {
        public string Title { get; init; } = string.Empty;
        public string AccountLine { get; init; } = string.Empty;
        public List<string> Steps { get; init; } = [];
        public string ColumnsTitle { get; init; } = string.Empty;
        public Dictionary<string, string> ColumnHelp { get; init; } = [];
        public string RulesTitle { get; init; } = string.Empty;
        public List<string> Rules { get; init; } = [];
        public string ExamplesTitle { get; init; } = string.Empty;
    }

    public string Column(string key) => Columns.GetValueOrDefault(key, key);

    public string CardLabel(string cardName) => string.Format(CreditLabel, cardName);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static ImportTexts Parse(string json) => JsonSerializer.Deserialize<ImportTexts>(json, Json)!;

    /// <summary>The texts embedded in this assembly, by language.</summary>
    public static IReadOnlyDictionary<string, ImportTexts> Embedded { get; } = LoadEmbedded();

    private static Dictionary<string, ImportTexts> LoadEmbedded()
    {
        var assembly = typeof(ImportTexts).Assembly;
        var result = new Dictionary<string, ImportTexts>(StringComparer.OrdinalIgnoreCase);
        foreach (var lang in Languages)
        {
            var resource = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith($"movimentos.{lang}.texts.json", StringComparison.Ordinal));
            if (resource is null)
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            result[lang] = Parse(reader.ReadToEnd());
        }

        return result;
    }

    /// <summary>Kenobi messages by language (<c>labels.{lang}.json</c>): translate template names like <c>labelOf</c>.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> EmbeddedLabels { get; } = LoadLabels();

    private static Dictionary<string, IReadOnlyDictionary<string, string>> LoadLabels()
    {
        var assembly = typeof(ImportTexts).Assembly;
        var result = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var lang in Languages)
        {
            var resource = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith($"labels.{lang}.json", StringComparison.Ordinal));
            if (resource is null)
            {
                result[lang] = new Dictionary<string, string>();
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(resource)!;
            result[lang] = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
        }

        return result;
    }

    /// <summary>The label of a stored name in a language: the translation of a template key, else the name itself.</summary>
    public static string Label(string name, string lang)
        => EmbeddedLabels.TryGetValue(lang, out var labels) && labels.TryGetValue(name, out var label) ? label : name;

    /// <summary><c>br</c>/<c>pt</c>/<c>pt-BR</c> → pt-BR, <c>es*</c> → es, <c>en*</c> → en; unknown → pt-BR.</summary>
    public static string NormalizeLanguage(string? value)
    {
        var lang = value?.Split(',')[0].Split(';')[0].Trim().ToLowerInvariant() ?? string.Empty;
        return lang switch
        {
            _ when lang.StartsWith("en", StringComparison.Ordinal) => "en",
            _ when lang.StartsWith("es", StringComparison.Ordinal) => "es",
            _ => "pt-BR",
        };
    }
}
