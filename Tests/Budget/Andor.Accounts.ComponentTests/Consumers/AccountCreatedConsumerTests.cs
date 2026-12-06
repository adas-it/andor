using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Commands.Interfaces;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Service.Consumers;
using Andor.Foundation.Contracts.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Accounts.ComponentTests.Consumers;

public sealed class AccountCreatedConsumerTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private readonly ServiceBusHarness _bus = new();
    private readonly Mock<IAccountCommandsService> _commands = new();

    public AccountCreatedConsumerTests() => _factory.TestServices = services =>
    {
        services.RemoveAll<IAccountCommandsService>();
        _ = services.AddSingleton(_commands.Object);
    };

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private AccountCreatedConsumer NewConsumer()
        => new(_bus.Client,
            Options.Create(new AccountCreatedSubscriptionOptions { TopicName = "andor-accounts-events", SubscriptionName = "seed" }),
            _factory.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<AccountCreatedConsumer>.Instance);

    [Fact]
    public async Task ANewAccount_IsSeededWithTheDefaultsOnBehalfOfItsCreator()
    {
        var accountId = Guid.NewGuid();
        var creator = Guid.NewGuid();
        SeedAccountDefaultsCommand? seen = null;
        _ = _commands.Setup(c => c.SeedAccountDefaultsAsync(It.IsAny<SeedAccountDefaultsCommand>()))
            .Callback<SeedAccountDefaultsCommand>(c => seen = c)
            .ReturnsAsync(ApplicationResult<AccountOutput?>.Success());

        var message = await _bus.DeliverAsync(NewConsumer(), nameof(AccountCreatedDomainEvent),
            ServiceBusHarness.Json(new AccountCreatedMessage(accountId, "Family", creator)), TestContext.Current.CancellationToken);

        Assert.NotNull(seen);
        Assert.Equal(accountId, seen.Id.Value);
        Assert.Equal(creator, seen.CurrentUser.UserId);
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task OtherAccountEvents_AreCompletedWithoutSeeding()
    {
        var message = await _bus.DeliverAsync(NewConsumer(), nameof(AccountMemberAddedDomainEvent),
            ServiceBusHarness.Json(new AccountCreatedMessage(Guid.NewGuid(), "Family", Guid.NewGuid())),
            TestContext.Current.CancellationToken);

        _commands.Verify(c => c.SeedAccountDefaultsAsync(It.IsAny<SeedAccountDefaultsCommand>()), Times.Never());
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task WhenSeedingFails_TheMessageIsStillCompletedSoItIsNotRedeliveredForever()
    {
        _ = _commands.Setup(c => c.SeedAccountDefaultsAsync(It.IsAny<SeedAccountDefaultsCommand>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        var message = await _bus.DeliverAsync(NewConsumer(), nameof(AccountCreatedDomainEvent),
            ServiceBusHarness.Json(new AccountCreatedMessage(Guid.NewGuid(), "Family", Guid.NewGuid())),
            TestContext.Current.CancellationToken);

        _bus.VerifyCompleted(message, Times.Once());
        _bus.VerifyAbandoned(message, Times.Never());
    }

    [Fact]
    public void MissingSubscriptionSettings_StopTheServiceFromStarting()
    {
        var create = () => new AccountCreatedConsumer(_bus.Client, Options.Create(new AccountCreatedSubscriptionOptions()),
            _factory.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<AccountCreatedConsumer>.Instance);

        _ = Assert.Throws<InvalidOperationException>(create);
    }

    [Fact]
    public async Task StartingAndStoppingTheService_DrivesTheProcessor()
    {
        var consumer = NewConsumer();

        await consumer.StartAsync(TestContext.Current.CancellationToken);
        await _bus.WaitForProcessingStartAsync(TestContext.Current.CancellationToken);
        await consumer.StopAsync(TestContext.Current.CancellationToken);

        _bus.Processor.Verify(p => p.StartProcessingAsync(It.IsAny<CancellationToken>()), Times.Once());
        _bus.Processor.Verify(p => p.StopProcessingAsync(It.IsAny<CancellationToken>()), Times.Once());
    }
}
