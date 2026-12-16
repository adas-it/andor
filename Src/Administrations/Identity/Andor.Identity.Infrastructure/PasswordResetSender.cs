using System.Text.Json;
using Andor.Identity.Application;
using Azure.Messaging.ServiceBus;

namespace Andor.Identity.Infrastructure;

/// <summary>
/// Puts the "password_reset" request on Communications' queue. Needs <c>ServiceBus:Queues:RequestNotification</c> and
/// <c>Identity:PublicUrl</c>; the link is never built from the request, whose host a caller controls.
/// </summary>
public sealed class PasswordResetSender : IPasswordResetSender, IAsyncDisposable
{
    private readonly ILogger<PasswordResetSender> _logger;
    private readonly ServiceBusClient? _client;
    private readonly ServiceBusSender? _sender;
    private readonly string? _publicUrl;

    public PasswordResetSender(IConfiguration configuration, ILogger<PasswordResetSender> logger)
    {
        _logger = logger;
        var queue = configuration.GetSection("ServiceBus:Queues:RequestNotification");
        var connectionString = queue["ConnectionString"];
        var queueName = queue["QueueName"];
        _publicUrl = Uri.TryCreate(configuration["Identity:PublicUrl"], UriKind.Absolute, out var url)
            && (url.Scheme == Uri.UriSchemeHttps || url.IsLoopback)
                ? url.AbsoluteUri.TrimEnd('/')
                : null;

        if (_publicUrl is null || string.IsNullOrWhiteSpace(queueName) || connectionString?.StartsWith("Endpoint=", StringComparison.OrdinalIgnoreCase) != true)
            return;

        _client = new ServiceBusClient(connectionString, new ServiceBusClientOptions { TransportType = ServiceBusTransportType.AmqpWebSockets });
        _sender = _client.CreateSender(queueName);
    }

    public bool IsAvailable => _sender is not null;

    public void Send(Guid userId, string email, string? name, string ticket, string? acceptLanguage, string? client = null)
    {
        if (_sender is null)
            return;

        _ = SendAsync(Message(Request(_publicUrl!, userId, email, name, ticket, acceptLanguage, client)), userId);
    }

    public static RequestNotificationInput Request(
        string publicUrl, Guid userId, string email, string? name, string ticket, string? acceptLanguage, string? client = null)
        => new(
            Type: "password_reset",
            RecipientEmail: email,
            ContentLanguage: Language(acceptLanguage),
            Values: new Dictionary<string, string>
            {
                ["<name>"] = name ?? string.Empty,
                ["<link>"] = $"{publicUrl}/account/reset-password?user={userId:D}&ticket={ticket}"
                    + (string.IsNullOrWhiteSpace(client) ? string.Empty : $"&client={Uri.EscapeDataString(client)}"),
            },
            Trigger: "identity");

    /// <summary>The template language of the browser's first preference: Portuguese, Spanish or English.</summary>
    public static string Language(string? acceptLanguage)
    {
        var first = acceptLanguage?.TrimStart() ?? string.Empty;
        if (first.StartsWith("pt", StringComparison.OrdinalIgnoreCase))
            return "br";

        return first.StartsWith("es", StringComparison.OrdinalIgnoreCase) ? "es" : "en";
    }

    private static ServiceBusMessage Message(RequestNotificationInput input)
        => new(JsonSerializer.SerializeToUtf8Bytes(input))
        {
            ContentType = "application/json",
            Subject = nameof(RequestNotificationInput),
            MessageId = Guid.NewGuid().ToString("N"),
        };

    private async Task SendAsync(ServiceBusMessage message, Guid userId)
    {
        try
        {
            await _sender!.SendMessageAsync(message);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "The password reset e-mail of user {UserId} could not be queued.", userId);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_client is not null)
            await _client.DisposeAsync();
    }
}
