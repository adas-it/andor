using Andor.Foundation.Domain.ValuesObjects;
using Andor.Users.Domain.Tests.Users;
using Andor.Users.Domain.Users;
using Andor.Users.Domain.Users.DomainEvents;
using Andor.Users.Domain.Users.Errors;
using Andor.Users.Domain.Users.ValueObjects;
using Moq;

namespace Andor.Users.Domain.Tests;

public class UsersUnitTests
{
    #region NewAsync - Success Cases

    [Fact]
    public async Task NewAsync_WithValidData_ShouldCreateSuccessfully()
    {
        // Act
        var (result, user) = await UserFixture.CreateValidUserAsync(cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(user);
    }

    [Fact]
    public async Task NewAsync_ShouldSetAllPropertiesCorrectly()
    {
        // Arrange
        var userId = UserId.New();
        var email = new Email("jane.doe@example.com");
        var firstName = "Jane";
        var lastName = "Doe";
        var currencyId = Guid.NewGuid();
        var languageId = Guid.NewGuid();

        // Act
        var (result, user) = await UserFixture.CreateValidUserAsync(
            userId: userId,
            email: email,
            firstName: firstName,
            lastName: lastName,
            preferredCurrencyId: currencyId,
            preferredLanguageId: languageId, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(user);
        Assert.Equal(userId, user.Id);
        Assert.Equal(email, user.Email);
        Assert.Equal(firstName, user.FirstName);
        Assert.Equal(lastName, user.LastName);
        Assert.Equal(currencyId, user.PreferredCurrencyId);
        Assert.Equal(languageId, user.PreferredLanguageId);
    }

    [Fact]
    public async Task NewAsync_ShouldRaiseUserCreatedDomainEvent()
    {
        // Act
        var (result, user) = await UserFixture.CreateValidUserAsync(cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(user);
        Assert.Contains(user.Events, e => e is UserCreatedDomainEvent);
    }

    [Fact]
    public async Task NewAsync_DomainEvent_ShouldContainCorrectData()
    {
        // Arrange
        var email = new Email("events@example.com");
        var firstName = "Event";
        var lastName = "User";
        var currencyId = Guid.NewGuid();
        var languageId = Guid.NewGuid();

        // Act
        var (_, user) = await UserFixture.CreateValidUserAsync(
            email: email,
            firstName: firstName,
            lastName: lastName,
            preferredCurrencyId: currencyId,
            preferredLanguageId: languageId, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(user);
        var domainEvent = Assert.Single(user.Events.OfType<UserCreatedDomainEvent>());
        // Onboarding's UserCreatedConsumer and Communications' RecipientSyncConsumer filter on these.
        Assert.Equal(nameof(UserCreatedDomainEvent), domainEvent.EventName);
        Assert.Equal((Guid)user.Id, domainEvent.UserId);
        Assert.Equal(email.Value, domainEvent.Email);
        Assert.Equal(firstName, domainEvent.FirstName);
        Assert.Equal(lastName, domainEvent.LastName);
        Assert.Equal(currencyId, domainEvent.PreferredCurrencyId);
        Assert.Equal(languageId, domainEvent.PreferredLanguageId);
    }

    [Fact]
    public async Task NewAsync_TwoCalls_ShouldGenerateDifferentIds()
    {
        // Act
        var (_, user1) = await UserFixture.CreateValidUserAsync(cancellationToken: TestContext.Current.CancellationToken);
        var (_, user2) = await UserFixture.CreateValidUserAsync(cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(user1);
        Assert.NotNull(user2);
        Assert.NotEqual(user1.Id, user2.Id);
    }

    #endregion

    #region NewAsync - Email Uniqueness Validation

    [Fact]
    public async Task NewAsync_WithDuplicateEmail_ShouldReturnFailure()
    {
        // Arrange
        var emailInUseValidator = UserFixture.CreateEmailInUseValidator();

        // Act
        var (result, user) = await UserFixture.CreateValidUserAsync(validator: emailInUseValidator, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Null(user);
        Assert.Contains(result.Errors, e =>
            e.FieldName == nameof(User.Email) &&
            e.Error.Equals(UserErrorCode.EmailAlreadyInUse));
    }

    [Fact]
    public async Task NewAsync_WithDuplicateEmail_ShouldNotRaiseDomainEvent()
    {
        // Arrange
        var emailInUseValidator = UserFixture.CreateEmailInUseValidator();

        // Act
        var (_, user) = await UserFixture.CreateValidUserAsync(validator: emailInUseValidator, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(user);
    }

    [Fact]
    public async Task NewAsync_ValidatorIsCalledOnce()
    {
        // Arrange
        var validator = UserFixture.CreateDefaultValidator();

        // Act
        await UserFixture.CreateValidUserAsync(validator: validator, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        validator.Verify(
            v => v.ValidateCreationAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    #endregion

    #region NewAsync - CancellationToken

    [Fact]
    public async Task NewAsync_WithCancelledToken_ShouldThrowOperationCanceledException()
    {
        // Arrange
        var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            UserFixture.CreateValidUserAsync(cancellationToken: cts.Token));
    }

    #endregion
}

