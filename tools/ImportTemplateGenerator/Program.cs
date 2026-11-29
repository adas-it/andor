using Andor.Accounts.Infrastructure.Import;

// Base templates of "Importar movimentos": one .xlsx per language, built from movimentos.{lang}.texts.json.
var root = args.Length > 0 ? args[0] : FindRepoRoot();
var folder = Path.Combine(root, "Src", "Budget", "Andor.Accounts.Infrastructure", "Import", "Templates");

// Template names are i18n keys: keep a copy of the Kenobi messages next to the templates (labels.{lang}.json).
var locales = Path.Combine(root, "..", "kenobi", "src", "utils", "locales");
foreach (var (source, lang) in new[] { ("pt-br", "pt-BR"), ("en", "en"), ("es", "es") })
{
    var file = Path.Combine(locales, $"{source}.json");
    if (File.Exists(file))
    {
        var messages = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, System.Text.Json.JsonElement>>(File.ReadAllText(file))!
            .Where(kv => kv.Value.ValueKind == System.Text.Json.JsonValueKind.String)
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .ToDictionary(kv => kv.Key, kv => kv.Value.GetString());
        File.WriteAllText(Path.Combine(folder, $"labels.{lang}.json"), System.Text.Json.JsonSerializer.Serialize(messages,
            new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Console.WriteLine($"labels {lang}: {messages.Count}");
    }
}

foreach (var lang in ImportTexts.Languages)
{
    var textsPath = Path.Combine(folder, $"movimentos.{lang}.texts.json");
    var texts = ImportTexts.Parse(File.ReadAllText(textsPath));
    using var workbook = BaseTemplateBuilder.Build(texts);
    var output = Path.Combine(folder, $"movimentos.{lang}.xlsx");
    workbook.SaveAs(output);
    Console.WriteLine($"{lang}: {output}");
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Directory.Packages.props")))
    {
        dir = dir.Parent;
    }

    return dir?.FullName ?? Directory.GetCurrentDirectory();
}
