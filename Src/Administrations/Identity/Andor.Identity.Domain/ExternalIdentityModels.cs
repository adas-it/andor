namespace Andor.Identity.Domain;

/// <summary>Whether sign-in through a configured external provider is enabled. Providers start disabled.</summary>
public sealed class ExternalProviderState
{
    public string Provider { get; set; } = "";

    public bool Enabled { get; set; }
}

/// <summary>Maps a group claimed by an external provider to an Andor group. The lowest priority number wins.</summary>
public sealed class ExternalGroupMapping
{
    public Guid Id { get; set; }

    public string Provider { get; set; } = "";

    public string ExternalGroup { get; set; } = "";

    public string AndorGroup { get; set; } = "";

    public int Priority { get; set; }
}
