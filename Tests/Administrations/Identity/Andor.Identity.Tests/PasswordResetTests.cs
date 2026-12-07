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
        (await accounts.ResetPasswordAsync(user.Id, request.Value.Ticket, NewPassword, Ct)).Succeeded.Should().BeTrue();
        user.SecurityStamp.Should().NotBe(stamp);
        (await accounts.CheckPasswordAsync("ana", NewPassword, Ct)).Status.Should().Be(PasswordCheckStatus.Succeeded);
        (await accounts.ResetPasswordAsync(user.Id, request.Value.Ticket, "Third-Passw0rd!", Ct)).Outcome.Should().Be(AccountOutcome.NotFound);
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

        (await accounts.ResetPasswordAsync(user.Id, "wrong", NewPassword, Ct)).Outcome.Should().Be(AccountOutcome.NotFound);
        (await accounts.ResetPasswordAsync(user.Id, ticket, "weak", Ct)).Outcome.Should().Be(AccountOutcome.Invalid);
        clock.Advance(AccountService.PasswordResetLifetime);
        (await accounts.ResetPasswordAsync(user.Id, ticket, NewPassword, Ct)).Outcome.Should().Be(AccountOutcome.NotFound);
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
        request.Values["<name>"].Should().Be("&lt;Ana&gt;");
        PasswordResetSender.Language("pt-BR").Should().Be("br");
        PasswordResetSender.Language(null).Should().Be("en");
    }
}
