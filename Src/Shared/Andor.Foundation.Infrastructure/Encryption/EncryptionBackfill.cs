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

/// <summary>Where the plain cells are read and replaced (the database; a fake in tests).</summary>
public interface IPlainCellStore
{
    /// <summary>The next rows of <paramref name="column"/> that are not encrypted yet.</summary>
    Task<IReadOnlyList<PlainCell>> NextBatchAsync(EncryptedColumn column, int take, CancellationToken cancellationToken);

    /// <summary>Replaces the value of one row, only if it is still <paramref name="old"/> (nobody wrote meanwhile).</summary>
    Task ReplaceAsync(EncryptedColumn column, Guid id, string old, string encrypted, CancellationToken cancellationToken);
}

/// <summary>The SQL Server store: plain SQL on the table, so the context's converters and filters do not get in the way.</summary>
public sealed partial class RelationalPlainCellStore(DbContext context) : IPlainCellStore
{
    [System.Text.RegularExpressions.GeneratedRegex("^[A-Za-z][A-Za-z0-9_]*$")]
    private static partial System.Text.RegularExpressions.Regex Identifier();

    /// <summary>Table and column names come from the code's own list, never from input; anything but a plain name is refused anyway.</summary>
    private static string Quote(string name)
        => Identifier().IsMatch(name) ? $"[{name}]" : throw new ArgumentException("Invalid SQL identifier.", nameof(name));

    private static string Target(EncryptedColumn column) => $"{Quote(column.Schema)}.{Quote(column.Table)}";

    public async Task<IReadOnlyList<PlainCell>> NextBatchAsync(EncryptedColumn column, int take, CancellationToken cancellationToken)
        => await context.Database.SqlQueryRaw<PlainCell>(
                $"SELECT TOP ({take}) [Id], {Quote(column.Column)} AS [Value] FROM {Target(column)} " +
                $"WHERE {Quote(column.Column)} IS NOT NULL AND {Quote(column.Column)} NOT LIKE '{FieldEncryption.Prefix}%'")
            .ToListAsync(cancellationToken);

    public async Task ReplaceAsync(EncryptedColumn column, Guid id, string old, string encrypted, CancellationToken cancellationToken)
        => _ = await context.Database.ExecuteSqlRawAsync(
            $"UPDATE {Target(column)} SET {Quote(column.Column)} = {{0}} WHERE [Id] = {{1}} AND {Quote(column.Column)} = {{2}}",
            [encrypted, id, old], cancellationToken);
}

/// <summary>
/// Encrypts the plain text that is already in the database, in batches. Idempotent: a value that already starts with
/// <see cref="FieldEncryption.Prefix"/> is skipped, and each update checks that the value did not change meanwhile, so it is safe
/// next to the running service and to several replicas.
/// </summary>
public static class EncryptionBackfill
{
    private const int Batch = 200;

    /// <summary>Encrypts every plain value of <paramref name="columns"/> of a SQL Server context; returns how many were encrypted.</summary>
    public static async Task<int> RunAsync(DbContext context, IEnumerable<EncryptedColumn> columns, CancellationToken cancellationToken)
        => FieldEncryption.Enabled && context.Database.IsRelational()
            ? await RunAsync(new RelationalPlainCellStore(context), columns, cancellationToken)
            : 0;

    public static async Task<int> RunAsync(IPlainCellStore store, IEnumerable<EncryptedColumn> columns, CancellationToken cancellationToken)
    {
        if (!FieldEncryption.Enabled)
        {
            return 0;
        }

        var total = 0;
        foreach (var column in columns)
        {
            while (true)
            {
                var rows = await store.NextBatchAsync(column, Batch, cancellationToken);
                if (rows.Count == 0)
                {
                    break;
                }

                foreach (var row in rows)
                {
                    await store.ReplaceAsync(column, row.Id, row.Value!, FieldEncryption.Protect(row.Value, column.Purpose)!, cancellationToken);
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
