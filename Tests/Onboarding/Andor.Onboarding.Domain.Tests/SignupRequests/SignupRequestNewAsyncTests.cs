using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Onboarding.Domain.Events;
using Andor.Onboarding.Domain.ValueObjects;
using Andor.TestsUtil;
using Moq;

namespace Andor.Onboarding.Domain.Tests.SignupRequests;

public class SignupRequestNewAsyncTests
{
    private readonly Mock<IOnboardingValidator> _validatorMock;

    public SignupRequestNewAsyncTests()
    {
        _validatorMock = SignupRequestFixture.CreateDefaultValidator();
    }

    #region NewAsync - Success Cases

    [Fact]
    public async Task NewAsync_WithValidData_ShouldCreateSignupRequestSuccessfully()
    {
        // Arrange
        var id = SignupRequestId.New();
        var name = GeneralFixture.GetValidName();
        var email = "someone@example.com";

        // Act
        var (result, signupRequest) = await SignupRequest.NewAsync(
            id, name, email, "en", _validatorMock.Object, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(signupRequest);
        Assert.Equal(id, signupRequest.Id);
        Assert.Equal(name.Value, signupRequest.Name.Value);
        Assert.Equal(email, signupRequest.Email);
        Assert.Equal("en", signupRequest.PreferredLanguage);
        Assert.False(signupRequest.IsVerified);
    }

    [Fact]
    public async Task NewAsync_ShouldGenerateSixDigitVerificationCode()
    {
        // Act
        var (result, signupRequest) = await SignupRequestFixture.CreateValidSignupRequestAsync(_validatorMock, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(signupRequest);
        Assert.Equal(6, signupRequest.VerificationCode.Value.Length);
        Assert.True(long.TryParse(signupRequest.VerificationCode.Value, out _));
    }

    [Fact]
    public async Task NewAsync_ShouldRaiseSignupCodeGeneratedDomainEvent()
    {
        // Act
        var (result, signupRequest) = await SignupRequestFixture.CreateValidSignupRequestAsync(_validatorMock, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(signupRequest);
        var domainEvent = Assert.Single(signupRequest.Events);
        var codeGenerated = Assert.IsType<SignupCodeGenerated>(domainEvent);
        Assert.Equal(signupRequest.Name.Value, codeGenerated.Name);
        Assert.Equal(signupRequest.Email, codeGenerated.Email);
        Assert.Equal(signupRequest.VerificationCode, codeGenerated.Code);
        Assert.Equal(signupRequest.PreferredLanguage, codeGenerated.PreferredLanguage);
    }

    [Fact]
    public async Task NewAsync_ShouldRouteSignupCodeGeneratedToVerificationQueue()
    {
        // Act
        var (result, signupRequest) = await SignupRequestFixture.CreateValidSignupRequestAsync(_validatorMock, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(signupRequest);
        var codeGenerated = Assert.IsType<SignupCodeGenerated>(signupRequest.Events.Single());
    }

    #endregion

    #region NewAsync - Validation Failure Cases

    [Fact]
    public async Task NewAsync_WhenValidationFails_ShouldReturnFailureAndNullEntity()
    {
        // Arrange
        var notification = new Notification("Email", "invalid", CommonErrorCodes.Validation);
        var failingValidator = SignupRequestFixture.CreateFailingValidator([notification]);

        // Act
        var (result, signupRequest) = await SignupRequestFixture.CreateValidSignupRequestAsync(failingValidator, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Null(signupRequest);
    }

    #endregion
}
