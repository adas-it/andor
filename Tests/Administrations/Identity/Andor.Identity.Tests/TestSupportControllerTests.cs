using Andor.Identity.RestApi.Controllers;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Identity.Tests;

/// <summary>Test-support endpoint that disables an e2e user (work item #105).</summary>
public class TestSupportControllerTests
{
    [Fact]
    public async Task Disables_a_test_user_by_email()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());
        var user = await AccountFixture.CreateAsync(service, "e2e+run1-1@familybudget.test");

        var result = await new TestSupportController(service).DisableUser("e2e+run1-1@familybudget.test", TestContext.Current.CancellationToken);

        result.Should().BeOfType<NoContentResult>();
        user.Enabled.Should().BeFalse();
    }

    [Fact]
    public async Task Never_touches_users_outside_the_test_domain()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());
        var user = await AccountFixture.CreateAsync(service, "maria@example.com");

        var result = await new TestSupportController(service).DisableUser("maria@example.com", TestContext.Current.CancellationToken);

        result.Should().BeOfType<BadRequestResult>();
        user.Enabled.Should().BeTrue();
    }

    [Fact]
    public async Task Unknown_test_user_is_not_found()
    {
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, AccountFixture.Clock());

        var result = await new TestSupportController(service).DisableUser("e2e+nobody@familybudget.test", TestContext.Current.CancellationToken);

        result.Should().BeOfType<NotFoundResult>();
    }
}
