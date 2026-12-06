using Andor.Foundation.Domain.ValuesObjects;
using Andor.Users.Application.Interfaces;
using Andor.Users.Domain.Users;
using Andor.Users.Domain.Users.Repositories;
using Andor.Users.Domain.Users.ValueObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Users.ComponentTests;

/// <summary>The users repositories against the in-memory database of the host.</summary>
public sealed class UserRepositoryTests : IClassFixture<UsersApiFactory>
{
    private readonly UsersApiFactory _factory;

    public UserRepositoryTests(UsersApiFactory factory) => _factory = factory;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<User> PersistNewUserAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var id = UserId.New();
        var (_, user) = await User.NewAsync(
            id,
            new Email($"{id.Value:N}@familybudget.test"),
            "Ana",
            "Silva",
            Guid.NewGuid(),
            Guid.NewGuid(),
            true,
            true,
            true,
            scope.ServiceProvider.GetRequiredService<IUserValidator>(),
            Ct);

        await scope.ServiceProvider.GetRequiredService<ICommandsUserRepository>().PersistAsync(user!, Ct);
        return user!;
    }

    [Fact]
    public async Task GetById_AndGetByMail_FindThePersistedUser()
    {
        var user = await PersistNewUserAsync();
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<ICommandsUserRepository>();

        var byId = await repository.GetByIdAsync(user.Id, Ct);
        var byMail = await repository.GetByMailAsync(user.Email, Ct);

        byId.Should().NotBeNull();
        byId!.FirstName.Value.Should().Be("Ana");
        byId.MarketingOptIn.Should().BeTrue();
        byMail.Should().NotBeNull();
        byMail!.Id.Should().Be(user.Id);
    }

    [Fact]
    public async Task GetById_AndGetByMail_ReturnNullForAnUnknownUser()
    {
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<ICommandsUserRepository>();

        (await repository.GetByIdAsync(UserId.New(), Ct)).Should().BeNull();
        (await repository.GetByMailAsync(new Email("nobody@familybudget.test"), Ct)).Should().BeNull();
    }

    [Fact]
    public async Task Persist_OfAnExistingUser_UpdatesItInsteadOfDuplicating()
    {
        var user = await PersistNewUserAsync();
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<ICommandsUserRepository>();
        var loaded = await repository.GetByIdAsync(user.Id, Ct);

        loaded!.Update("Beatriz", "Souza", loaded.PreferredCurrencyId, loaded.PreferredLanguageId).IsSuccess.Should().BeTrue();
        await repository.PersistAsync(loaded, Ct);

        using var other = _factory.Services.CreateScope();
        var reread = await other.ServiceProvider.GetRequiredService<ICommandsUserRepository>().GetByIdAsync(user.Id, Ct);
        reread!.FirstName.Value.Should().Be("Beatriz");
        reread.LastName.Value.Should().Be("Souza");
    }

    [Fact]
    public async Task Validator_RejectsANewUserWhoseEmailIsAlreadyRegistered()
    {
        var user = await PersistNewUserAsync();
        using var scope = _factory.Services.CreateScope();

        var (result, created) = await User.NewAsync(
            UserId.New(), user.Email, "Other", "Person", Guid.NewGuid(), Guid.NewGuid(), false, true, true,
            scope.ServiceProvider.GetRequiredService<IUserValidator>(), Ct);

        result.IsFailure.Should().BeTrue();
        created.Should().BeNull();
    }

    [Fact]
    public async Task QueriesRepository_FindsThePersistedUserById()
    {
        var user = await PersistNewUserAsync();
        using var scope = _factory.Services.CreateScope();

        var found = await scope.ServiceProvider.GetRequiredService<IQueriesUserRepository>().GetByIdAsync(user.Id, Ct);

        found.Should().NotBeNull();
        found!.Email.Value.Should().Be(user.Email.Value);
    }
}
