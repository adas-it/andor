using Andor.Foundation.Domain.ValuesObjects;
using Andor.Users.Application;
using Andor.Users.Application.Interfaces;
using Andor.Users.Domain.Users;
using Andor.Users.Domain.Users.ValueObjects;
using Moq;

namespace Andor.Users.Domain.Tests.Users;

/// <summary>The mapping of a user to the preferences and public-data outputs, through the queries service.</summary>
public class UserQueriesServiceTests
{
    private static async Task<User> NewUserAsync(UserId id, Email email, string firstName, string lastName, Guid currencyId, Guid languageId)
    {
        var (result, user) = await UserFixture.CreateValidUserAsync(
            userId: id,
            email: email,
            firstName: firstName,
            lastName: lastName,
            preferredCurrencyId: currencyId,
            preferredLanguageId: languageId,
            cancellationToken: TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        return user ?? throw new InvalidOperationException("The user was not created.");
    }

    private static UserQueriesService ServiceReturning(UserId id, User? user)
    {
        var repository = new Mock<IQueriesUserRepository>();
        _ = repository
            .Setup(r => r.GetByIdAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        return new UserQueriesService(repository.Object);
    }

    [Fact]
    public async Task GetByIdAsync_ForAnExistingUser_MapsAllPreferences()
    {
        var id = UserId.New();
        var currencyId = Guid.NewGuid();
        var languageId = Guid.NewGuid();
        var user = await NewUserAsync(id, new Email("jane.doe@example.com"), "Jane", "Doe", currencyId, languageId);
        var service = ServiceReturning(id, user);

        var result = await service.GetByIdAsync(id, TestContext.Current.CancellationToken);

        result.Data.Should().NotBeNull();
        result.Data.Should().BeEquivalentTo(new
        {
            Id = id.Value,
            FirstName = "Jane",
            LastName = "Doe",
            Email = "jane.doe@example.com",
            PreferredCurrencyId = currencyId,
            PreferredLanguageId = languageId,
            Avatar = user.Avatar,
            AvatarThumbnail = user.AvatarThumbnail,
        });
    }

    [Fact]
    public async Task GetByIdAsync_ForAnUnknownUser_ReturnsNoData()
    {
        var id = UserId.New();
        var service = ServiceReturning(id, null);

        var result = await service.GetByIdAsync(id, TestContext.Current.CancellationToken);

        result.Data.Should().BeNull();
    }

    [Fact]
    public async Task GetPublicDataByIdAsync_ForAnExistingUser_ExposesOnlyNameAndAvatars()
    {
        var id = UserId.New();
        var user = await NewUserAsync(id, new Email("jane.doe@example.com"), "Jane", "Doe", Guid.NewGuid(), Guid.NewGuid());
        var service = ServiceReturning(id, user);

        var result = await service.GetPublicDataByIdAsync(id, TestContext.Current.CancellationToken);

        result.Data.Should().NotBeNull();
        result.Data.Should().BeEquivalentTo(new
        {
            Id = id.Value,
            FirstName = "Jane",
            Avatar = user.Avatar,
            AvatarThumbnail = user.AvatarThumbnail,
        });
    }

    [Fact]
    public async Task GetPublicDataByIdAsync_ForAnUnknownUser_ReturnsNoData()
    {
        var id = UserId.New();
        var service = ServiceReturning(id, null);

        var result = await service.GetPublicDataByIdAsync(id, TestContext.Current.CancellationToken);

        result.Data.Should().BeNull();
    }
}
