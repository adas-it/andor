using Andor.Identity.Infrastructure;
using Andor.Identity.Application;
using Andor.Identity.Domain;
using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Andor.Identity.Infrastructure.Consumers;

/// <summary>
/// Payload of the "request-identity-user" queue. The account is created without a password: the browser sets it later
/// through <c>POST api/account/initial-password</c> with the ticket whose hash travels here.
/// </summary>
/// <param name="PasswordHash">
/// Legacy field of messages published before the password setup ticket existed. Accepted only while such messages may
/// still be on the queue during the deploy — remove it in the follow-up cleanup listed in BACKEND-PENDINGS.md.
/// </param>
internal sealed record IdentityProvisioningRequestedMessage(
    Guid UserId,
    string Email,
    string Name,
    string? PasswordSetupTicketHash = null,
    DateTime? PasswordSetupTicketExpiresAt = null,
    string? PasswordHash = null);

/// <summary>
/// Consumes the dedicated "request-identity-user" queue — published by
/// <c>Andor.Users.Service</c> right after it provisions a User — and creates the corresponding
/// credentials row without a password. Only the hash of the one-time password setup ticket arrives; no
/// password (raw or hashed) is put on the bus. Unlike the old "user-verified-events" topic subscription this replaces, this queue is
/// single-purpose, so there's no envelope/event-name gate to check before deserializing.
/// </summary>
public sealed class IdentityProvisioningConsumer : BackgroundService
{
    private readonly ServiceBusProcessor _processor;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<IdentityProvisioningConsumer> _logger;

    public IdentityProvisioningConsumer(
        ServiceBusClient client,
        IOptions<IdentityProvisioningQueueOptions> options,
        IServiceScopeFactory scopeFactory,
        ILogger<IdentityProvisioningConsumer> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        if (string.IsNullOrWhiteSpace(options.Value.QueueName))
        {
            throw new InvalidOperationException("IdentityProvisioningQueue:QueueName must be configured.");
        }

        _processor = client.CreateProcessor(options.Value.QueueName);
        _processor.ProcessMessageAsync += ProcessMessageAsync;
        _processor.ProcessErrorAsync += ProcessErrorAsync;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _processor.StartProcessingAsync(stoppingToken);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown: the stopping token was cancelled.
        }
        finally
        {
            await _processor.StopProcessingAsync(CancellationToken.None);
        }
    }

    private async Task ProcessMessageAsync(ProcessMessageEventArgs args)
    {
        var message = args.Message.Body.ToObjectFromJson<IdentityProvisioningRequestedMessage>();

        if (message is null)
        {
            await args.DeadLetterMessageAsync(args.Message, "Invalid identity provisioning payload", cancellationToken: args.CancellationToken);
            return;
        }

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, args.CancellationToken);
        var exists = await db.Users.AnyAsync(u => u.Id == message.UserId, args.CancellationToken);

        if (!exists)
        {
            if (await db.Users.AnyAsync(user => user.UserName == message.Email, args.CancellationToken))
            {
                await transaction.RollbackAsync(args.CancellationToken);
                await args.DeadLetterMessageAsync(args.Message, "Username already belongs to another account", cancellationToken: args.CancellationToken);
                return;
            }

            var user = new ApplicationUser
            {
                Id = message.UserId,
                UserName = message.Email,
                FullName = string.IsNullOrWhiteSpace(message.Name) ? null : message.Name.Trim(),
                Email = message.Email,
                PasswordHash = string.IsNullOrEmpty(message.PasswordHash) ? null : message.PasswordHash,
                PasswordSetupTicketHash = message.PasswordSetupTicketHash?.ToLowerInvariant(),
                PasswordSetupTicketExpiresAt = message.PasswordSetupTicketExpiresAt?.ToUniversalTime(),
                Group = IdentityGroups.Users,
            };
            _ = user.AddMembership(IdentityGroups.Users, UserGroupSources.System, DateTime.UtcNow);
            _ = db.Users.Add(user);

            _ = await db.SaveChangesAsync(args.CancellationToken);
        }

        await transaction.CommitAsync(args.CancellationToken);
        await args.CompleteMessageAsync(args.Message, args.CancellationToken);
    }

    private Task ProcessErrorAsync(ProcessErrorEventArgs args)
    {
        _logger.LogError(args.Exception, "Error processing identity provisioning message.");
        return Task.CompletedTask;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // Let ExecuteAsync's finally block call StopProcessingAsync on a still-live processor
        // before we dispose it; disposing first races the message pump and disposes its
        // internal SemaphoreSlim out from under it, crashing the host on shutdown.
        await base.StopAsync(cancellationToken);
        await _processor.DisposeAsync();
    }
}

/// <summary>
/// Deliberately its own connection, separate from any other Service Bus config in this app: this
/// queue is meant to carry a Listen-only SAS scoped to just "request-identity-user", not the
/// broader credential other parts of the app might use.
/// </summary>
public sealed class IdentityProvisioningQueueOptions
{
    public const string SectionName = "IdentityProvisioningQueue";

    public string? FullyQualifiedNamespace { get; set; }
    public string? ConnectionString { get; set; }
    public string QueueName { get; set; } = string.Empty;
}
