namespace Andor.Communications.Application.Channels;

internal static class TemplateRendering
{
    public static string Render(string text, IReadOnlyDictionary<string, string>? values)
    {
        if (values is null || values.Count == 0)
        {
            return text;
        }

        foreach (var (key, value) in values)
        {
            text = text.Replace(key, value);
        }

        return text;
    }
}
