using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;

namespace Andor.Identity.Tests;

public class InitialPasswordTests
{
    private const string Ticket = "dGlja2V0LXZhbHVlLWZvci10ZXN0cy0xMjM0NTY3ODkw";

    private static async Task<ApplicationUser> ProvisionAsync(AppDbContext db, DateTime expiresAt, string ticket = Ticket)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "ana@example.test",
            Email = "ana@example.test",
            PasswordSetupTicketHash = PasswordSetupTicket.Hash(ticket),
            PasswordSetupTicketExpiresAt = expiresAt,
        };
        _ = user.AddMembership(IdentityGroups.Users, UserGroupSources.System, expiresAt);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    [Fact]
    public async Task Sets_the_password_clears_the_ticket_and_allows_sign_in()
    {
        var clock = AccountFixture.Clock();
        await using var db = AccountFixture.Database();
        var audit = AccountFixture.Audit(db, clock);
        var service = AccountFixture.Service(db, clock, audit: audit);
        var user = await ProvisionAsync(db, clock.GetUtcNow().UtcDateTime.AddMinutes(30));

        var result = await service.SetInitialPasswordAsync(user.Id, Ticket, AccountFixture.StrongPassword, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(InitialPasswordOutcome.Succeeded);
        user.PasswordSetupTicketHash.Should().BeNull();
        user.PasswordSetupTicketExpiresAt.Should().BeNull();
        user.PasswordHash.Should().NotBeNullOrEmpty();
        (await service.CheckPasswordAsync(user.UserName, AccountFixture.StrongPassword, TestContext.Current.CancellationToken)).Status
            .Should().Be(PasswordCheckStatus.Succeeded);
        db.AuditEntries.Should().Contain(entry => entry.Action == AuditActions.UserInitialPasswordSet);
    }

    [Fact]
    public async Task The_ticket_is_single_use()
    {
        var clock = AccountFixture.Clock();
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, clock);
        var user = await ProvisionAsync(db, clock.GetUtcNow().UtcDateTime.AddMinutes(30));
        await service.SetInitialPasswordAsync(user.Id, Ticket, AccountFixture.StrongPassword, TestContext.Current.CancellationToken);

        var second = await service.SetInitialPasswordAsync(user.Id, Ticket, "Another-Passw0rd!", TestContext.Current.CancellationToken);

        second.Outcome.Should().Be(InitialPasswordOutcome.InvalidTicket);
    }

    [Fact]
    public async Task Unknown_user_is_reported_as_provisioning_pending()
    {
        var clock = AccountFixture.Clock();
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, clock);

        var result = await service.SetInitialPasswordAsync(Guid.NewGuid(), Ticket, AccountFixture.StrongPassword, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(InitialPasswordOutcome.ProvisioningPending);
    }

    [Theory]
    [InlineData("wrong-ticket", 30)]
    [InlineData(Ticket, -1)]
    [InlineData("", 30)]
    [InlineData(null, 30)]
    public async Task Wrong_expired_or_missing_ticket_is_one_invalid_ticket_outcome(string? ticket, int expiresInMinutes)
    {
        var clock = AccountFixture.Clock();
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, clock);
        var user = await ProvisionAsync(db, clock.GetUtcNow().UtcDateTime.AddMinutes(expiresInMinutes));

        var result = await service.SetInitialPasswordAsync(user.Id, ticket, AccountFixture.StrongPassword, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(InitialPasswordOutcome.InvalidTicket);
        user.PasswordHash.Should().BeNull();
    }

    [Fact]
    public async Task Weak_password_is_rejected_and_the_ticket_kept_for_a_retry()
    {
        var clock = AccountFixture.Clock();
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, clock);
        var user = await ProvisionAsync(db, clock.GetUtcNow().UtcDateTime.AddMinutes(30));

        var result = await service.SetInitialPasswordAsync(user.Id, Ticket, "short", TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(InitialPasswordOutcome.WeakPassword);
        result.Errors.Should().Contain(AccountErrors.PasswordTooShort);
        user.PasswordSetupTicketHash.Should().NotBeNull();
        (await service.SetInitialPasswordAsync(user.Id, Ticket, AccountFixture.StrongPassword, TestContext.Current.CancellationToken)).Outcome
            .Should().Be(InitialPasswordOutcome.Succeeded);
    }

    [Fact]
    public async Task Account_without_password_cannot_sign_in()
    {
        var clock = AccountFixture.Clock();
        await using var db = AccountFixture.Database();
        var service = AccountFixture.Service(db, clock);
        var user = await ProvisionAsync(db, clock.GetUtcNow().UtcDateTime.AddMinutes(30));

        var (status, signedIn) = await service.CheckPasswordAsync(user.UserName, AccountFixture.StrongPassword, TestContext.Current.CancellationToken);

        status.Should().Be(PasswordCheckStatus.Failed);
        signedIn.Should().BeNull();
    }

    [Fact]
    public void Ticket_hash_is_lowercase_hex_sha256_and_compares_in_constant_time()
    {
        var hash = PasswordSetupTicket.Hash(Ticket);

        hash.Should().HaveLength(64).And.Be(hash.ToLowerInvariant());
        PasswordSetupTicket.Matches(Ticket, hash).Should().BeTrue();
        PasswordSetupTicket.Matches(Ticket, hash.ToUpperInvariant()).Should().BeTrue();
        PasswordSetupTicket.Matches(Ticket + "x", hash).Should().BeFalse();
        PasswordSetupTicket.Matches(Ticket, "not-hex").Should().BeFalse();
    }
}
