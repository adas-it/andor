using Andor.Identity.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Andor.Identity.Infrastructure.Consumers;

/// <summary>
/// Single-responsibility background consumer that persists Identity <see cref="AuditEvent"/>s published by commands
/// and controllers, keeping audit database writes decoupled from the command transaction.
/// </summary>
public sealed class IdentityAuditConsumer(
    ChannelAuditEventPublisher publisher,
    IServiceScopeFactory scopeFactory,
    ILogger<IdentityAuditConsumer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var auditEvent in publisher.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var trail = scope.ServiceProvider.GetRequiredService<AuditTrail>();
                    await trail.WriteAsync(auditEvent, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "IdentityAuditConsumer failed to persist audit action {Action}.", auditEvent.Record.Action);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }
}
