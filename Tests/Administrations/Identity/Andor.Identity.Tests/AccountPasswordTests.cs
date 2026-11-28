using Andor.Identity.Application;
using Andor.Identity.Domain;

namespace Andor.Identity.Tests;

public class AccountPasswordTests
{
    [Fact]
    public async Task Rejects_reuse_of_recent_passwords()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());
        var user = await AccountFixture.CreateAsync(service, "maria");

        (await service.ChangeOwnPasswordAsync(user, AccountFixture.StrongPassword, "Second-Passw0rd!", false, default))
            .Succeeded.Should().BeTrue();
        var result = await service.ChangeOwnPasswordAsync(user, "Second-Passw0rd!", AccountFixture.StrongPassword, false, default);

        result.Errors.Should().Equal(AccountErrors.PasswordReused);
    }

    [Fact]
    public async Task Voluntary_change_requires_the_current_password()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());
        var user = await AccountFixture.CreateAsync(service, "maria");

        var result = await service.ChangeOwnPasswordAsync(user, "wrong", "Second-Passw0rd!", false, default);

        result.Errors.Should().Equal(AccountErrors.CurrentPasswordIncorrect);
    }

    [Fact]
    public async Task Admin_reset_sets_must_change_password_and_rotates_stamp()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());
        var user = await AccountFixture.CreateAsync(service, "maria");
        var stamp = user.SecurityStamp;

        (await service.ResetPasswordAsync(user.Id, "Temporary-Passw0rd!", true, default)).Succeeded.Should().BeTrue();

        user.MustChangePassword.Should().BeTrue();
        user.SecurityStamp.Should().NotBe(stamp);
        (await service.CheckPasswordAsync("maria", "Temporary-Passw0rd!", default)).Status.Should().Be(PasswordCheckStatus.Succeeded);
    }

    [Fact]
    public async Task Create_rejects_unknown_group_and_duplicate_user_name()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());
        await AccountFixture.CreateAsync(service, "maria");

        var (unknownGroup, _) = await service.CreateUserAsync("x", "joao", "j@x.test", null, "Hackers", AccountFixture.StrongPassword, true, false, default);
        var (duplicate, _) = await service.CreateUserAsync("x", "maria", "m@x.test", null, IdentityGroups.Users,AccountFixture.StrongPassword, true, false, default);

        unknownGroup.Errors.Should().Equal(AccountErrors.InvalidGroup);
        duplicate.Errors.Should().Equal(AccountErrors.UserNameTaken);
    }
}
