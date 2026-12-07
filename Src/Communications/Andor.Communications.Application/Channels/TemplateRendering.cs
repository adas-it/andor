using System.Net;

namespace Andor.Communications.Application.Channels;

internal static class TemplateRendering
{
    /// <param name="html">
    /// The text is the HTML of an e-mail: values are what people typed (names, messages) and are encoded, so they can
    /// never add markup or links of their own. Line breaks of a value become &lt;br&gt;.
    /// </param>
    public static string Render(string text, IReadOnlyDictionary<string, string>? values, bool html = false)
    {
        if (values is null || values.Count == 0)
        {
            return text;
        }

        foreach (var (key, value) in values)
        {
            text = text.Replace(key, html ? WebUtility.HtmlEncode(value).ReplaceLineEndings("<br>") : value);
        }

        return text;
    }
}
