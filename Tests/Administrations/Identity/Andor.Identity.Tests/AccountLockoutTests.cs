using Andor.Identity.Application;
using Andor.Identity.Domain;

namespace Andor.Identity.Tests;

public class AccountLockoutTests
{
    [Fact]
    public async Task Locks_after_max_failures_and_rejects_correct_password_while_locked()
    {
        var clock = AccountFixture.Clock();
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, clock, AccountFixture.Options(o => o.Lockout = new() { MaxFailedAttempts = 3, DurationMinutes = 15 }));
        await AccountFixture.CreateAsync(service, "maria");

        for (var i = 0; i < 2; i++)
            (await service.CheckPasswordAsync("maria", "wrong", TestContext.Current.CancellationToken)).Status.Should().Be(PasswordCheckStatus.Failed);
        (await service.CheckPasswordAsync("maria", "wrong", TestContext.Current.CancellationToken)).Status.Should().Be(PasswordCheckStatus.LockedOut);
        (await service.CheckPasswordAsync("maria", AccountFixture.StrongPassword, TestContext.Current.CancellationToken)).Status.Should().Be(PasswordCheckStatus.LockedOut);

        clock.Advance(TimeSpan.FromMinutes(16));
        (await service.CheckPasswordAsync("maria", AccountFixture.StrongPassword, TestContext.Current.CancellationToken)).Status.Should().Be(PasswordCheckStatus.Succeeded);
    }

    [Fact]
    public async Task Unlock_clears_lockout()
    {
        var clock = AccountFixture.Clock();
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, clock, AccountFixture.Options(o => o.Lockout = new() { MaxFailedAttempts = 1 }));
        var user = await AccountFixture.CreateAsync(service, "maria");
        await service.CheckPasswordAsync("maria", "wrong", TestContext.Current.CancellationToken);

        (await service.UnlockAsync(user.Id, TestContext.Current.CancellationToken)).Succeeded.Should().BeTrue();

        (await service.CheckPasswordAsync("maria", AccountFixture.StrongPassword, TestContext.Current.CancellationToken)).Status.Should().Be(PasswordCheckStatus.Succeeded);
    }

    [Fact]
    public async Task Disabled_and_unknown_accounts_fail_like_a_wrong_password()
    {
        var clock = AccountFixture.Clock();
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, clock);
        await AccountFixture.CreateAsync(service, "admin1", "Admin");
        var user = await AccountFixture.CreateAsync(service, "maria");
        (await service.DisableAsync(user.Id, Guid.NewGuid(), TestContext.Current.CancellationToken)).Succeeded.Should().BeTrue();

        (await service.CheckPasswordAsync("maria", AccountFixture.StrongPassword, TestContext.Current.CancellationToken)).Status.Should().Be(PasswordCheckStatus.Failed);
        (await service.CheckPasswordAsync("nobody", AccountFixture.StrongPassword, TestContext.Current.CancellationToken)).Status.Should().Be(PasswordCheckStatus.Failed);
    }
}
