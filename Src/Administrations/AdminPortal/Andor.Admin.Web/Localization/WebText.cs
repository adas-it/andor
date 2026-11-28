using System.Globalization;
using Andor.Admin.SharedUi.Localization;
using Microsoft.Extensions.Localization;

namespace Andor.Admin.Web.Localization;

public sealed class WebText : IDisposable
{
    private readonly IStringLocalizer<UsersText> localizer;
    private readonly SignInText language;

    public WebText(IStringLocalizer<UsersText> localizer, SignInText language)
    {
        this.localizer = localizer;
        this.language = language;
        language.Changed += OnLanguageChanged;
    }

    public event Action? Changed;

    public LocalizedString this[string key, params object[] arguments]
    {
        get
        {
            var previousUiCulture = CultureInfo.CurrentUICulture;
            var previousCulture = CultureInfo.CurrentCulture;
            try
            {
                var culture = CultureInfo.GetCultureInfo(language.Language);
                CultureInfo.CurrentUICulture = culture;
                CultureInfo.CurrentCulture = culture;
                return localizer[key, arguments];
            }
            finally
            {
                CultureInfo.CurrentUICulture = previousUiCulture;
                CultureInfo.CurrentCulture = previousCulture;
            }
        }
    }

    public string Get(string key, params object[] arguments) => this[key, arguments].Value;

    public string Language => language.Language;

    public void Dispose() => language.Changed -= OnLanguageChanged;

    private void OnLanguageChanged() => Changed?.Invoke();
}
