using Andor.Users.Domain.Users;
using Andor.Users.Domain.Users.Errors;
using Andor.Users.Domain.Users.Repositories;
using Moq;

namespace Andor.Users.Domain.Tests.Users;

/// <summary>The creation rule: one user per e-mail address.</summary>
public class UserValidatorTests
{
    private readonly Mock<ICommandsUserRepository> _repository = new();

    private async Task<User> NewUserAsync()
    {
        var (_, user) = await UserFixture.CreateValidUserAsync(cancellationToken: TestContext.Current.CancellationToken);
        return user!;
    }

    [Fact]
    public async Task ValidateCreation_WhenNobodyUsesTheEmail_HasNoNotifications()
    {
        var user = await NewUserAsync();
        _repository.Setup(r => r.GetByMailAsync(user.Email, It.IsAny<CancellationToken>())).ReturnsAsync((User?)null);

        var notifications = await new UserValidator(_repository.Object)
            .ValidateCreationAsync(user, TestContext.Current.CancellationToken);

        notifications.Should().BeEmpty();
    }

    [Fact]
    public async Task ValidateCreation_WhenTheEmailIsTaken_ReportsEmailAlreadyInUse()
    {
        var user = await NewUserAsync();
        var other = await NewUserAsync();
        _repository.Setup(r => r.GetByMailAsync(user.Email, It.IsAny<CancellationToken>())).ReturnsAsync(other);

        var notifications = await new UserValidator(_repository.Object)
            .ValidateCreationAsync(user, TestContext.Current.CancellationToken);

        var notification = notifications.Should().ContainSingle().Subject;
        notification.Message.Should().Be(UserErrorMessages.EmailAlreadyInUse);
        notification.Error.Should().Be(UserErrorCode.EmailAlreadyInUse);
    }
}
