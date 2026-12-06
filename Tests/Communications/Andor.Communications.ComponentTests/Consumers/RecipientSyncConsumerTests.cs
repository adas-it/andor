using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Service.Consumers;
using Andor.Shared.Lookups;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Communications.ComponentTests.Consumers;

/// <summary>
/// How the Users events keep the local recipient projection in sync, with Service Bus replaced by a processor that never
/// connects. The recipients are stored by the module's real repository on an in-memory database.
/// </summary>
public sealed class RecipientSyncConsumerTests(CommunicationsApiFactory factory) : IClassFixture<CommunicationsApiFactory>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private readonly ServiceBusHarness _bus = new();

    private static RecipientSyncSubscriptionOptions Subscription => new() { TopicName = "users", SubscriptionName = "communications" };

    private RecipientSyncConsumer NewConsumer(ILogger<RecipientSyncConsumer>? logger = null) => new(
        _bus.Client,
        Options.Create(Subscription),
        factory.Services.GetRequiredService<IServiceScopeFactory>(),
        logger ?? NullLogger<RecipientSyncConsumer>.Instance);

    private static object UserEvent(string eventName, Guid userId, string firstName = "Ana", string lastName = "Silva",
        string email = "ana@example.com", bool marketingOptIn = true)
        => new
        {
            EventName = eventName,
            UserId = userId,
            FirstName = firstName,
            LastName = lastName,
            Email = email,
            PreferredLanguageId = Language.English.Id,
            MarketingOptIn = marketingOptIn,
            TermsAndConditionsAccepted = true,
            PrivacyPolicyAccepted = true,
        };

    private async Task<ServiceBusReceivedMessage> DeliverAsync(RecipientSyncConsumer consumer, object body)
        => await _bus.DeliverAsync(consumer, BinaryData.FromObjectAsJson(body), Ct);

    private async Task<Domain.Users.Recipient?> FindAsync(Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandsRecipientRepository>()
            .GetByIdAsync(RecipientId.Load(userId), Ct);
    }

    [Fact]
    public async Task UserCreated_StoresTheRecipientWithTheirConsentAndCompletes()
    {
        var userId = Guid.NewGuid();

        var message = await DeliverAsync(NewConsumer(), UserEvent("UserCreatedDomainEvent", userId, marketingOptIn: true));

        var recipient = await FindAsync(userId);
        Assert.NotNull(recipient);
        Assert.Equal("Ana Silva", recipient.Name);
        Assert.Equal("ana@example.com", recipient.Email);
        Assert.Equal(Language.English.Id, recipient.PreferredLanguageId);
        Assert.True(recipient.Active);
        Assert.True(recipient.MarketingOptIn);
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task UserUpdated_ForAKnownRecipient_UpdatesItInPlace_AndRedeliveryIsHarmless()
    {
        var userId = Guid.NewGuid();
        var consumer = NewConsumer();
        await DeliverAsync(consumer, UserEvent("UserCreatedDomainEvent", userId, marketingOptIn: true));

        var update = UserEvent("UserUpdatedDomainEvent", userId, firstName: "Ana Maria", email: "ana.maria@example.com", marketingOptIn: false);
        var first = await DeliverAsync(consumer, update);
        var second = await DeliverAsync(consumer, update);

        var recipient = await FindAsync(userId);
        Assert.Equal("Ana Maria Silva", recipient!.Name);
        Assert.Equal("ana.maria@example.com", recipient.Email);
        Assert.False(recipient.MarketingOptIn);
        _bus.VerifyCompleted(first, Times.Once());
        _bus.VerifyCompleted(second, Times.Once());
    }

    [Fact]
    public async Task UserUpdated_ForAnUnknownRecipient_CreatesIt()
    {
        var userId = Guid.NewGuid();

        await DeliverAsync(NewConsumer(), UserEvent("UserUpdatedDomainEvent", userId));

        Assert.NotNull(await FindAsync(userId));
    }

    [Fact]
    public async Task OtherEvents_AreCompletedWithoutTouchingTheRecipients()
    {
        var userId = Guid.NewGuid();

        var message = await DeliverAsync(NewConsumer(), UserEvent("UserDeletedDomainEvent", userId));

        Assert.Null(await FindAsync(userId));
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task UserCreated_WithAnInvalidName_IsCompletedButNoRecipientIsStored()
    {
        // Current behavior: an event the domain rejects is acknowledged and dropped, so the recipient is never created.
        var userId = Guid.NewGuid();

        var message = await DeliverAsync(NewConsumer(), UserEvent("UserCreatedDomainEvent", userId, firstName: "A", lastName: ""));

        Assert.Null(await FindAsync(userId));
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task UserUpdated_WithAnInvalidName_KeepsTheStoredRecipient()
    {
        var userId = Guid.NewGuid();
        var consumer = NewConsumer();
        await DeliverAsync(consumer, UserEvent("UserCreatedDomainEvent", userId));

        var message = await DeliverAsync(consumer, UserEvent("UserUpdatedDomainEvent", userId, firstName: "B", lastName: ""));

        Assert.Equal("Ana Silva", (await FindAsync(userId))!.Name);
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task AnEmptyMessageBody_FailsSoServiceBusRedeliversIt()
    {
        var consumer = NewConsumer();

        await Assert.ThrowsAsync<InvalidOperationException>(() => _bus.DeliverAsync(consumer, BinaryData.FromString("null"), Ct));
    }

    [Theory]
    [InlineData("", "sub")]
    [InlineData("topic", " ")]
    public void WithoutATopicOrSubscription_TheConsumerCannotBeCreated(string topic, string subscription)
    {
        var failure = Assert.Throws<InvalidOperationException>(() => new RecipientSyncConsumer(_bus.Client,
            Options.Create(new RecipientSyncSubscriptionOptions { TopicName = topic, SubscriptionName = subscription }),
            factory.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<RecipientSyncConsumer>.Instance));

        Assert.Contains("RecipientSyncSubscription", failure.Message);
    }

    [Fact]
    public async Task Start_BeginsProcessing_AndStopStopsTheProcessor()
    {
        var consumer = NewConsumer();

        await consumer.StartAsync(Ct);
        await _bus.WaitForProcessingStartAsync(Ct);
        await consumer.StopAsync(Ct);

        _bus.Processor.Verify(p => p.StartProcessingAsync(It.IsAny<CancellationToken>()), Times.Once);
        _bus.Processor.Verify(p => p.StopProcessingAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProcessorErrors_AreLoggedAndDoNotStopTheConsumer()
    {
        var logger = new Mock<ILogger<RecipientSyncConsumer>>();
        var failure = new InvalidOperationException("broker down");

        await ServiceBusHarness.RaiseErrorAsync(NewConsumer(logger.Object), failure, Ct);

        logger.Verify(l => l.Log(LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), failure,
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }
}
