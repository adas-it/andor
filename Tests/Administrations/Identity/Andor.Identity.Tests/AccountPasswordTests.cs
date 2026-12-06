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

        (await service.ChangeOwnPasswordAsync(user, AccountFixture.StrongPassword, "Second-Passw0rd!", false, TestContext.Current.CancellationToken))
            .Succeeded.Should().BeTrue();
        var result = await service.ChangeOwnPasswordAsync(user, "Second-Passw0rd!", AccountFixture.StrongPassword, false, TestContext.Current.CancellationToken);

        result.Errors.Should().Equal(AccountErrors.PasswordReused);
    }

    [Fact]
    public async Task Voluntary_change_requires_the_current_password()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());
        var user = await AccountFixture.CreateAsync(service, "maria");

        var result = await service.ChangeOwnPasswordAsync(user, "wrong", "Second-Passw0rd!", false, TestContext.Current.CancellationToken);

        result.Errors.Should().Equal(AccountErrors.CurrentPasswordIncorrect);
    }

    [Fact]
    public async Task Admin_reset_sets_must_change_password_and_rotates_stamp()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());
        var user = await AccountFixture.CreateAsync(service, "maria");
        var stamp = user.SecurityStamp;

        (await service.ResetPasswordAsync(user.Id, "Temporary-Passw0rd!", true, TestContext.Current.CancellationToken)).Succeeded.Should().BeTrue();

        user.MustChangePassword.Should().BeTrue();
        user.SecurityStamp.Should().NotBe(stamp);
        (await service.CheckPasswordAsync("maria", "Temporary-Passw0rd!", TestContext.Current.CancellationToken)).Status.Should().Be(PasswordCheckStatus.Succeeded);
    }

    [Fact]
    public async Task Create_rejects_unknown_group_and_duplicate_user_name()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());
        await AccountFixture.CreateAsync(service, "maria");

        var (unknownGroup, _) = await service.CreateUserAsync("x", "joao", "j@x.test", null, "Hackers", AccountFixture.StrongPassword, true, false, TestContext.Current.CancellationToken);
        var (duplicate, _) = await service.CreateUserAsync("x", "maria", "m@x.test", null, IdentityGroups.Users,AccountFixture.StrongPassword, true, false, TestContext.Current.CancellationToken);

        unknownGroup.Errors.Should().Equal(AccountErrors.InvalidGroup);
        duplicate.Errors.Should().Equal(AccountErrors.UserNameTaken);
    }
}
