namespace Andor.Communications.RestApi;

/// <summary>Authorization policy names and OAuth2 scopes used by the notification endpoints.</summary>
public static class CommunicationPolicies
{
    /// <summary>Service-to-service sends: scope <see cref="WriteScope"/> or <see cref="AdminScope"/>.</summary>
    public const string Send = "communications.send";

    /// <summary>Administration portal: scope <see cref="AdminScope"/> plus an administrator role.</summary>
    public const string Admin = "communications.admin";

    public const string WriteScope = "communications.write";

    public const string AdminScope = "communications.admin";
}
