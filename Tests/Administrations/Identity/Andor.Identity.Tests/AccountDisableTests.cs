using Andor.Identity.Application;
using Andor.Identity.Domain;

namespace Andor.Identity.Tests;

public class AccountDisableTests
{
    [Fact]
    public async Task Cannot_disable_self()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());
        var admin = await AccountFixture.CreateAsync(service, "admin1", "Admin");

        var result = await service.DisableAsync(admin.Id, admin.Id, TestContext.Current.CancellationToken);

        result.Errors.Should().Equal(AccountErrors.CannotDisableSelf);
    }

    [Fact]
    public async Task Cannot_disable_the_last_active_administrator()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());
        var first = await AccountFixture.CreateAsync(service, "admin1", "Admin");
        var second = await AccountFixture.CreateAsync(service, "admin2", "Admin");

        (await service.DisableAsync(second.Id, first.Id, TestContext.Current.CancellationToken)).Succeeded.Should().BeTrue();
        var result = await service.DisableAsync(first.Id, second.Id, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(AccountOutcome.Conflict);
        result.Errors.Should().Equal(AccountErrors.LastActiveAdministrator);
    }

    [Fact]
    public async Task Disabling_rotates_the_security_stamp()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());
        var admin = await AccountFixture.CreateAsync(service, "admin1", "Admin");
        var user = await AccountFixture.CreateAsync(service, "maria");
        var stamp = user.SecurityStamp;

        await service.DisableAsync(user.Id, admin.Id, TestContext.Current.CancellationToken);

        user.Enabled.Should().BeFalse();
        user.SecurityStamp.Should().NotBe(stamp);
    }
}
