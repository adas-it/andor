using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Data.SqlClient;

namespace Andor.Accounts.Benchmarks;

/// <summary>What the actual execution plan of one statement says.</summary>
internal sealed record PlanSummary(
    string QueryId,
    int Rows,
    long CpuMs,
    long ElapsedMs,
    long LogicalReads,
    long BytesReceived,
    IReadOnlyList<string> ReadsByTable,
    IReadOnlyList<string> Operators,
    IReadOnlyList<string> MissingIndexes,
    string File);

/// <summary>
/// Runs a statement the dashboard issued again, with the same parameters, under <c>SET STATISTICS XML ON</c> and
/// <c>SET STATISTICS IO ON</c> on its own LocalDB connection, and summarizes the actual plan.
/// </summary>
internal static partial class PlanCapture
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";

    [GeneratedRegex(@"Table '(?<table>[^']+)'\. Scan count (?<scans>\d+), logical reads (?<reads>\d+)")]
    private static partial Regex IoLine();

    public static async Task<PlanSummary> CaptureAsync(string queryId, QuerySample query, string directory)
    {
        var messages = new List<string>();
        await using var connection = new SqlConnection(BenchDatabase.ConnectionString);
        connection.InfoMessage += (_, e) => messages.AddRange(e.Errors.Cast<SqlError>().Select(x => x.Message));
        await connection.OpenAsync();

        // 1) as the app runs it: what crosses the wire (TDS bytes of the rows)
        connection.StatisticsEnabled = true;
        _ = await RunAsync(connection, query);
        connection.StatisticsEnabled = false;
        var bytes = Convert.ToInt64(connection.RetrieveStatistics()["BytesReceived"], CultureInfo.InvariantCulture);

        // 2) again with the actual plan and the logical reads
        await using (var set = connection.CreateCommand())
        {
            set.CommandText = "SET STATISTICS IO ON; SET STATISTICS XML ON;";
            _ = await set.ExecuteNonQueryAsync();
        }

        var (rows, plans) = await RunAsync(connection, query);

        var file = Path.Combine(directory, $"{queryId}.sqlplan");
        await File.WriteAllTextAsync(file, plans.LastOrDefault() ?? string.Empty, Encoding.UTF8);

        var reads = messages.Select(m => IoLine().Match(m)).Where(m => m.Success)
            .GroupBy(m => m.Groups["table"].Value)
            .Select(g => (Table: g.Key, Reads: g.Sum(m => long.Parse(m.Groups["reads"].Value, CultureInfo.InvariantCulture)),
                Scans: g.Sum(m => long.Parse(m.Groups["scans"].Value, CultureInfo.InvariantCulture))))
            .Where(x => x.Reads > 0 || x.Scans > 0)
            .OrderByDescending(x => x.Reads)
            .ToList();

        var (cpu, elapsed, operators, missing) = Summarize(plans);
        return new PlanSummary(queryId, rows, cpu, elapsed, reads.Sum(r => r.Reads), bytes,
            reads.Select(r => $"{r.Table}: {r.Reads} reads / {r.Scans} scans").ToList(), operators, missing, Path.GetFileName(file));
    }

    /// <summary>Runs the statement with its parameters; returns the data rows read and any showplan XML returned.</summary>
    private static async Task<(int Rows, List<string> Plans)> RunAsync(SqlConnection connection, QuerySample query)
    {
        var plans = new List<string>();
        var rows = 0;
        await using var command = connection.CreateCommand();
        command.CommandText = query.Sql;
        command.CommandTimeout = 300;
        foreach (var p in query.Parameters)
        {
            var parameter = new SqlParameter(p.ParameterName(), p.Value ?? DBNull.Value)
            {
                Direction = p.Direction,
                Size = p.Size,
                Precision = p.Precision,
                Scale = p.Scale,
            };
            if (p.SqlDbType is { } type)
            {
                parameter.SqlDbType = type;
            }
            else
            {
                parameter.DbType = p.DbType;
            }

            _ = command.Parameters.Add(parameter);
        }

        await using var reader = await command.ExecuteReaderAsync();
        do
        {
            var isPlan = reader.FieldCount == 1 && reader.GetName(0).Contains("Showplan", StringComparison.OrdinalIgnoreCase);
            while (await reader.ReadAsync())
            {
                if (isPlan)
                {
                    plans.Add(reader.GetString(0));
                }
                else
                {
                    rows++;
                    // read every column, as EF does
                    for (var i = 0; i < reader.FieldCount; i++)
                    {
                        _ = reader.GetValue(i);
                    }
                }
            }
        }
        while (await reader.NextResultAsync());

        return (rows, plans);
    }

    private static string ParameterName(this ParameterSnapshot p) => p.Name.StartsWith('@') ? p.Name : "@" + p.Name;

    /// <summary>Scans, seeks with many executions, key lookups, sorts and hash joins with their actual rows; missing indexes.</summary>
    private static (long Cpu, long Elapsed, List<string> Operators, List<string> Missing) Summarize(List<string> plans)
    {
        long cpu = 0, elapsed = 0;
        var operators = new List<string>();
        var missing = new List<string>();
        foreach (var xml in plans)
        {
            var document = XDocument.Parse(xml);
            foreach (var stats in document.Descendants(Ns + "QueryTimeStats"))
            {
                cpu += (long?)stats.Attribute("CpuTime") ?? 0;
                elapsed += (long?)stats.Attribute("ElapsedTime") ?? 0;
            }

            foreach (var op in document.Descendants(Ns + "RelOp"))
            {
                var physical = (string?)op.Attribute("PhysicalOp") ?? string.Empty;
                if (physical is not ("Clustered Index Scan" or "Index Scan" or "Table Scan" or "Key Lookup" or "RID Lookup" or "Sort" or "Hash Match"
                    or "Clustered Index Seek" or "Index Seek" or "Nested Loops" or "Top N Sort"))
                {
                    continue;
                }

                var counters = op.Element(Ns + "RunTimeInformation")?.Elements(Ns + "RunTimeCountersPerThread").ToList() ?? [];
                var actualRows = counters.Sum(c => (long?)c.Attribute("ActualRows") ?? 0);
                var executions = counters.Sum(c => (long?)c.Attribute("ActualExecutions") ?? 0);
                if (physical == "Nested Loops" && executions <= 1 && actualRows < 1000)
                {
                    continue;
                }

                var target = op.Elements().SelectMany(e => e.Elements(Ns + "Object")).FirstOrDefault();
                var name = target is null
                    ? string.Empty
                    : $" {Clean((string?)target.Attribute("Table"))}{(target.Attribute("Index") is { } index ? "." + Clean(index.Value) : string.Empty)}";
                operators.Add($"{physical}{name}: {actualRows} rows, {executions} exec");
            }

            foreach (var group in document.Descendants(Ns + "MissingIndexGroup"))
            {
                var impact = (string?)group.Attribute("Impact") ?? "?";
                foreach (var index in group.Elements(Ns + "MissingIndex"))
                {
                    var columns = index.Elements(Ns + "ColumnGroup")
                        .Select(g => $"{g.Attribute("Usage")?.Value}: {string.Join(", ", g.Elements(Ns + "Column").Select(c => Clean(c.Attribute("Name")?.Value)))}");
                    missing.Add($"{Clean(index.Attribute("Table")?.Value)} (impact {impact}%) {string.Join(" | ", columns)}");
                }
            }
        }

        return (cpu, elapsed, operators, missing.Distinct().ToList());
    }

    private static string Clean(string? name) => (name ?? string.Empty).Replace("[", string.Empty, StringComparison.Ordinal)
        .Replace("]", string.Empty, StringComparison.Ordinal);
}
