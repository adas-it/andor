namespace Andor.ComponentTests.Common;

/// <summary>
/// Identity impersonated by <see cref="TestAuthHandler"/>. The default user is a member of "Admin", the single
/// administrator group.
/// </summary>
public sealed record TestUser(Guid Id, string Group, string Tenant = "TenantA")
{
    public static TestUser Default { get; } = new(Guid.Parse("11111111-1111-1111-1111-111111111111"), "Admin");
}
