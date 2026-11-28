namespace Andor.ConfigVault.Domain;

/// <summary>Who performed a vault operation. Recorded in every audit event; never a secret.</summary>
/// <param name="Id">Identity subject (user id) or the credential id of a service.</param>
/// <param name="Name">Display name of the user, or the service id.</param>
/// <param name="Type"><see cref="User"/>, <see cref="Service"/> or <see cref="Installer"/>.</param>
public sealed record VaultActor(string Id, string Name, string Type)
{
    public const string User = "user";
    public const string Service = "service";
    public const string Installer = "installer";

    public static VaultActor LocalInstaller { get; } = new("local-installer", "local-installer", Installer);

    /// <summary>Best-effort user id for <see cref="Andor.Foundation.Domain.Events.DomainEvent.UserId"/>.</summary>
    public Guid UserId => Guid.TryParse(Id, out var id) ? id : Guid.Empty;
}
