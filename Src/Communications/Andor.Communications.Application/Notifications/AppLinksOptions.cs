namespace Andor.Communications.Application.Notifications;

/// <summary>
/// The web app (Kenobi) address that every template can use as <c>&lt;app_url&gt;</c>, for links such as the
/// privacy policy or the dashboard. Bound from <c>App:PublicUrl</c> ("App__PublicUrl" per environment), as in
/// Accounts and Subscriptions.
/// </summary>
public class AppLinksOptions
{
    public const string Section = "App";

    /// <summary>The template value that receives <see cref="PublicUrl"/>.</summary>
    public const string AppUrlKey = "<app_url>";

    /// <summary>The recipient's token in the unsubscribe link; empty for an address that is not a user.</summary>
    public const string UnsubscribeTokenKey = "<unsubscribe_token>";

    /// <summary>Production's address until a custom domain is set through <c>App__PublicUrl</c>.</summary>
    public string PublicUrl { get; set; } = "https://ambitious-ocean-0dab11003.7.azurestaticapps.net";
}
