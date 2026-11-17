namespace Andor.Identity.Application;

/// <summary>Optional overrides bound from <c>Identity:BootstrapAdministrator</c>; every value has a working default.</summary>
public sealed record BootstrapAdministrator(
    string? UserName = null, string? Password = null, string? FullName = null, string? Email = null, string? Group = null)
{
    public const string SectionName = "Identity:BootstrapAdministrator";
    public const string DefaultUserName = "Admin";
    public const string DefaultPassword = "changeme";
}
