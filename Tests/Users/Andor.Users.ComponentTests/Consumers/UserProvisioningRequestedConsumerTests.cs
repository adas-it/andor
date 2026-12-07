using System.Reflection;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Users.Application.Commands;
using Andor.Users.Application.Interfaces;
using Andor.Users.Contracts.Requests;
using Andor.Users.Contracts.Responses;
using Andor.Users.Service.Consumers;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Users.ComponentTests.Consumers;

/// <summary>
/// The "request-user-provisioning" queue consumer. Service Bus is replaced by a client and a processor that never
/// connect; messages go straight to the consumer's handler.
/// </summary>
public sealed class UserProvisioningRequestedConsumerTests
{
    private readonly Mock<ServiceBusClient> _client = new();
    private readonly Mock<ServiceBusProcessor> _processor = new();
    private readonly Mock<ServiceBusReceiver> _receiver = new();
    private readonly Mock<IUserCommandsService> _commands = new();
    private readonly IServiceScopeFactory _scopeFactory;
    private CreateUserCommand? _received;

    public UserProvisioningRequestedConsumerTests()
    {
        _client.Setup(c => c.CreateProcessor(It.IsAny<string>())).Returns(_processor.Object);

        var services = new ServiceCollection();
        services.AddScoped(_ => _commands.Object);
        _scopeFactory = services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private UserProvisioningRequestedConsumer NewConsumer(string queue = "request-user-provisioning") => new(
        _client.Object,
        Options.Create(new UserProvisioningQueueOptions { QueueName = queue }),
        _scopeFactory,
        NullLogger<UserProvisioningRequestedConsumer>.Instance);

    private void GivenCreateResult(ApplicationResult<UserPreferencesOutput?> result)
        => _commands.Setup(c => c.CreateUserAsync(It.IsAny<CreateUserCommand>()))
            .Callback<CreateUserCommand>(c => _received = c)
            .ReturnsAsync(result);

    private static UserProvisioningRequestMessage NewMessage(string name = "Ana Maria Silva") => new(
        Guid.NewGuid(), name, "ana@familybudget.test", "ticket-hash", new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        Guid.NewGuid(), true, true, false);

    private async Task<ServiceBusReceivedMessage> DeliverAsync(UserProvisioningRequestedConsumer consumer, object? body)
    {
        var message = ServiceBusModelFactory.ServiceBusReceivedMessage(body: BinaryData.FromObjectAsJson(body), deliveryCount: 1);
        var args = new ProcessMessageEventArgs(message, _receiver.Object, Ct);

        var handler = typeof(UserProvisioningRequestedConsumer)
            .GetMethod("ProcessMessageAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)handler.Invoke(consumer, [args])!;
        return message;
    }

    [Fact]
    public async Task Message_CreatesTheUserSplittingTheNameAndCompletes()
    {
        var message = NewMessage();
        GivenCreateResult(ApplicationResult<UserPreferencesOutput?>.Success());

        var delivered = await DeliverAsync(NewConsumer(), message);

        _received.Should().NotBeNull();
        _received!.Id.Value.Should().Be(message.UserId);
        _received.Email.Value.Should().Be(message.Email);
        _received.FirstName.Should().Be("Ana");
        _received.LastName.Should().Be("Maria Silva");
        _received.PreferredCurrencyId.Should().BeEmpty();
        _received.PreferredLanguageId.Should().Be(message.PreferredLanguageId);
        _received.MarketingOptIn.Should().BeTrue();
        _received.TermsAndConditionsAccepted.Should().BeTrue();
        _received.PrivacyPolicyAccepted.Should().BeFalse();
        _received.PasswordSetupTicketHash.Should().Be("ticket-hash");
        _received.PasswordSetupTicketExpiresAt.Should().Be(message.PasswordSetupTicketExpiresAt);
        _receiver.Verify(r => r.CompleteMessageAsync(delivered, It.IsAny<CancellationToken>()), Times.Once);
        _receiver.Verify(r => r.AbandonMessageAsync(delivered, It.IsAny<IDictionary<string, object>?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Message_FromAnInvite_PassesTheInviteAndTheSkip()
    {
        var inviteId = Guid.NewGuid();
        GivenCreateResult(ApplicationResult<UserPreferencesOutput?>.Success());

        await DeliverAsync(NewConsumer(), NewMessage() with { InviteId = inviteId, SkipPersonalAccount = true });

        _received!.InviteId.Should().Be(inviteId);
        _received.SkipPersonalAccount.Should().BeTrue();
    }

    [Fact]
    public async Task Message_WithoutTheInviteFields_IsASelfSignup()
    {
        GivenCreateResult(ApplicationResult<UserPreferencesOutput?>.Success());

        await DeliverAsync(NewConsumer(), new
        {
            UserId = Guid.NewGuid(), Name = "Ana", Email = "ana@familybudget.test", PreferredLanguageId = Guid.NewGuid(),
            MarketingOptIn = false, TermsAndConditionsAccepted = true, PrivacyPolicyAccepted = true,
        });

        _received!.InviteId.Should().BeNull();
        _received.SkipPersonalAccount.Should().BeFalse();
    }

    [Fact]
    public async Task Message_WithASingleWordName_UsesItAsFirstAndLastName()
    {
        GivenCreateResult(ApplicationResult<UserPreferencesOutput?>.Success());

        await DeliverAsync(NewConsumer(), NewMessage("Madonna"));

        _received!.FirstName.Should().Be("Madonna");
        _received.LastName.Should().Be("Madonna");
    }

    [Fact]
    public async Task Message_WithABlankName_PassesItThroughUnchanged()
    {
        GivenCreateResult(ApplicationResult<UserPreferencesOutput?>.Success());

        await DeliverAsync(NewConsumer(), NewMessage(" "));

        _received!.FirstName.Should().Be(" ");
        _received.LastName.Should().Be(" ");
    }

    [Fact]
    public async Task Message_AbandonsWhenTheUserCannotBeCreated()
    {
        GivenCreateResult(ApplicationResult<UserPreferencesOutput?>.Success().AddError(Errors.Validation()));

        var delivered = await DeliverAsync(NewConsumer(), NewMessage());

        _receiver.Verify(r => r.AbandonMessageAsync(delivered, It.IsAny<IDictionary<string, object>?>(), It.IsAny<CancellationToken>()), Times.Once);
        _receiver.Verify(r => r.CompleteMessageAsync(delivered, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Message_WithAnEmptyBody_Throws()
    {
        var act = () => DeliverAsync(NewConsumer(), null);

        await act.Should().ThrowAsync<InvalidOperationException>();
        _commands.VerifyNoOtherCalls();
    }

    [Fact]
    public void Constructor_WithoutAQueueName_Throws()
    {
        var act = () => NewConsumer(" ");

        act.Should().Throw<InvalidOperationException>().WithMessage("*QueueName*");
    }

    [Fact]
    public async Task ProcessError_IsLoggedWithoutThrowing()
    {
        var consumer = NewConsumer();
        var handler = typeof(UserProvisioningRequestedConsumer)
            .GetMethod("ProcessErrorAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var args = new ProcessErrorEventArgs(
            new InvalidOperationException("boom"), ServiceBusErrorSource.Receive, "ns", "queue", Guid.NewGuid().ToString(), Ct);

        var task = (Task)handler.Invoke(consumer, [args])!;
        await task;

        task.IsCompletedSuccessfully.Should().BeTrue();
    }

    [Fact]
    public async Task Lifecycle_StartsTheProcessorAndStopsItOnShutdown()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _processor.Setup(p => p.StartProcessingAsync(It.IsAny<CancellationToken>()))
            .Callback(() => started.TrySetResult())
            .Returns(Task.CompletedTask);
        var consumer = NewConsumer();

        await consumer.StartAsync(Ct);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await consumer.StopAsync(Ct);

        _processor.Verify(p => p.StartProcessingAsync(It.IsAny<CancellationToken>()), Times.Once);
        _processor.Verify(p => p.StopProcessingAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
