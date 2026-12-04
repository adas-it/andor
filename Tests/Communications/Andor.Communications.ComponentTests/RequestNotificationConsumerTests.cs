using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Service.Consumers;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Net.Http.Json;

namespace Andor.Communications.ComponentTests;

/// <summary>How the "request-notification" consumer settles each message, with Service Bus replaced by fakes.</summary>
public class RequestNotificationConsumerTests(CommunicationsApiFactory factory) : IClassFixture<CommunicationsApiFactory>
{
    [Fact]
    public async Task AcceptedRequest_IsCompleted()
    {
        var type = await CreateTypeAsync();

        var args = await ConsumeAsync(new RequestNotificationInput(Type: type, RecipientEmail: "ana@example.com",
            ContentLanguage: "en"));

        args.Settlement.Should().Be("completed");
    }

    [Fact]
    public async Task RecipientNotSyncedYet_IsAbandonedForRedelivery()
    {
        var type = await CreateTypeAsync();

        var args = await ConsumeAsync(new RequestNotificationInput(Type: type, UserId: Guid.NewGuid()));

        args.Settlement.Should().Be("abandoned");
    }

    [Fact]
    public async Task UnknownType_IsDeadLettered()
    {
        var args = await ConsumeAsync(new RequestNotificationInput(Type: "does_not_exist",
            RecipientEmail: "ana@example.com", ContentLanguage: "en"));

        args.Settlement.Should().Be("dead-lettered");
    }

    private async Task<string> CreateTypeAsync()
    {
        using var client = factory.CreateAuthenticatedClient();
        var key = $"t_{Guid.NewGuid():N}"[..20];
        var created = await client.PostAsJsonAsync("v1/notification-types",
            new CreateNotificationTypeInput(key, "Consumer type", 1, ["email"]), ComponentTestJson.Options);
        var type = (await created.Content.ReadFromJsonAsync<DefaultResponse<NotificationTypeOutput>>(ComponentTestJson.Options))!.Data!;
        var template = await client.PostAsJsonAsync($"v1/notification-types/{type.Id}/templates",
            new NotificationTemplateInput("email", "default", "en", "Hello", "Hello", true), ComponentTestJson.Options);
        template.EnsureSuccessStatusCode();

        return key;
    }

    private async Task<RecordingArgs> ConsumeAsync(RequestNotificationInput input)
    {
        var processor = new FakeProcessor();
        using var consumer = new RequestNotificationConsumer(new FakeClient(processor),
            Options.Create(new RequestNotificationQueueOptions()),
            factory.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<RequestNotificationConsumer>.Instance);
        var message = ServiceBusModelFactory.ServiceBusReceivedMessage(
            body: BinaryData.FromObjectAsJson(input), messageId: Guid.NewGuid().ToString("N"));
        var args = new RecordingArgs(message);

        await processor.DeliverAsync(args);

        return args;
    }

    private sealed class FakeClient(ServiceBusProcessor processor) : ServiceBusClient
    {
        public override ServiceBusProcessor CreateProcessor(string queueName) => processor;
    }

    private sealed class FakeProcessor : ServiceBusProcessor
    {
        public Task DeliverAsync(ProcessMessageEventArgs args) => OnProcessMessageAsync(args);
    }

    private sealed class FakeReceiver : ServiceBusReceiver;

    private sealed class RecordingArgs(ServiceBusReceivedMessage message)
        : ProcessMessageEventArgs(message, new FakeReceiver(), CancellationToken.None)
    {
        public string? Settlement { get; private set; }

        public override Task CompleteMessageAsync(ServiceBusReceivedMessage message,
            CancellationToken cancellationToken = default) => Settle("completed");

        public override Task AbandonMessageAsync(ServiceBusReceivedMessage message,
            IDictionary<string, object>? propertiesToModify = null,
            CancellationToken cancellationToken = default) => Settle("abandoned");

        public override Task DeadLetterMessageAsync(ServiceBusReceivedMessage message, string deadLetterReason,
            string? deadLetterErrorDescription = null,
            CancellationToken cancellationToken = default) => Settle("dead-lettered");

        private Task Settle(string settlement)
        {
            Settlement = settlement;
            return Task.CompletedTask;
        }
    }
}
