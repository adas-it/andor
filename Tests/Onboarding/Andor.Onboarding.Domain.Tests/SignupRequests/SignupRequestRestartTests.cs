using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Onboarding.Domain.Errors;
using Andor.Onboarding.Domain.Events;
using Andor.TestsUtil;
using Moq;

namespace Andor.Onboarding.Domain.Tests.SignupRequests;

public class SignupRequestRestartTests
{
    [Fact]
    public async Task Restart_RefreshesNameAndLanguageAndRaisesANewCodeEvent()
    {
        var validator = SignupRequestFixture.CreateDefaultValidator();
        var (_, signupRequest) = await SignupRequestFixture.CreateValidSignupRequestAsync(validator, cancellationToken: TestContext.Current.CancellationToken);
        var newName = GeneralFixture.GetValidName();

        var result = await signupRequest!.RestartAsync(newName, "br", validator.Object, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        signupRequest.Name.Should().Be(newName);
        signupRequest.PreferredLanguage.Should().Be("br");
        var events = signupRequest.Events.OfType<SignupCodeGenerated>().ToList();
        events.Should().HaveCount(2);
        events[^1].Code.Should().Be(signupRequest.VerificationCode.Value);
        events[^1].PreferredLanguage.Should().Be("br");
    }

    [Fact]
    public async Task Restart_WhenValidationFails_ReturnsFailureWithoutANewEvent()
    {
        var (_, signupRequest) = await SignupRequestFixture.CreateValidSignupRequestAsync(cancellationToken: TestContext.Current.CancellationToken);
        var failing = SignupRequestFixture.CreateFailingValidator([new Notification("Email", "invalid", CommonErrorCodes.Validation)]);

        var result = await signupRequest!.RestartAsync(GeneralFixture.GetValidName(), "en", failing.Object, TestContext.Current.CancellationToken);

        result.IsFailure.Should().BeTrue();
        signupRequest.Events.OfType<SignupCodeGenerated>().Should().ContainSingle();
    }

    [Fact]
    public async Task Restart_WhenAlreadyVerified_IsRejectedAndKeepsTheData()
    {
        var validator = SignupRequestFixture.CreateDefaultValidator();
        var (_, signupRequest) = await SignupRequestFixture.CreateValidSignupRequestAsync(validator, cancellationToken: TestContext.Current.CancellationToken);
        var code = signupRequest!.VerificationCode;
        _ = signupRequest.Verify(code, Guid.NewGuid(), "hash", DateTime.UtcNow.AddMinutes(30), "en", true, true, true);

        var result = await signupRequest.RestartAsync(GeneralFixture.GetValidName(), "br", validator.Object, TestContext.Current.CancellationToken);

        result.IsFailure.Should().BeTrue();
        result.Errors.Should().Contain(e => e.Error.Equals(SignupErrorCodes.AlreadyVerified));
        signupRequest.VerificationCode.Should().Be(code);
        signupRequest.PreferredLanguage.Should().Be("en");
    }

    private static Foundation.Domain.ValuesObjects.DomainResult Verify(SignupRequest signupRequest, string code, DateTime? utcNow = null)
    {
        signupRequest.ResetNotifications();
        return signupRequest.Verify(code, Guid.NewGuid(), "hash", DateTime.UtcNow.AddMinutes(30), "", false, true, true, utcNow);
    }

    private static string Wrong(SignupRequest signupRequest) => signupRequest.VerificationCode.Value == "000000" ? "000001" : "000000";

    [Fact]
    public async Task Verify_AfterTooManyWrongCodes_RefusesEvenTheRightOne_UntilANewCode()
    {
        var validator = SignupRequestFixture.CreateDefaultValidator();
        var (_, signupRequest) = await SignupRequestFixture.CreateValidSignupRequestAsync(validator, cancellationToken: TestContext.Current.CancellationToken);

        for (var attempt = 0; attempt < SignupRequest.MaxCodeAttempts; attempt++)
        {
            Verify(signupRequest!, Wrong(signupRequest!)).Errors.Should().Contain(e => e.Error.Equals(SignupErrorCodes.InvalidCode));
        }

        Verify(signupRequest!, signupRequest!.VerificationCode).Errors.Should().Contain(e => e.Error.Equals(SignupErrorCodes.TooManyAttempts));
        signupRequest.IsVerified.Should().BeFalse();

        signupRequest.ResetNotifications();
        _ = await signupRequest.RestartAsync(signupRequest.Name, "en", validator.Object, TestContext.Current.CancellationToken);

        Verify(signupRequest, signupRequest.VerificationCode).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Verify_WithAnExpiredCode_Fails()
    {
        var (_, signupRequest) = await SignupRequestFixture.CreateValidSignupRequestAsync(cancellationToken: TestContext.Current.CancellationToken);

        var result = Verify(signupRequest!, signupRequest!.VerificationCode, DateTime.UtcNow.Add(SignupRequest.CodeLifetime).AddSeconds(1));

        result.Errors.Should().Contain(e => e.Error.Equals(SignupErrorCodes.CodeExpired));
    }

    [Fact]
    public async Task Restart_LimitsTheCodesPerWindow()
    {
        var validator = SignupRequestFixture.CreateDefaultValidator();
        var (_, signupRequest) = await SignupRequestFixture.CreateValidSignupRequestAsync(validator, cancellationToken: TestContext.Current.CancellationToken);

        async Task<Foundation.Domain.ValuesObjects.DomainResult> Resend(DateTime? utcNow = null)
        {
            signupRequest!.ResetNotifications();
            return await signupRequest.RestartAsync(signupRequest.Name, "en", validator.Object, TestContext.Current.CancellationToken, utcNow);
        }

        for (var code = 1; code < SignupRequest.MaxCodesPerWindow; code++)
        {
            (await Resend()).IsSuccess.Should().BeTrue();
        }

        (await Resend()).Errors.Should().Contain(e => e.Error.Equals(SignupErrorCodes.TooManyCodes));
        (await Resend(DateTime.UtcNow.Add(SignupRequest.CodeWindow).AddMinutes(1))).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Verify_WhenAlreadyVerified_FailsWithAlreadyVerified()
    {
        var (_, signupRequest) = await SignupRequestFixture.CreateValidSignupRequestAsync(cancellationToken: TestContext.Current.CancellationToken);
        var code = signupRequest!.VerificationCode;
        _ = Verify(signupRequest, code);

        var result = Verify(signupRequest, code);

        result.Errors.Should().Contain(e => e.Error.Equals(SignupErrorCodes.AlreadyVerified));
        signupRequest.PreferredLanguage.Should().Be("en");
    }
}
