using System.Reflection;
using Andor.Onboarding.Service.Consumers;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Onboarding.ComponentTests.Consumers;

/// <summary>
/// Start/stop, misconfiguration, bad payload and error-handler behavior shared by the Onboarding consumers
/// that the per-consumer tests do not exercise.
/// </summary>
public sealed class OnboardingConsumerLifecycleTests
{
    private readonly ServiceBusHarness _bus = new();
    private readonly IServiceScopeFactory _scopeFactory = new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();

    public static TheoryData<string> Consumers => ["UserCreated", "SignupCodeGenerated", "UserProvisioningRequest"];

    private (object Consumer, Mock<ILogger> Logger) Create(string kind, bool configured = true)
    {
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var scopes = _scopeFactory;
        object consumer = kind switch
        {
            "UserCreated" => new UserCreatedConsumer(_bus.Client,
                Options.Create(configured ? new UserCreatedSubscriptionOptions { TopicName = "t", SubscriptionName = "s" } : new UserCreatedSubscriptionOptions()),
                scopes, new TestLogger<UserCreatedConsumer>(logger.Object)),
            "SignupCodeGenerated" => new SignupCodeGeneratedConsumer(_bus.Client,
                Options.Create(configured ? new UserVerifiedSubscriptionOptions { TopicName = "t", SubscriptionName = "s" } : new UserVerifiedSubscriptionOptions()),
                scopes, new TestLogger<SignupCodeGeneratedConsumer>(logger.Object)),
            _ => new UserProvisioningRequestConsumer(_bus.Client,
                Options.Create(configured ? new UserProvisioningRequestSubscriptionOptions { TopicName = "t", SubscriptionName = "s" } : new UserProvisioningRequestSubscriptionOptions()),
                scopes, new TestLogger<UserProvisioningRequestConsumer>(logger.Object)),
        };
        return (consumer, logger);
    }

    [Theory]
    [MemberData(nameof(Consumers))]
    public void MissingSubscriptionSettings_StopTheServiceFromStarting(string kind)
    {
        var create = () => Create(kind, configured: false);

        create.Should().Throw<InvalidOperationException>().WithMessage("*TopicName and SubscriptionName must be configured*");
    }

    [Theory]
    [MemberData(nameof(Consumers))]
    public async Task StartingAndStoppingTheService_DrivesTheProcessor(string kind)
    {
        var consumer = (BackgroundService)Create(kind).Consumer;

        await consumer.StartAsync(TestContext.Current.CancellationToken);
        await _bus.WaitForProcessingStartAsync(TestContext.Current.CancellationToken);
        await consumer.StopAsync(TestContext.Current.CancellationToken);

        _bus.Processor.Verify(p => p.StartProcessingAsync(It.IsAny<CancellationToken>()), Times.Once());
        _bus.Processor.Verify(p => p.StopProcessingAsync(It.IsAny<CancellationToken>()), Times.Once());
    }

    [Theory]
    [MemberData(nameof(Consumers))]
    public async Task AnEmptyBody_ThrowsSoTheBrokerRedelivers(string kind)
    {
        var consumer = Create(kind).Consumer;

        var deliver = () => _bus.DeliverAsync(consumer, null, BinaryData.FromString("null"), TestContext.Current.CancellationToken);

        await deliver.Should().ThrowAsync<InvalidOperationException>().WithMessage("*body is empty*");
    }

    [Theory]
    [MemberData(nameof(Consumers))]
    public async Task ProcessingErrors_AreLoggedAsErrors(string kind)
    {
        var (consumer, logger) = Create(kind);
        var failure = new InvalidOperationException("boom");
        var args = new ProcessErrorEventArgs(failure, ServiceBusErrorSource.Receive, "ns", "entity", TestContext.Current.CancellationToken);

        var handler = consumer.GetType().GetMethod("ProcessErrorAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)handler.Invoke(consumer, [args])!;

        logger.Verify(l => l.Log(LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), failure,
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once());
    }

    /// <summary>Typed logger that forwards to a mock so calls can be verified.</summary>
    private sealed class TestLogger<T>(ILogger inner) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
            => inner.Log(logLevel, eventId, state, exception, formatter);
    }
}
