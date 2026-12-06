using Andor.Users.Domain.Users.DomainEvents;

namespace Andor.Users.Domain.Tests.Users;

public class UserUpdateTests
{
    [Fact]
    public async Task Update_ChangesProfileAndRaisesUpdatedEvent()
    {
        var (_, user) = await UserFixture.CreateValidUserAsync(cancellationToken: TestContext.Current.CancellationToken);
        user!.ClearEvents();
        var currency = Guid.NewGuid();
        var language = Guid.NewGuid();

        var result = user.Update("  Heike ", "Burghardt", currency, language);

        Assert.True(result.IsSuccess);
        Assert.Equal("Heike", user.FirstName.Value);
        Assert.Equal("Burghardt", user.LastName.Value);
        Assert.Equal(currency, user.PreferredCurrencyId);
        Assert.Equal(language, user.PreferredLanguageId);
        var updated = Assert.Single(user.Events.OfType<UserUpdatedDomainEvent>());
        Assert.Equal(nameof(UserUpdatedDomainEvent), updated.EventName);
        Assert.Equal("Heike", updated.FirstName);
        Assert.Equal(language, updated.PreferredLanguageId);
        Assert.Equal(UserFixture.ValidEmail.Value, updated.Email);
    }

    [Fact]
    public async Task Update_WithoutChanges_RaisesNoEvent()
    {
        var (_, user) = await UserFixture.CreateValidUserAsync(cancellationToken: TestContext.Current.CancellationToken);
        user!.ClearEvents();

        var result = user.Update(UserFixture.ValidFirstName, UserFixture.ValidLastName, UserFixture.ValidCurrencyId,
            UserFixture.ValidLanguageId);

        Assert.True(result.IsSuccess);
        Assert.Empty(user.Events);
    }

    [Theory]
    [InlineData("", "Doe")]
    [InlineData("John", "   ")]
    public async Task Update_WithEmptyName_FailsAndKeepsProfile(string firstName, string lastName)
    {
        var (_, user) = await UserFixture.CreateValidUserAsync(cancellationToken: TestContext.Current.CancellationToken);
        user!.ClearEvents();

        var result = user.Update(firstName, lastName, Guid.NewGuid(), Guid.NewGuid());

        Assert.True(result.IsFailure);
        Assert.Equal(UserFixture.ValidFirstName, user.FirstName.Value);
        Assert.Equal(UserFixture.ValidCurrencyId, user.PreferredCurrencyId);
        Assert.Empty(user.Events);
    }
}
