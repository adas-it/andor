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

    [Fact]
    public async Task CanVerify_WithTheRightCode_SucceedsWithoutChangingState()
    {
        var (_, signupRequest) = await SignupRequestFixture.CreateValidSignupRequestAsync(cancellationToken: TestContext.Current.CancellationToken);

        var result = signupRequest!.CanVerify(signupRequest.VerificationCode);

        result.IsSuccess.Should().BeTrue();
        signupRequest.IsVerified.Should().BeFalse();
    }

    [Fact]
    public async Task CanVerify_WithAWrongCode_FailsWithInvalidCode()
    {
        var (_, signupRequest) = await SignupRequestFixture.CreateValidSignupRequestAsync(cancellationToken: TestContext.Current.CancellationToken);

        var result = signupRequest!.CanVerify("not-the-code");

        result.Errors.Should().Contain(e => e.Error.Equals(SignupErrorCodes.InvalidCode));
    }

    [Fact]
    public async Task CanVerify_WhenAlreadyVerified_FailsWithAlreadyVerified()
    {
        var (_, signupRequest) = await SignupRequestFixture.CreateValidSignupRequestAsync(cancellationToken: TestContext.Current.CancellationToken);
        var code = signupRequest!.VerificationCode;
        _ = signupRequest.Verify(code, Guid.NewGuid(), "hash", DateTime.UtcNow.AddMinutes(30), "", true, true, true);

        var result = signupRequest.CanVerify(code);

        result.Errors.Should().Contain(e => e.Error.Equals(SignupErrorCodes.AlreadyVerified));
        signupRequest.PreferredLanguage.Should().Be("en");
    }
}
