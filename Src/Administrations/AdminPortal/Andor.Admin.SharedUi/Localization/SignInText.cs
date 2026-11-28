using System.Globalization;
using Microsoft.Extensions.Localization;

namespace Andor.Admin.SharedUi.Localization;

public sealed class SignInText(IStringLocalizer<SignInResources> localizer)
{
    public string Language { get; private set; } = "en";
    public event Action? Changed;

    public void SetLanguage(string language)
    {
        if (language is not ("en" or "pt-BR" or "de"))
            throw new ArgumentOutOfRangeException(nameof(language), language, "Unsupported language.");
        Language = language;
        Changed?.Invoke();
    }

    public string this[string key, params object[] arguments]
    {
        get
        {
            // Select resources per circuit, without changing another user's culture.
            var previous = CultureInfo.CurrentUICulture;
            var previousCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(Language);
                CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture;
                return localizer[key, arguments];
            }
            finally
            {
                CultureInfo.CurrentUICulture = previous;
                CultureInfo.CurrentCulture = previousCulture;
            }
        }
    }
}
