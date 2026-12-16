using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Andor.Identity.Tests;

public class PasswordResetTests
{
    private const string NewPassword = "An0ther-Passw0rd!";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("ana")]
    [InlineData(" ana@example.test ")]
    public async Task The_ticket_of_the_e_mail_sets_a_new_password_once(string typed)
    {
        var clock = AccountFixture.Clock();
        using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock, audit: AccountFixture.Audit(db, clock));
        var user = await AccountFixture.CreateAsync(accounts, "ana");
        var stamp = user.SecurityStamp;

        var request = await accounts.CreatePasswordResetAsync(typed, Ct);

        request.Should().NotBeNull();
        user.PasswordResetTicketHash.Should().NotBe(request!.Value.Ticket);
        (await accounts.RecoverPasswordAsync(user.Id, request.Value.Ticket, NewPassword, Ct)).Succeeded.Should().BeTrue();
        user.SecurityStamp.Should().NotBe(stamp);
        (await accounts.CheckPasswordAsync("ana", NewPassword, Ct)).Status.Should().Be(PasswordCheckStatus.Succeeded);
        (await accounts.RecoverPasswordAsync(user.Id, request.Value.Ticket, "Third-Passw0rd!", Ct)).Outcome.Should().Be(AccountOutcome.NotFound);
        db.AuditEntries.Should().Contain(entry => entry.Action == AuditActions.UserPasswordRecovered);
    }

    [Fact]
    public async Task Unknown_disabled_and_repeated_requests_send_nothing()
    {
        var clock = AccountFixture.Clock();
        using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock);
        var user = await AccountFixture.CreateAsync(accounts, "ana");

        (await accounts.CreatePasswordResetAsync("nobody", Ct)).Should().BeNull();
        (await accounts.CreatePasswordResetAsync(null, Ct)).Should().BeNull();
        (await accounts.CreatePasswordResetAsync("ana", Ct)).Should().NotBeNull();
        (await accounts.CreatePasswordResetAsync("ana", Ct)).Should().BeNull();
        clock.Advance(AccountService.PasswordResetCooldown + TimeSpan.FromSeconds(1));
        (await accounts.CreatePasswordResetAsync("ana", Ct)).Should().NotBeNull();

        clock.Advance(TimeSpan.FromMinutes(5));
        user.Enabled = false;
        await accounts.SaveAsync(Ct);
        (await accounts.CreatePasswordResetAsync("ana", Ct)).Should().BeNull();
    }

    [Fact]
    public async Task Expired_or_wrong_tickets_and_weak_passwords_are_refused()
    {
        var clock = AccountFixture.Clock();
        using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock);
        var user = await AccountFixture.CreateAsync(accounts, "ana");
        var ticket = (await accounts.CreatePasswordResetAsync("ana", Ct))!.Value.Ticket;

        (await accounts.RecoverPasswordAsync(user.Id, "wrong", NewPassword, Ct)).Outcome.Should().Be(AccountOutcome.NotFound);
        (await accounts.RecoverPasswordAsync(user.Id, ticket, "weak", Ct)).Outcome.Should().Be(AccountOutcome.Invalid);
        clock.Advance(AccountService.PasswordResetLifetime);
        (await accounts.RecoverPasswordAsync(user.Id, ticket, NewPassword, Ct)).Outcome.Should().Be(AccountOutcome.NotFound);
    }

    [Fact]
    public async Task A_person_deactivates_their_own_sign_in_but_an_administrator_cannot()
    {
        var clock = AccountFixture.Clock();
        using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock, audit: AccountFixture.Audit(db, clock));
        var user = await AccountFixture.CreateAsync(accounts, "ana");
        var admin = await AccountFixture.CreateAsync(accounts, "root", IdentityGroups.Admin);
        var controller = new Andor.Identity.RestApi.Controllers.OwnAccountController(accounts, mfa: null!, clock);

        (await Deactivate(controller, admin.Id.ToString())).Should().Be(403);
        (await Deactivate(controller, "a-service-client")).Should().Be(404);
        (await Deactivate(controller, Guid.NewGuid().ToString())).Should().Be(404);
        (await Deactivate(controller, user.Id.ToString())).Should().Be(204);

        user.Enabled.Should().BeFalse();
        (await accounts.CheckPasswordAsync("ana", AccountFixture.StrongPassword, Ct)).Status.Should().Be(PasswordCheckStatus.Failed);
        db.AuditEntries.Should().Contain(entry => entry.Action == AuditActions.UserDisabled);
    }

    private static async Task<int> Deactivate(Andor.Identity.RestApi.Controllers.OwnAccountController controller, string subject)
    {
        controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
            {
                User = new System.Security.Claims.ClaimsPrincipal(
                    new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim("sub", subject)], "token")),
            },
        };
        var result = await controller.Deactivate(Ct);
        return ((Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult)result).StatusCode!.Value;
    }

    [Fact]
    public async Task The_sender_stays_off_until_configured_and_builds_the_link_from_the_configured_address()
    {
        await using var sender = new PasswordResetSender(new ConfigurationBuilder().Build(), NullLogger<PasswordResetSender>.Instance);
        sender.IsAvailable.Should().BeFalse();
        sender.Send(Guid.NewGuid(), "ana@example.test", "Ana", "ticket", "pt-BR");

        var id = Guid.NewGuid();
        var request = PasswordResetSender.Request("https://login.example.test", id, "ana@example.test", "<Ana>", "abc", "es-ES,en;q=0.8");

        request.Type.Should().Be("password_reset");
        request.ContentLanguage.Should().Be("es");
        request.Values!["<link>"].Should().Be($"https://login.example.test/account/reset-password?user={id:D}&ticket=abc");
        request.Values["<name>"].Should().Be("<Ana>");
        PasswordResetSender.Request("https://login.example.test", id, "ana@example.test", "Ana", "abc", "en", "kenobi").Values!["<link>"]
            .Should().Be($"https://login.example.test/account/reset-password?user={id:D}&ticket=abc&client=kenobi");
        PasswordResetSender.Language("pt-BR").Should().Be("br");
        PasswordResetSender.Language(null).Should().Be("en");
    }
}
