using System.Reflection;
using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Onboarding.Application.Interfaces;
using Andor.Onboarding.Service.Consumers;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Onboarding.ComponentTests.Consumers;

/// <summary>
/// The consumers that turn Users/Onboarding events into communication requests: the welcome e-mail
/// (UserCreatedDomainEvent) and the sign-up verification code (SignupCodeGenerated). Service Bus is
/// replaced by a processor that never connects; messages go straight to the consumer's handler.
/// </summary>
public sealed class CommunicationRequestConsumerTests
{
    private readonly Mock<ServiceBusClient> _client = new();
    private readonly Mock<ServiceBusReceiver> _receiver = new();
    private readonly Mock<ICommunicationRequestClient> _communications = new();
    private readonly IServiceScopeFactory _scopeFactory;

    public CommunicationRequestConsumerTests()
    {
        _client.Setup(c => c.CreateProcessor(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(new Mock<ServiceBusProcessor>().Object);

        var services = new ServiceCollection();
        services.AddScoped(_ => _communications.Object);
        _scopeFactory = services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    [Fact]
    public async Task UserCreated_RequestsTheWelcomeForTheUserAndCompletes()
    {
        var userId = Guid.NewGuid();
        GivenRequestsResultIn(DomainResult.Success());

        var message = await DeliverAsync(NewUserCreatedConsumer(),
            new { EventName = "UserCreatedDomainEvent", UserId = userId });

        _communications.Verify(c => c.RequestAsync("welcome", userId, null, null, null, It.IsAny<CancellationToken>()),
            Times.Once);
        VerifyCompleted(message, Times.Once());
        VerifyAbandoned(message, Times.Never());
    }

    [Fact]
    public async Task UserCreated_AbandonsTheMessageWhenTheRequestFails()
    {
        GivenRequestsResultIn(DomainResult.Failure([new Notification("Type", "unknown", CommonErrorCodes.Validation)]));

        var message = await DeliverAsync(NewUserCreatedConsumer(),
            new { EventName = "UserCreatedDomainEvent", UserId = Guid.NewGuid() });

        VerifyAbandoned(message, Times.Once());
        VerifyCompleted(message, Times.Never());
    }

    [Fact]
    public async Task UserCreated_CompletesOtherEventsWithoutRequestingAnything()
    {
        var message = await DeliverAsync(NewUserCreatedConsumer(),
            new { EventName = "UserUpdatedDomainEvent", UserId = Guid.NewGuid() });

        _communications.VerifyNoOtherCalls();
        VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task SignupCodeGenerated_SendsTheCodeToTheRecipientInTheirLanguage()
    {
        GivenRequestsResultIn(DomainResult.Success());

        var message = await DeliverAsync(NewSignupCodeConsumer(), new
        {
            EventName = "SignupCodeGenerated",
            UserId = Guid.NewGuid(),
            Name = "Ana",
            Email = "ana@familybudget.test",
            Code = "123456",
            PreferredLanguage = "pt-BR",
        });

        _communications.Verify(c => c.RequestAsync(
                "signup_verification_code",
                null,
                "ana@familybudget.test",
                "pt-BR",
                It.Is<Dictionary<string, string>>(v => v["<code>"] == "123456" && v["<name>"] == "Ana"),
                It.IsAny<CancellationToken>()),
            Times.Once);
        VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task SignupCodeGenerated_FallsBackToEnglishAndAbandonsWhenTheRequestFails()
    {
        GivenRequestsResultIn(DomainResult.Failure([new Notification("Type", "unknown", CommonErrorCodes.Validation)]));

        var message = await DeliverAsync(NewSignupCodeConsumer(), new
        {
            EventName = "SignupCodeGenerated",
            UserId = Guid.NewGuid(),
            Name = "Ana",
            Email = "ana@familybudget.test",
            Code = "123456",
            PreferredLanguage = "",
        });

        _communications.Verify(c => c.RequestAsync(
                "signup_verification_code", null, "ana@familybudget.test", "en",
                It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()),
            Times.Once);
        VerifyAbandoned(message, Times.Once());
        VerifyCompleted(message, Times.Never());
    }

    private UserCreatedConsumer NewUserCreatedConsumer() => new(
        _client.Object,
        Options.Create(new UserCreatedSubscriptionOptions { TopicName = "users", SubscriptionName = "onboarding" }),
        _scopeFactory,
        NullLogger<UserCreatedConsumer>.Instance);

    private SignupCodeGeneratedConsumer NewSignupCodeConsumer() => new(
        _client.Object,
        Options.Create(new UserVerifiedSubscriptionOptions { TopicName = "user-verified", SubscriptionName = "onboarding" }),
        _scopeFactory,
        NullLogger<SignupCodeGeneratedConsumer>.Instance);

    private void GivenRequestsResultIn(DomainResult result)
        => _communications.Setup(c => c.RequestAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(),
                It.IsAny<string?>(), It.IsAny<Dictionary<string, string>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);

    private async Task<ServiceBusReceivedMessage> DeliverAsync(object consumer, object body)
    {
        var message = ServiceBusModelFactory.ServiceBusReceivedMessage(body: BinaryData.FromObjectAsJson(body), deliveryCount: 1);
        var args = new ProcessMessageEventArgs(message, _receiver.Object, TestContext.Current.CancellationToken);

        var handler = consumer.GetType().GetMethod("ProcessMessageAsync", BindingFlags.Instance | BindingFlags.NonPublic)
                      ?? throw new InvalidOperationException($"{consumer.GetType().Name} has no ProcessMessageAsync handler.");
        var running = handler.Invoke(consumer, [args]) as Task
                      ?? throw new InvalidOperationException("The handler does not return a Task.");
        await running;
        return message;
    }

    private void VerifyCompleted(ServiceBusReceivedMessage message, Times times)
        => _receiver.Verify(r => r.CompleteMessageAsync(message, It.IsAny<CancellationToken>()), times);

    private void VerifyAbandoned(ServiceBusReceivedMessage message, Times times)
        => _receiver.Verify(r => r.AbandonMessageAsync(message, It.IsAny<IDictionary<string, object>?>(), It.IsAny<CancellationToken>()), times);
}
