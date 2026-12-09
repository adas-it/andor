using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Andor.Foundation.Infrastructure.Encryption;

/// <summary>A text column kept encrypted; <see cref="Purpose"/> is "Schema.Table.Column" (the converter's purpose).</summary>
public sealed record EncryptedColumn(string Schema, string Table, string Column)
{
    public string Purpose => $"{Schema}.{Table}.{Column}";
}

/// <summary>One row of a column to encrypt.</summary>
public sealed class PlainCell
{
    public Guid Id { get; set; }

    public string? Value { get; set; }
}

/// <summary>
/// Encrypts the plain text that is already in the database, in batches. Idempotent: a value that already starts with
/// <see cref="FieldEncryption.Prefix"/> is skipped, and each update checks that the value did not change meanwhile, so it is safe
/// next to the running service and to several replicas.
/// </summary>
public static class EncryptionBackfill
{
    private const int Batch = 200;

    /// <summary>Encrypts every plain value of <paramref name="columns"/>; returns how many were encrypted.</summary>
    public static async Task<int> RunAsync(DbContext context, IEnumerable<EncryptedColumn> columns, CancellationToken cancellationToken)
    {
        if (!FieldEncryption.Enabled || !context.Database.IsRelational())
        {
            return 0;
        }

        var total = 0;
        foreach (var column in columns)
        {
            while (true)
            {
                var rows = await context.Database.SqlQueryRaw<PlainCell>(
                        $"SELECT TOP ({Batch}) [Id], [{column.Column}] AS [Value] FROM [{column.Schema}].[{column.Table}] " +
                        $"WHERE [{column.Column}] IS NOT NULL AND [{column.Column}] NOT LIKE '{FieldEncryption.Prefix}%'")
                    .ToListAsync(cancellationToken);
                if (rows.Count == 0)
                {
                    break;
                }

                foreach (var row in rows)
                {
                    _ = await context.Database.ExecuteSqlRawAsync(
                        $"UPDATE [{column.Schema}].[{column.Table}] SET [{column.Column}] = {{0}} WHERE [Id] = {{1}} AND [{column.Column}] = {{2}}",
                        [FieldEncryption.Protect(row.Value, column.Purpose)!, row.Id, row.Value!], cancellationToken);
                    total++;
                }
            }
        }

        return total;
    }
}

/// <summary>Runs the backfill of one context shortly after start and then once an hour (rows written by an old replica).</summary>
public sealed class EncryptionBackfillJob<TContext>(IServiceScopeFactory scopes, IReadOnlyCollection<EncryptedColumn> columns,
    ILogger<EncryptionBackfillJob<TContext>> logger) : BackgroundService
    where TContext : DbContext
{
    public TimeSpan FirstDelay { get; init; } = TimeSpan.FromMinutes(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(FirstDelay, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var done = await EncryptionBackfill.RunAsync(scope.ServiceProvider.GetRequiredService<TContext>(), columns, stoppingToken);
                    if (done > 0)
                    {
                        logger.LogInformation("Field encryption: {Count} values encrypted in {Context}", done, typeof(TContext).Name);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Field encryption backfill failed; retrying on the next run");
                }

                await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown.
        }
    }
}
