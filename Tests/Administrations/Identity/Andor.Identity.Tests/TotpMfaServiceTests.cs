using Andor.Identity.Application;
using Andor.Identity.Domain;

namespace Andor.Identity.Tests;

public class TotpMfaServiceTests
{
    private static (TotpMfaService Totp, ManualTimeProvider Clock, ApplicationUser User, MfaEnrollment Enrollment) Enroll()
    {
        var clock = AccountFixture.Clock();
        var totp = AccountFixture.Totp(clock);
        var user = new ApplicationUser { UserName = "admin" };
        var enrollment = totp.BeginEnrollment(user)!;
        return (totp, clock, user, enrollment);
    }

    [Fact]
    public void ComputeCode_matches_RFC6238_vector()
    {
        // RFC 6238 SHA-1 secret "12345678901234567890" in Base32; T=59 -> 94287082 (last 6 digits).
        TotpMfaService.ComputeCode("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", DateTimeOffset.FromUnixTimeSeconds(59))
            .Should().Be("287082");
    }

    [Fact]
    public void Enrollment_requires_a_valid_code_and_returns_recovery_codes()
    {
        var (totp, clock, user, enrollment) = Enroll();

        totp.CompleteEnrollment(user, "000000").Should().BeNull();
        var codes = totp.CompleteEnrollment(user, TotpMfaService.ComputeCode(enrollment.Secret, clock.Now));

        codes.Should().HaveCount(10);
        user.MfaEnabled.Should().BeTrue();
        user.MfaPendingSecret.Should().BeNull();
        enrollment.ProvisioningUri.Should().StartWith("otpauth://totp/Andor%3Aadmin?secret=");
    }

    [Fact]
    public void Verify_rejects_replay_of_an_accepted_step()
    {
        var (totp, clock, user, enrollment) = Enroll();
        totp.CompleteEnrollment(user, TotpMfaService.ComputeCode(enrollment.Secret, clock.Now));

        clock.Advance(TimeSpan.FromSeconds(30));
        var code = TotpMfaService.ComputeCode(enrollment.Secret, clock.Now);

        totp.Verify(user, code).Should().BeTrue();
        totp.Verify(user, code).Should().BeFalse();
    }

    [Fact]
    public void Recovery_codes_are_single_use()
    {
        var (totp, clock, user, enrollment) = Enroll();
        var codes = totp.CompleteEnrollment(user, TotpMfaService.ComputeCode(enrollment.Secret, clock.Now))!;

        totp.Verify(user, codes[0].ToLowerInvariant()).Should().BeTrue();
        totp.Verify(user, codes[0]).Should().BeFalse();
        totp.Verify(user, codes[1]).Should().BeTrue();
    }

    [Fact]
    public void Reset_clears_the_enrollment()
    {
        var (totp, clock, user, enrollment) = Enroll();
        totp.CompleteEnrollment(user, TotpMfaService.ComputeCode(enrollment.Secret, clock.Now));

        TotpMfaService.Reset(user);

        user.MfaEnabled.Should().BeFalse();
        user.MfaRecoveryCodesJson.Should().BeNull();
        totp.BeginEnrollment(user).Should().NotBeNull();
    }
}
