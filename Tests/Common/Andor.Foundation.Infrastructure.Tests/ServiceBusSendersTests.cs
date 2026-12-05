using Andor.Foundation.Application;
using Andor.Foundation.Infrastructure.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Foundation.Infrastructure.Tests;

public class ServiceBusSendersTests
{
    [Fact]
    public async Task AQueueEntryWithoutAName_DoesNotBreakTheOtherSenders()
    {
        const string connection = "Endpoint=sb://tests.servicebus.windows.net/;SharedAccessKeyName=k;SharedAccessKey=a2V5";
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServiceBus:TopicName"] = "topic",
            ["ServiceBus:ConnectionString"] = connection,
            ["ServiceBus:Queues:Known:QueueName"] = "known",
            ["ServiceBus:Queues:Leftover:ConnectionString"] = connection,
        }).Build();
        await using var services = new ServiceCollection()
            .AddLogging()
            .WithAzureServiceBusMessaging(configuration)
            .BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();

        var sender = scope.ServiceProvider.GetRequiredService<IMessageSenderInterface>();
        var sendToLeftover = () => sender.QueueSendAsync("Leftover", new { }, "id", CancellationToken.None);

        await sendToLeftover.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Leftover*");
    }
}
