using Andor.Identity.Domain;

namespace Andor.Identity.Tests;

public sealed class ApplicationUserGroupTests
{
    private static readonly DateTime Now = new(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("Admin")]
    [InlineData("admin")]
    [InlineData("ADMIN")]
    public void IsInGroup_MatchesThePrimaryGroupIgnoringCase(string group)
    {
        var user = new ApplicationUser { UserName = "ana", Group = "Admin" };

        user.IsInGroup(group).Should().BeTrue();
    }

    [Fact]
    public void IsInGroup_MatchesAMembershipIgnoringCase()
    {
        var user = new ApplicationUser { UserName = "ana", Group = IdentityGroups.Users };
        user.AddMembership("Operators", "manual", Now).Should().BeTrue();

        user.IsInGroup("operators").Should().BeTrue();
        user.IsInGroup(IdentityGroups.Users.ToUpperInvariant()).Should().BeTrue();
    }

    [Fact]
    public void IsInGroup_IsFalseForAGroupTheUserDoesNotBelongTo()
    {
        var user = new ApplicationUser { UserName = "ana", Group = IdentityGroups.Users };

        user.IsInGroup("Admin").Should().BeFalse();
    }
}
