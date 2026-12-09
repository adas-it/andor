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
public sealed class RelationalPlainCellStore(DbContext context) : IPlainCellStore
{
    // Constant statements: the table and column reach them as parameters and are quoted by the server (QUOTENAME), so no
    // SQL text is ever built from a value.
    private const string Next = """
        DECLARE @sql nvarchar(max) = N'SELECT TOP (' + CAST(@take AS nvarchar(10)) + N') [Id], ' + QUOTENAME(@column) + N' AS [Value] FROM '
            + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) + N' WHERE ' + QUOTENAME(@column) + N' IS NOT NULL AND '
            + QUOTENAME(@column) + N' NOT LIKE @prefix + N''%''';
        EXEC sp_executesql @sql, N'@prefix nvarchar(20)', @prefix = @prefix;
        """;

    private const string Replace = """
        DECLARE @sql nvarchar(max) = N'UPDATE ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) + N' SET ' + QUOTENAME(@column)
            + N' = @value WHERE [Id] = @id AND ' + QUOTENAME(@column) + N' = @old';
        EXEC sp_executesql @sql, N'@value nvarchar(max), @id uniqueidentifier, @old nvarchar(max)', @value = @value, @id = @id, @old = @old;
        """;

    public async Task<IReadOnlyList<PlainCell>> NextBatchAsync(EncryptedColumn column, int take, CancellationToken cancellationToken)
        => await context.Database.SqlQueryRaw<PlainCell>(Next, Params(column, ("take", take), ("prefix", FieldEncryption.Prefix)))
            .ToListAsync(cancellationToken);

    public async Task ReplaceAsync(EncryptedColumn column, Guid id, string old, string encrypted, CancellationToken cancellationToken)
        => _ = await context.Database.ExecuteSqlRawAsync(Replace, Params(column, ("value", encrypted), ("id", id), ("old", old)),
            cancellationToken);

    private static object[] Params(EncryptedColumn column, params (string Name, object Value)[] more)
        => [.. new (string Name, object Value)[] { ("schema", column.Schema), ("table", column.Table), ("column", column.Column) }
                .Concat(more).Select(p => new Microsoft.Data.SqlClient.SqlParameter(p.Name, p.Value))];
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
