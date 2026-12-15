using Andor.Foundation.Contracts.Results;
using Andor.Shared.Lookups;
using Andor.Users.Application;
using Andor.Users.Application.Commands;
using Andor.Users.Contracts.Requests;
using Andor.Users.Domain.Users;
using Andor.Users.Domain.Users.DomainEvents;
using Andor.Users.Domain.Users.Repositories;
using Andor.Users.Domain.Users.ValueObjects;
using Moq;

namespace Andor.Users.Domain.Tests.Users;

/// <summary>Creating and updating a user through the commands service, with the repository and the bus mocked.</summary>
public class UserCommandsServiceTests
{
    private static readonly Guid KnownCurrency = Currency.GetAll()[1].Id;
    private static readonly Guid KnownLanguage = Language.GetAll()[1].Id;

    private readonly Mock<ICommandsUserRepository> _repository = new();
    private readonly List<User> _persisted = [];
    private readonly Mock<IUserValidator> _validator = UserFixture.CreateDefaultValidator();
    private readonly UserCommandsService _service;

    public UserCommandsServiceTests()
    {
        _service = new UserCommandsService(_repository.Object, _validator.Object);
        _repository.Setup(r => r.PersistAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Callback<User, CancellationToken>((user, _) => _persisted.Add(user))
            .Returns(Task.CompletedTask);
    }

    private static CreateUserCommand NewCommand(UserId? id = null, string firstName = "John", string lastName = "Doe")
        => new(
            id ?? UserId.New(),
            UserFixture.ValidEmail,
            firstName,
            lastName,
            UserFixture.ValidCurrencyId,
            UserFixture.ValidLanguageId,
            MarketingOptIn: true,
            TermsAndConditionsAccepted: true,
            PrivacyPolicyAccepted: true,
            PasswordSetupTicketHash: "hash",
            PasswordSetupTicketExpiresAt: new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CancellationToken: TestContext.Current.CancellationToken);

    private async Task<User> ExistingUserAsync(UserId id)
    {
        var (_, user) = await UserFixture.CreateValidUserAsync(
            userId: id,
            preferredCurrencyId: KnownCurrency,
            preferredLanguageId: KnownLanguage,
            cancellationToken: TestContext.Current.CancellationToken);
        user!.ClearEvents();
        _repository.Setup(r => r.GetByIdAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        return user;
    }

    [Fact]
    public async Task CreateUser_ForANewUser_PersistsItAndRequestsIdentityAndAccountProvisioning()
    {
        var id = UserId.New();
        var command = NewCommand(id);

        var result = await _service.CreateUserAsync(command);

        result.IsSuccess.Should().BeTrue();
        result.Data!.Id.Should().Be(id.Value);
        result.Data.Email.Should().Be(UserFixture.ValidEmail.Value);
        _repository.Verify(r => r.PersistAsync(
            It.Is<User>(u => u.Id == id && u.Events.OfType<UserCreatedDomainEvent>().Any()),
            command.CancellationToken), Times.Once);
        var events = _persisted.Single().Events;
        events.OfType<IdentityProvisioningRequested>().Should().ContainSingle().Which.Should().Match<IdentityProvisioningRequested>(m =>
            m.UserId == id.Value && m.Name == "John Doe" && m.PasswordSetupTicketHash == "hash"
            && m.QueueName == "IdentityProvisioning");
        events.OfType<AccountProvisioningRequested>().Should().ContainSingle().Which.Should().Match<AccountProvisioningRequested>(m =>
            m.UserId == id.Value && m.Email == UserFixture.ValidEmail.Value && m.QueueName == "AccountProvisioning");
    }

    [Fact]
    public async Task CreateUser_FromAnInvite_PassesTheInviteAndTheSkipToAccounts()
    {
        var id = UserId.New();
        var inviteId = Guid.NewGuid();
        var command = NewCommand(id) with { InviteId = inviteId, SkipPersonalAccount = true };

        var result = await _service.CreateUserAsync(command);

        result.IsSuccess.Should().BeTrue();
        _persisted.Single().Events.OfType<AccountProvisioningRequested>().Should().ContainSingle()
            .Which.Should().Match<AccountProvisioningRequested>(m => m.InviteId == inviteId && m.SkipPersonalAccount);
    }

    [Fact]
    public async Task CreateUser_SelfSignup_AsksForThePersonalAccountWithoutInvite()
    {
        var id = UserId.New();

        _ = await _service.CreateUserAsync(NewCommand(id));

        _persisted.Single().Events.OfType<AccountProvisioningRequested>().Should().ContainSingle()
            .Which.Should().Match<AccountProvisioningRequested>(m => m.InviteId == null && !m.SkipPersonalAccount);
    }

    [Fact]
    public async Task CreateUser_ForAnExistingUser_RequestsProvisioningAgainWithoutANewUserCreatedEvent()
    {
        var id = UserId.New();
        await ExistingUserAsync(id);

        var result = await _service.CreateUserAsync(NewCommand(id));

        result.IsSuccess.Should().BeTrue();
        result.Data!.Id.Should().Be(id.Value);
        var events = _persisted.Single().Events;
        events.OfType<UserCreatedDomainEvent>().Should().BeEmpty();
        events.OfType<IdentityProvisioningRequested>().Should().ContainSingle();
        events.OfType<AccountProvisioningRequested>().Should().ContainSingle();
    }

    [Fact]
    public async Task CreateUser_WhenTheEmailIsAlreadyInUse_FailsWithoutPersistingOrRequesting()
    {
        var failing = UserFixture.CreateEmailInUseValidator();
        var service = new UserCommandsService(_repository.Object, failing.Object);

        var result = await service.CreateUserAsync(NewCommand());

        result.IsFailure.Should().BeTrue();
        result.Errors.Should().ContainSingle().Which.Code.Should().Be(Errors.Validation().Code);
        _repository.Verify(r => r.PersistAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        _persisted.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateUser_WithAnEmptyUserId_IsNotAuthorized()
    {
        var result = await _service.UpdateUserAsync(
            Guid.Empty, new UpdateUserInput("A", "B", null, null), TestContext.Current.CancellationToken);

        result.Errors.Should().ContainSingle().Which.Code.Should().Be(Errors.NotAuthorized().Code);
        _repository.Verify(r => r.PersistAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateUser_ForAnUnknownUser_ReturnsSuccessWithoutData()
    {
        var result = await _service.UpdateUserAsync(
            Guid.NewGuid(), new UpdateUserInput("A", "B", null, null), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Data.Should().BeNull();
    }

    [Fact]
    public async Task UpdateUser_ChangesTheProfileAndPersistsIt()
    {
        var id = UserId.New();
        var user = await ExistingUserAsync(id);
        var otherCurrency = Currency.GetAll()[2].Id;
        var otherLanguage = Language.GetAll()[0].Id;

        var result = await _service.UpdateUserAsync(
            id.Value, new UpdateUserInput("Jane", "Roe", otherCurrency, otherLanguage), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Data!.FirstName.Should().Be("Jane");
        result.Data.LastName.Should().Be("Roe");
        result.Data.PreferredCurrencyId.Should().Be(otherCurrency);
        result.Data.PreferredLanguageId.Should().Be(otherLanguage);
        _repository.Verify(r => r.PersistAsync(user, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UpdateUser_WithoutCurrencyAndLanguage_KeepsTheCurrentOnes()
    {
        var id = UserId.New();
        await ExistingUserAsync(id);

        var result = await _service.UpdateUserAsync(
            id.Value, new UpdateUserInput("Jane", "Roe", Guid.Empty, null), TestContext.Current.CancellationToken);

        result.Data!.PreferredCurrencyId.Should().Be(KnownCurrency);
        result.Data.PreferredLanguageId.Should().Be(KnownLanguage);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpdateUser_WithAnUnknownCurrencyOrLanguage_FailsValidation(bool unknownCurrency)
    {
        var id = UserId.New();
        await ExistingUserAsync(id);
        var input = unknownCurrency
            ? new UpdateUserInput("Jane", "Roe", Guid.NewGuid(), null)
            : new UpdateUserInput("Jane", "Roe", null, Guid.NewGuid());

        var result = await _service.UpdateUserAsync(id.Value, input, TestContext.Current.CancellationToken);

        result.Errors.Should().ContainSingle().Which.Code.Should().Be(Errors.Validation().Code);
        _repository.Verify(r => r.PersistAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateUser_WithABlankName_FailsValidationAndDoesNotPersist()
    {
        var id = UserId.New();
        await ExistingUserAsync(id);

        var result = await _service.UpdateUserAsync(
            id.Value, new UpdateUserInput("  ", "", null, null), TestContext.Current.CancellationToken);

        result.Errors.Should().HaveCount(2);
        result.Errors.Should().OnlyContain(e => e.Code == Errors.Validation().Code);
        _repository.Verify(r => r.PersistAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
