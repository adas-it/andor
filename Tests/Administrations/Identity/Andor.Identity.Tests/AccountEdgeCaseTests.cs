using Andor.Identity.Application;
using Andor.Identity.Domain;
using Microsoft.AspNetCore.Identity;
using Moq;

namespace Andor.Identity.Tests;

/// <summary>Edge cases of the credential and MFA services that the sign-in journeys do not reach.</summary>
public sealed class AccountEdgeCaseTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_password_hashed_with_an_outdated_algorithm_is_rehashed_at_sign_in()
    {
        var clock = AccountFixture.Clock();
        await using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var hasher = new Mock<IPasswordHasher<ApplicationUser>>();
        hasher.Setup(item => item.HashPassword(It.IsAny<ApplicationUser>(), It.IsAny<string>())).Returns("hash-v1");
        hasher.Setup(item => item.VerifyHashedPassword(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()))
            .Returns(PasswordVerificationResult.Success);
        var accounts = new AccountService(db, hasher.Object, Microsoft.Extensions.Options.Options.Create(AccountFixture.Options()), clock);
        var user = await AccountFixture.CreateAsync(accounts, "ana");
        hasher.Setup(item => item.VerifyHashedPassword(It.IsAny<ApplicationUser>(), "hash-v1", AccountFixture.StrongPassword))
            .Returns(PasswordVerificationResult.SuccessRehashNeeded);
        hasher.Setup(item => item.HashPassword(It.IsAny<ApplicationUser>(), AccountFixture.StrongPassword)).Returns("hash-v2");

        var (status, signedIn) = await accounts.CheckPasswordAsync("ana", AccountFixture.StrongPassword, Ct);

        status.Should().Be(PasswordCheckStatus.Succeeded);
        signedIn!.Id.Should().Be(user.Id);
        user.PasswordHash.Should().Be("hash-v2");
    }

    [Fact]
    public async Task Disabling_an_account_that_is_already_disabled_changes_nothing()
    {
        var clock = AccountFixture.Clock();
        await using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock);
        var user = await AccountFixture.CreateAsync(accounts, "ana");
        await accounts.DisableAsync(user.Id, Guid.NewGuid(), Ct);
        var stamp = user.SecurityStamp;

        var again = await accounts.DisableAsync(user.Id, Guid.NewGuid(), Ct);

        again.Succeeded.Should().BeTrue();
        user.SecurityStamp.Should().Be(stamp);
    }

    [Fact]
    public async Task Enabling_or_unlocking_an_unknown_account_is_not_found()
    {
        var clock = AccountFixture.Clock();
        await using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock);

        (await accounts.EnableAsync(Guid.NewGuid(), Ct)).Outcome.Should().Be(AccountOutcome.NotFound);
        (await accounts.UnlockAsync(Guid.NewGuid(), Ct)).Outcome.Should().Be(AccountOutcome.NotFound);
        (await accounts.ResetMfaAsync(Guid.NewGuid(), Ct)).Outcome.Should().Be(AccountOutcome.NotFound);
    }

    [Fact]
    public async Task The_MFA_of_an_external_account_cannot_be_reset_here()
    {
        var clock = AccountFixture.Clock();
        await using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock);
        var user = await AccountFixture.CreateAsync(accounts, "ext");
        user.ExternalKey = "key";
        await db.SaveChangesAsync(Ct);

        var result = await accounts.ResetMfaAsync(user.Id, Ct);

        result.Outcome.Should().Be(AccountOutcome.Conflict);
        result.Errors.Should().Contain(AccountErrors.ExternalAccount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    public void A_ticket_that_is_missing_or_not_a_hash_never_matches(string? stored)
    {
        PasswordSetupTicket.Matches("ticket", stored).Should().BeFalse();
    }

    [Fact]
    public void A_stored_hash_that_is_not_hexadecimal_never_matches()
    {
        PasswordSetupTicket.Matches("ticket", new string('z', 64)).Should().BeFalse();
        PasswordSetupTicket.Matches(new string('a', 257), PasswordSetupTicket.Hash("ticket")).Should().BeFalse();
        PasswordSetupTicket.Matches("ticket", PasswordSetupTicket.Hash("ticket")).Should().BeTrue();
    }

    [Fact]
    public void Enrollment_cannot_start_again_once_MFA_is_enabled_and_a_secret_that_is_not_Base32_is_rejected()
    {
        var clock = AccountFixture.Clock();
        var mfa = AccountFixture.Totp(clock);
        var user = new ApplicationUser { UserName = "ana" };
        var secret = mfa.BeginEnrollment(user)!.Secret;
        mfa.CompleteEnrollment(user, TotpMfaService.ComputeCode(secret, clock.Now)).Should().NotBeNull();

        mfa.BeginEnrollment(user).Should().BeNull();
        mfa.GetPendingEnrollment(user).Should().BeNull();
        mfa.CompleteEnrollment(user, "123456").Should().BeNull();
        new Func<string>(() => TotpMfaService.ComputeCode("not base32!", clock.Now)).Should().Throw<FormatException>();
    }

    [Fact]
    public void Verifying_without_an_enrollment_fails()
    {
        var mfa = AccountFixture.Totp(AccountFixture.Clock());

        mfa.Verify(new ApplicationUser { UserName = "ana" }, "123456").Should().BeFalse();
    }
}
