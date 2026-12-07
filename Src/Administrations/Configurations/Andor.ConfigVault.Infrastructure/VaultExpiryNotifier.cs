using System.Text.Json;
using Andor.Communications.Contracts.Requests;
using Andor.ConfigVault.Application;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Configuration;

namespace Andor.ConfigVault.Infrastructure;

/// <summary>Puts the "secret_expiry" request on Communications' queue.</summary>
public sealed class VaultExpiryNotifier(IConfiguration configuration) : IVaultExpiryNotifier
{
    public async Task SendAsync(string connectionString, string email, string items, CancellationToken cancellationToken)
    {
        var queue = configuration["ConfigVault:ExpiryAlert:QueueName"] ?? "request-notification";
        await using var client = new ServiceBusClient(connectionString,
            new ServiceBusClientOptions { TransportType = ServiceBusTransportType.AmqpWebSockets });
        await using var sender = client.CreateSender(queue);
        await sender.SendMessageAsync(Message(Request(email, items)), cancellationToken).ConfigureAwait(false);
    }

    public static RequestNotificationInput Request(string email, string items)
        => new(
            Type: "secret_expiry",
            RecipientEmail: email,
            ContentLanguage: "br",
            Values: new Dictionary<string, string> { ["<items>"] = items },
            Trigger: "configvault");

    private static ServiceBusMessage Message(RequestNotificationInput input)
        => new(JsonSerializer.SerializeToUtf8Bytes(input))
        {
            ContentType = "application/json",
            Subject = nameof(RequestNotificationInput),
            MessageId = Guid.NewGuid().ToString("N"),
        };
}
