using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Service.Consumers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Accounts.ComponentTests.Consumers;

public sealed class AccountProvisioningConsumerTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private readonly ServiceBusHarness _bus = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private AccountProvisioningConsumer NewConsumer()
        => new(_bus.Client, Options.Create(new AccountProvisioningQueueOptions { QueueName = "request-account-creation" }),
            _factory.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<AccountProvisioningConsumer>.Instance);

    private async Task<bool> HasAccountAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>()
            .UserHasAnyAccountAsync(userId, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ARequestForANewUser_CreatesThePersonalAccountAndCompletesTheMessage()
    {
        var userId = Guid.NewGuid();

        var message = await _bus.DeliverAsync(NewConsumer(), null,
            ServiceBusHarness.Json(new AccountProvisioningRequestedMessage(userId, "ana@example.com", "Ana")),
            TestContext.Current.CancellationToken);

        Assert.True(await HasAccountAsync(userId));
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task ARedeliveredRequest_IsCompletedWithoutASecondAccount()
    {
        var userId = Guid.NewGuid();
        var consumer = NewConsumer();
        var body = ServiceBusHarness.Json(new AccountProvisioningRequestedMessage(userId, "bia@example.com", "Bia"));
        _ = await _bus.DeliverAsync(consumer, null, body, TestContext.Current.CancellationToken);

        var again = await _bus.DeliverAsync(consumer, null, body, TestContext.Current.CancellationToken);

        _bus.VerifyCompleted(again, Times.Once());
    }

    [Fact]
    public async Task AMalformedPayload_IsDeadLettered()
    {
        var message = await _bus.DeliverAsync(NewConsumer(), null, BinaryData.FromString("not json at all"),
            TestContext.Current.CancellationToken);

        _bus.VerifyDeadLettered(message, Times.Once());
        _bus.VerifyCompleted(message, Times.Never());
    }

    [Fact]
    public async Task ARequestWithoutAUser_IsDeadLettered()
    {
        var message = await _bus.DeliverAsync(NewConsumer(), null,
            ServiceBusHarness.Json(new AccountProvisioningRequestedMessage(Guid.Empty, "x@example.com", "X")),
            TestContext.Current.CancellationToken);

        _bus.VerifyDeadLettered(message, Times.Once());
    }

    [Fact]
    public void ASettingsWithoutTheQueueName_StopsTheServiceFromStarting()
    {
        var create = () => new AccountProvisioningConsumer(_bus.Client, Options.Create(new AccountProvisioningQueueOptions()),
            _factory.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<AccountProvisioningConsumer>.Instance);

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
