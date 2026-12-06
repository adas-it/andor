using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.Currencies;
using Andor.Accounts.Domain.Currencies.Repositories;
using Andor.Accounts.Service.Consumers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Accounts.ComponentTests.Consumers;

/// <summary>The default currency is seeded by another process: until it is there, provisioning must be retried, not lost.</summary>
public sealed class AccountProvisioningRetryTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private readonly ServiceBusHarness _bus = new();

    public AccountProvisioningRetryTests() => _factory.TestServices = services =>
    {
        var currencies = new Mock<ICommandsCurrencyRepository>();
        _ = currencies.Setup(c => c.GetByIsoAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Currency?)null);
        services.RemoveAll<ICommandsCurrencyRepository>();
        _ = services.AddScoped(_ => currencies.Object);
    };

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task WhenTheDefaultCurrencyIsNotThereYet_TheMessageIsAbandonedToBeDeliveredAgain()
    {
        var userId = Guid.NewGuid();
        var consumer = new AccountProvisioningConsumer(_bus.Client,
            Options.Create(new AccountProvisioningQueueOptions { QueueName = "request-account-creation" }),
            _factory.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<AccountProvisioningConsumer>.Instance);

        var message = await _bus.DeliverAsync(consumer, null,
            ServiceBusHarness.Json(new AccountProvisioningRequestedMessage(userId, "cris@example.com", "Cris")),
            TestContext.Current.CancellationToken);

        using var scope = _factory.Services.CreateScope();
        var hasAccount = await scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>()
            .UserHasAnyAccountAsync(userId, TestContext.Current.CancellationToken);
        Assert.False(hasAccount);
        _bus.VerifyAbandoned(message, Times.Once());
        _bus.VerifyCompleted(message, Times.Never());
    }
}
