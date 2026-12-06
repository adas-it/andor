using Andor.Accounts.Infrastructure.Context;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Benchmarks;

/// <summary>
/// The throwaway benchmark database. LocalDB with Windows authentication only: no credentials, never another server.
/// </summary>
internal static class BenchDatabase
{
    public const string Name = "AndorDashboardBench";

    public const string ConnectionString =
        $"Server=(localdb)\\MSSQLLocalDB;Database={Name};Trusted_Connection=True;TrustServerCertificate=True";

    private const string MasterConnectionString =
        "Server=(localdb)\\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True";

    public static DbContextOptions<AccountsContext> Options()
        => new DbContextOptionsBuilder<AccountsContext>().UseSqlServer(ConnectionString, sql => sql.CommandTimeout(300)).Options;

    /// <summary>Drops the benchmark database (if any) and creates it again with every Accounts migration.</summary>
    public static async Task RecreateAsync()
    {
        Guard();
        await DropAsync();
        await using var context = new AccountsContext(Options());
        await context.Database.MigrateAsync();
    }

    /// <summary>A full backup of the benchmark database to <paramref name="file"/> (overwritten).</summary>
    public static async Task BackupAsync(string file)
    {
        Guard();
        await ExecuteOnMasterAsync($"BACKUP DATABASE [{Name}] TO DISK = @file WITH INIT, FORMAT", file);
    }

    /// <summary>Replaces the benchmark database with the backup in <paramref name="file"/>, then applies the pending Accounts migrations.</summary>
    public static async Task RestoreAsync(string file)
    {
        Guard();
        await DropAsync();
        await ExecuteOnMasterAsync($"RESTORE DATABASE [{Name}] FROM DISK = @file WITH REPLACE", file);
        await using var context = new AccountsContext(Options());
        await context.Database.MigrateAsync();
    }

    private static async Task ExecuteOnMasterAsync(string sql, string file)
    {
        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(MasterConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 600;
        _ = command.Parameters.AddWithValue("@file", file);
        _ = await command.ExecuteNonQueryAsync();
    }

    public static async Task DropAsync()
    {
        Guard();
        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(MasterConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
                               IF DB_ID(N'{Name}') IS NOT NULL
                               BEGIN
                                   ALTER DATABASE [{Name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                                   DROP DATABASE [{Name}];
                               END
                               """;
        _ = await command.ExecuteNonQueryAsync();
    }

    /// <summary>Refuses to run against anything but the LocalDB benchmark database.</summary>
    private static void Guard()
    {
        var builder = new SqlConnectionStringBuilder(ConnectionString);
        if (!builder.DataSource.StartsWith("(localdb)", StringComparison.OrdinalIgnoreCase) || builder.InitialCatalog != Name ||
            !builder.IntegratedSecurity)
        {
            throw new InvalidOperationException("The benchmark only runs against the LocalDB benchmark database.");
        }
    }
}
