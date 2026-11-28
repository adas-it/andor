using Andor.Identity.Application;
using Andor.Identity.Domain;

namespace Andor.Identity.Tests;

public class BootstrapAdministratorTests
{
    [Fact]
    public async Task Creates_default_Admin_that_must_change_password_and_enroll_mfa()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());

        var (result, user) = await service.EnsureBootstrapAdministratorAsync(null, default);

        result.Succeeded.Should().BeTrue(string.Join(",", result.Errors));
        user!.UserName.Should().Be("Admin");
        user.GroupNames.Should().BeEquivalentTo([IdentityGroups.Users, IdentityGroups.Admin]);
        user.MustChangePassword.Should().BeTrue();
        service.Options.IsMfaRequired(user).Should().BeTrue();
        (await service.CheckPasswordAsync("Admin", "changeme", default)).Status.Should().Be(PasswordCheckStatus.Succeeded);
    }

    [Fact]
    public async Task Is_not_created_when_an_administrator_exists()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());
        await AccountFixture.CreateAsync(service, "existing", "Admin");

        var (result, user) = await service.EnsureBootstrapAdministratorAsync(null, default);

        result.Succeeded.Should().BeTrue();
        user.Should().BeNull();
        db.Users.Should().ContainSingle();
    }

    [Fact]
    public async Task Forced_password_change_still_enforces_the_policy()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());
        var (_, admin) = await service.EnsureBootstrapAdministratorAsync(null, default);

        var rejected = await service.ChangeOwnPasswordAsync(admin!, null, "changeme", forced: true, default);
        var accepted = await service.ChangeOwnPasswordAsync(admin!, null, AccountFixture.StrongPassword, forced: true, default);

        rejected.Outcome.Should().Be(AccountOutcome.Invalid);
        accepted.Succeeded.Should().BeTrue(string.Join(",", accepted.Errors));
        admin!.MustChangePassword.Should().BeFalse();
    }

    [Fact]
    public async Task Admin_created_users_still_enforce_the_policy()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());

        var (result, _) = await service.CreateUserAsync(
            "Weak", "weak", "weak@example.test", null, IdentityGroups.Users, "changeme",
            enabled: true, mustChangePassword: true, default);

        result.Outcome.Should().Be(AccountOutcome.Invalid);
    }
}
