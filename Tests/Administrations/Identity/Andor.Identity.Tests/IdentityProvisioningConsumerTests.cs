using System.Reflection;
using System.Text.Json;
using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Andor.Identity.Infrastructure.Consumers;
using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Identity.Tests;

/// <summary>The consumer of the "request-identity-user" queue, driven with received messages and a faked receiver.</summary>
public sealed class IdentityProvisioningConsumerTests : IAsyncDisposable
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private readonly ServiceProvider _services;
    private readonly Mock<ServiceBusReceiver> _receiver = new();
    private readonly Mock<ServiceBusProcessor> _processor = new();
    private readonly IdentityProvisioningConsumer _consumer;

    public IdentityProvisioningConsumerTests()
    {
        var database = Guid.NewGuid().ToString("N");
        _services = new ServiceCollection()
            .AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(database)
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)))
            .BuildServiceProvider();
        var client = new Mock<ServiceBusClient>();
        client.Setup(item => item.CreateProcessor("request-identity-user")).Returns(_processor.Object);
        _consumer = new IdentityProvisioningConsumer(
            client.Object,
            Options.Create(new IdentityProvisioningQueueOptions { QueueName = "request-identity-user" }),
            _services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<IdentityProvisioningConsumer>.Instance);
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    private Task Process(object? payload, string? raw = null)
    {
        var message = ServiceBusModelFactory.ServiceBusReceivedMessage(
            body: BinaryData.FromString(raw ?? JsonSerializer.Serialize(payload)));
        var args = new ProcessMessageEventArgs(message, _receiver.Object, Ct);
        var handler = typeof(IdentityProvisioningConsumer).GetMethod("ProcessMessageAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        return (Task)handler.Invoke(_consumer, [args])!;
    }

    private async Task<List<ApplicationUser>> UsersAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Include(user => user.Memberships).ToListAsync(Ct);
    }

    [Fact]
    public async Task A_provisioning_request_creates_the_account_without_a_password_and_completes_the_message()
    {
        var id = Guid.NewGuid();
        var hash = PasswordSetupTicket.Hash("ticket-value");
        var expires = new DateTime(2099, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        await Process(new { UserId = id, Email = "ana@example.test", Name = "  Ana  ", PasswordSetupTicketHash = hash.ToUpperInvariant(), PasswordSetupTicketExpiresAt = expires });

        var user = (await UsersAsync()).Should().ContainSingle().Subject;
        user.Id.Should().Be(id);
        user.UserName.Should().Be("ana@example.test");
        user.FullName.Should().Be("Ana");
        user.PasswordHash.Should().BeNull();
        user.PasswordSetupTicketHash.Should().Be(hash);
        user.PasswordSetupTicketExpiresAt.Should().Be(expires);
        user.Group.Should().Be(IdentityGroups.Users);
        user.Memberships.Should().ContainSingle(membership => membership.Group == IdentityGroups.Users && membership.Source == UserGroupSources.System);
        _receiver.Verify(item => item.CompleteMessageAsync(It.IsAny<ServiceBusReceivedMessage>(), Ct), Times.Once);
    }

    [Fact]
    public async Task A_blank_name_is_stored_as_no_name()
    {
        await Process(new { UserId = Guid.NewGuid(), Email = "blank@example.test", Name = " " });

        (await UsersAsync()).Should().ContainSingle().Which.FullName.Should().BeNull();
    }

    [Fact]
    public async Task Redelivering_a_request_for_an_existing_account_changes_nothing_and_completes_again()
    {
        var id = Guid.NewGuid();
        await Process(new { UserId = id, Email = "again@example.test", Name = "First" });

        await Process(new { UserId = id, Email = "again@example.test", Name = "Second" });

        (await UsersAsync()).Should().ContainSingle().Which.FullName.Should().Be("First");
        _receiver.Verify(item => item.CompleteMessageAsync(It.IsAny<ServiceBusReceivedMessage>(), Ct), Times.Exactly(2));
    }

    [Fact]
    public async Task A_user_name_that_belongs_to_another_account_is_dead_lettered()
    {
        await Process(new { UserId = Guid.NewGuid(), Email = "taken@example.test", Name = "Owner" });

        await Process(new { UserId = Guid.NewGuid(), Email = "taken@example.test", Name = "Intruder" });

        (await UsersAsync()).Should().ContainSingle().Which.FullName.Should().Be("Owner");
        _receiver.Verify(item => item.DeadLetterMessageAsync(
            It.IsAny<ServiceBusReceivedMessage>(), "Username already belongs to another account", (string?)null, Ct), Times.Once);
        _receiver.Verify(item => item.CompleteMessageAsync(It.IsAny<ServiceBusReceivedMessage>(), Ct), Times.Once);
    }

    [Fact]
    public async Task A_payload_that_is_not_a_request_is_dead_lettered()
    {
        await Process(null, raw: "null");

        (await UsersAsync()).Should().BeEmpty();
        _receiver.Verify(item => item.DeadLetterMessageAsync(
            It.IsAny<ServiceBusReceivedMessage>(), "Invalid identity provisioning payload", (string?)null, Ct), Times.Once);
    }

    [Fact]
    public async Task The_consumer_processes_while_running_and_stops_the_processor_on_shutdown()
    {
        // BackgroundService.StartAsync does not wait for ExecuteAsync to reach the processor, so wait for it.
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _processor.Setup(item => item.StartProcessingAsync(It.IsAny<CancellationToken>()))
            .Callback(() => started.TrySetResult())
            .Returns(Task.CompletedTask);

        await _consumer.StartAsync(Ct);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        _processor.Verify(item => item.StartProcessingAsync(It.IsAny<CancellationToken>()), Times.Once);
        _processor.Verify(item => item.StopProcessingAsync(It.IsAny<CancellationToken>()), Times.Never);

        await _consumer.StopAsync(Ct);

        _processor.Verify(item => item.StopProcessingAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task A_processing_error_is_logged_and_does_not_stop_the_consumer()
    {
        var handler = typeof(IdentityProvisioningConsumer).GetMethod("ProcessErrorAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var args = new ProcessErrorEventArgs(
            new InvalidOperationException("boom"), ServiceBusErrorSource.Receive, "test.servicebus.windows.net", "request-identity-user", "id", Ct);

        var task = (Task)handler.Invoke(_consumer, [args])!;

        await task;
        task.IsCompletedSuccessfully.Should().BeTrue();
    }

    [Fact]
    public void A_consumer_needs_a_queue_name()
    {
        var create = () => new IdentityProvisioningConsumer(
            Mock.Of<ServiceBusClient>(), Options.Create(new IdentityProvisioningQueueOptions()),
            _services.GetRequiredService<IServiceScopeFactory>(), NullLogger<IdentityProvisioningConsumer>.Instance);

        create.Should().Throw<InvalidOperationException>().WithMessage("*QueueName*");
    }
}
