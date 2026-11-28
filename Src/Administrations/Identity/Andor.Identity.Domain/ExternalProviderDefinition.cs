namespace Andor.Identity.Domain;

/// <summary>
/// An OpenID Connect provider created in the administration portal. The client secret is stored only in its
/// protected (ASP.NET Core Data Protection) form and is never returned by any API. Providers defined in the
/// <c>ExternalProviders</c> configuration section are not stored here.
/// </summary>
public sealed class ExternalProviderDefinition
{
    public string Key { get; set; } = "";

    public string Name { get; set; } = "";

    public string Authority { get; set; } = "";

    public string ClientId { get; set; } = "";

    public string ProtectedClientSecret { get; set; } = "";

    public string GroupClaim { get; set; } = "groups";

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}
