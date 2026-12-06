// Dashboard performance baseline (Azure Boards Epic #265 "Dashboard performance", Feature F1 #266).
//
// Measures GET v1/account/{accountId}/dashboard through the real Accounts service (Program.cs, DI from the Binder,
// authorization policies, controllers, EF Core) in a TestServer, against a throwaway LocalDB database, split by stage
// (every service the dashboard calls), by database command (time, rows, SQL) and with actual execution plans.
//
// LOCAL ONLY. The only database it touches is (localdb)\MSSQLLocalDB / AndorDashboardBench with Windows authentication
// (BenchDatabase.cs). It drops and recreates that database for every size and drops it at the end (unless --keep-db).
// It never reads the service's real connection strings or ConfigVault. Not part of CI.
//
// Run (Release, one size after the other; each size is seeded and measured in fresh child processes):
//   dotnet run -c Release --project Tests/Budget/Andor.Accounts.Benchmarks -- --sizes 50,200,600,200r --months 24
// Options: --sizes (movements per month, comma separated; default 50,200,600,200r — "r" = richer classification, see Seeder), --months (history months, default 24), --iterations (default 30),
//          --warmup (default 5), --out <directory> (default %TEMP%\andor-dashboard-bench\<timestamp>), --keep-db.
// Output: <out>\results-<size>.md (stages, queries, plans), <out>\queries-<size>.sql (full SQL), <out>\plans-<size>\*.sqlplan
// (open in SSMS/Azure Data Studio), <out>\summary.md (all sizes side by side).
//
// Before/after equality of the response (used by F3.2 #268): the dashboard depends on the seeded ids and on today's date,
// so two runs compare only on the same database and the same UTC day.
//   --capture             after seeding, back the database up to <out>\db-<size>.bak and write the response body of a fixed
//                         set of months (current, 12 months ago, future, year boundaries, before the history; upcomingDays
//                         7/15/30) to <out>\capture-<size>\*.json, then measure as usual.
//   --restore-from <dir>  instead of seeding, restore <dir>\db-<size>.bak (and its seed-<size>.json) and apply the pending
//                         Accounts migrations, so a later build measures and captures the very same data.
// Compare the two capture-<size> folders file by file.

using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Andor.Accounts.Benchmarks;
using Andor.Accounts.Contracts.Dashboard;
using Andor.Accounts.Infrastructure.Context;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

var options = BenchOptions.Parse(args);
IsolateFromRealConfiguration();
Directory.CreateDirectory(options.Out);
// WebApplicationFactory reads MvcTestingAppManifest.json (the service's content root) from the current directory.
Directory.SetCurrentDirectory(AppContext.BaseDirectory);

switch (options.Mode)
{
    case "seed":
        await SeedAsync(options);
        break;
    case "measure":
        await MeasureAsync(options);
        break;
    case "capture":
        await CaptureAsync(options);
        break;
    default:
        await DriveAsync(options);
        break;
}

return;

// ==============================|| DRIVER ||============================== //

static async Task DriveAsync(BenchOptions options)
{
    Console.WriteLine($"Output: {options.Out}");
    var lines = new List<string>();
    foreach (var size in options.Sizes)
    {
        if (options.RestoreFrom is { } source)
        {
            File.Copy(Path.Combine(source, $"seed-{size}.json"), Path.Combine(options.Out, $"seed-{size}.json"), true);
            await BenchDatabase.RestoreAsync(Path.Combine(source, $"db-{size}.bak"));
            Console.WriteLine($"== restored {size}/month from {source} and applied the pending migrations");
        }
        else
        {
            await RunChildAsync(options, "seed", size);
            if (options.Capture)
            {
                await BenchDatabase.BackupAsync(Path.Combine(options.Out, $"db-{size}.bak"));
            }
        }

        if (options.Capture)
        {
            await RunChildAsync(options, "capture", size);
        }

        await RunChildAsync(options, "measure", size);
        lines.Add(await File.ReadAllTextAsync(Path.Combine(options.Out, $"summary-{size}.txt")));
    }

    var summary = new StringBuilder();
    summary.AppendLine("# Dashboard benchmark summary (ms, median / p95; warm unless noted)");
    summary.AppendLine();
    summary.AppendLine("| movements/month | movements | cold | current month HTTP | GetAsync | in-memory | DB total | queries | rows read | SQL MiB received | body bytes | past month HTTP |");
    summary.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|");
    lines.ForEach(l => summary.AppendLine(l));
    await File.WriteAllTextAsync(Path.Combine(options.Out, "summary.md"), summary.ToString());
    Console.WriteLine(summary);

    if (!options.KeepDb)
    {
        await BenchDatabase.DropAsync();
    }
}

static async Task RunChildAsync(BenchOptions options, string mode, string size)
{
    var self = Environment.ProcessPath!;
    var start = new ProcessStartInfo { UseShellExecute = false };
    if (Path.GetFileNameWithoutExtension(self).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
    {
        start.FileName = self;
        start.ArgumentList.Add(Assembly.GetEntryAssembly()!.Location);
    }
    else
    {
        start.FileName = self;
    }

    foreach (var arg in new[]
             {
                 "--mode", mode, "--size", size, "--months", options.Months.ToString(CultureInfo.InvariantCulture),
                 "--iterations", options.Iterations.ToString(CultureInfo.InvariantCulture), "--warmup", options.Warmup.ToString(CultureInfo.InvariantCulture),
                 "--out", options.Out,
             })
    {
        start.ArgumentList.Add(arg);
    }

    Console.WriteLine($"== {mode} {size}/month");
    using var process = Process.Start(start)!;
    await process.WaitForExitAsync();
    if (process.ExitCode != 0)
    {
        throw new InvalidOperationException($"{mode} {size} failed with exit code {process.ExitCode}.");
    }
}

// ==============================|| SEED ||============================== //

static async Task SeedAsync(BenchOptions options)
{
    var watch = Stopwatch.StartNew();
    await BenchDatabase.RecreateAsync();
    Console.WriteLine($"Database recreated with the Accounts migrations in {watch.Elapsed.TotalSeconds:0} s.");

    await using var host = new BenchHost();
    _ = host.Server; // starts the service
    var summary = await new Seeder(host, options.PerMonth, options.Months, 20261206, options.Rich).RunAsync();
    Console.WriteLine($"Seeded {summary.Movements} movements in {summary.Seconds:0} s.");
    await File.WriteAllTextAsync(Path.Combine(options.Out, $"seed-{options.Size}.json"), JsonSerializer.Serialize(summary));
}

// ==============================|| CAPTURE ||============================== //

// The response body of a fixed set of requests, to compare two builds on the same data and day (see the header).
static async Task CaptureAsync(BenchOptions options)
{
    var seed = JsonSerializer.Deserialize<Seeder.Summary>(await File.ReadAllTextAsync(Path.Combine(options.Out, $"seed-{options.Size}.json")));
    await using var host = new BenchHost();
    _ = host.Server;
    await Seeder.PublishUnlimitedPlanAsync(host);
    var client = host.CreateAuthenticatedClient(Seeder.Owner);
    client.Timeout = TimeSpan.FromMinutes(5);

    var directory = Path.Combine(options.Out, $"capture-{options.Size}");
    Directory.CreateDirectory(directory);
    var current = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
    var requests = new List<(DateOnly Month, int UpcomingDays)>();
    foreach (var offset in new[] { 0, -1, -2, -11, -12, -13, -23, -24, 1, 2, 3 })
    {
        requests.Add((current.AddMonths(offset), 15));
    }

    // year boundaries whatever the current month: January and December of this year, the previous and the next one
    foreach (var year in new[] { current.Year - 1, current.Year, current.Year + 1 })
    {
        requests.Add((new DateOnly(year, 1, 1), 15));
        requests.Add((new DateOnly(year, 12, 1), 15));
    }

    requests.Add((current, 7));
    requests.Add((current, 30));
    requests.Add((current.AddMonths(-12), 30));

    foreach (var (month, upcomingDays) in requests.Distinct())
    {
        using var response = await client.GetAsync(
            $"v1/account/{seed!.AccountId}/dashboard?year={month.Year}&month={month.Month}&upcomingDays={upcomingDays}");
        // the envelope's trace id differs on every request: blanked so that two captures compare byte by byte
        var body = TraceId().Replace(await response.Content.ReadAsStringAsync(), "\"traceId\":\"\"");
        var name = string.Create(CultureInfo.InvariantCulture, $"{month:yyyy-MM}-upcoming{upcomingDays:00}.json");
        await File.WriteAllTextAsync(Path.Combine(directory, name), $"{(int)response.StatusCode}\n{body}");
    }

    Console.WriteLine($"Captured {requests.Distinct().Count()} responses in {directory} (UTC day {DateTime.UtcNow:yyyy-MM-dd}).");
}

// ==============================|| MEASURE ||============================== //

static async Task MeasureAsync(BenchOptions options)
{
    var seed = JsonSerializer.Deserialize<Seeder.Summary>(await File.ReadAllTextAsync(Path.Combine(options.Out, $"seed-{options.Size}.json")));
    var accountId = seed!.AccountId;

    await using var host = new BenchHost();
    _ = host.Server;
    await Seeder.PublishUnlimitedPlanAsync(host);
    var client = host.CreateAuthenticatedClient(Seeder.Owner);
    client.Timeout = TimeSpan.FromMinutes(5);

    var today = DateTime.UtcNow;
    var past = today.AddMonths(-12);
    var scenarios = new List<(string Name, int Year, int Month, int Iterations)>
    {
        ("Current month", today.Year, today.Month, options.Iterations),
        ("Month 12 months ago", past.Year, past.Month, Math.Max(5, options.Iterations / 2)),
    };

    // cold: first dashboard request of a fresh process, SQL Server buffers and plan cache of the LocalDB instance dropped
    await DropSqlCachesAsync();
    var cold = await RequestAsync(client, accountId, scenarios[0].Year, scenarios[0].Month);
    Console.WriteLine($"Cold: {cold.HttpMs:0} ms");

    var queryIds = new Dictionary<string, string>();
    var results = new List<ScenarioResult>();
    var samples = new Dictionary<string, QuerySample>();
    string? body = null;
    foreach (var (name, year, month, iterations) in scenarios)
    {
        for (var i = 0; i < options.Warmup; i++)
        {
            _ = await RequestAsync(client, accountId, year, month);
        }

        var measured = new List<Iteration>();
        for (var i = 0; i < iterations; i++)
        {
            measured.Add(await RequestAsync(client, accountId, year, month));
        }

        foreach (var q in measured.SelectMany(m => m.Recording.Queries).Concat(cold.Recording.Queries))
        {
            var key = Report.Key(q);
            if (!queryIds.ContainsKey(key))
            {
                queryIds[key] = $"Q{queryIds.Count + 1:00}";
                samples[queryIds[key]] = q;
            }
        }

        results.Add(Report.Aggregate(name, year, month, measured, results.Count == 0 ? cold : null, queryIds));
        body ??= measured[^1].Body;
        Console.WriteLine($"{name}: median {results[^1].Http.Median:0} ms, p95 {results[^1].Http.P95:0} ms");
    }

    // full SQL of every statement
    var sql = new StringBuilder();
    foreach (var (id, q) in samples.OrderBy(x => x.Key, StringComparer.Ordinal))
    {
        sql.AppendLine(CultureInfo.InvariantCulture, $"-- {id} issued by {q.Path}");
        sql.AppendLine(CultureInfo.InvariantCulture, $"-- parameters: {string.Join(", ", q.Parameters.Select(p => $"{p.Name}={p.Value}"))}");
        sql.AppendLine(q.Sql.Trim());
        sql.AppendLine("GO");
        sql.AppendLine();
    }

    await File.WriteAllTextAsync(Path.Combine(options.Out, $"queries-{options.Size}.sql"), sql.ToString());

    // actual plans of every statement, warm buffers (as the measured iterations)
    var planDirectory = Path.Combine(options.Out, $"plans-{options.Size}");
    Directory.CreateDirectory(planDirectory);
    var plans = new List<PlanSummary>();
    foreach (var (id, q) in samples.OrderBy(x => x.Key, StringComparer.Ordinal))
    {
        plans.Add(await PlanCapture.CaptureAsync(id, q, planDirectory));
    }

    // JSON serialization of the response object with the service's own MVC JSON options
    var json = host.Services.GetRequiredService<IOptions<Microsoft.AspNetCore.Mvc.JsonOptions>>().Value.JsonSerializerOptions;
    var response = JsonSerializer.Deserialize<DefaultResponse<DashboardOutput>>(body!, ComponentTestJson.Options)!;
    var serialization = new List<double>();
    for (var i = 0; i < options.Warmup + options.Iterations; i++)
    {
        using var stream = new MemoryStream();
        var start = Stopwatch.GetTimestamp();
        await JsonSerializer.SerializeAsync(stream, response, json);
        if (i >= options.Warmup)
        {
            serialization.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
    }

    await MeasureAccountListAsync(client, options);

    var experiments = await Experiments.RunAsync(accountId, options.Warmup, options.Iterations);

    // bytes SQL Server sent for one current-month request: each statement's re-run bytes times how often the request runs it
    var sqlBytes = (long)results[0].Queries.Sum(q => q.Count * (plans.FirstOrDefault(p => p.QueryId == q.Id)?.BytesReceived ?? 0));

    var counts = Counts(response.Data!);
    var markdown = Report.Markdown(options.Size, seed, results, plans, Stat.Of(serialization), counts, experiments, sqlBytes);
    await File.WriteAllTextAsync(Path.Combine(options.Out, $"results-{options.Size}.md"), markdown);

    var a = results[0];
    var b = results[1];
    await File.WriteAllTextAsync(Path.Combine(options.Out, $"summary-{options.Size}.txt"), string.Create(CultureInfo.InvariantCulture,
        $"| {options.Size} | {seed.Movements} | {a.Cold!.HttpMs:0} | {a.Http.Median:0} / {a.Http.P95:0} | {a.GetAsync.Median:0} / {a.GetAsync.P95:0} | " +
        $"{a.GetAsyncExclusive.Median:0.0} | {a.DbTotal.Median:0} / {a.DbTotal.P95:0} | {a.QueriesPerRequest:0} | {a.RowsPerRequest:0} | {sqlBytes / 1048576.0:0.0} | {a.Bytes:N0} | " +
        $"{b.Http.Median:0} / {b.Http.P95:0} |"));
    Console.WriteLine($"Results: {Path.Combine(options.Out, $"results-{options.Size}.md")}");
}

// GET v1/account (the list every screen loads first): time, database commands and rows of one request, warm.
static async Task MeasureAccountListAsync(HttpClient client, BenchOptions options)
{
    for (var i = 0; i < options.Warmup; i++)
    {
        _ = await client.GetStringAsync("v1/account");
    }

    var times = new List<double>();
    RequestRecording? last = null;
    for (var i = 0; i < options.Iterations; i++)
    {
        var recording = new RequestRecording();
        Recorder.Current = recording;
        var start = Stopwatch.GetTimestamp();
        _ = await client.GetStringAsync("v1/account");
        times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        Recorder.Current = null;
        last = recording;
    }

    // the name filter has to translate to SQL (it did not run in the InMemory component tests)
    using var search = await client.GetAsync("v1/account?search=a");

    var stat = Stat.Of(times);
    await File.WriteAllTextAsync(Path.Combine(options.Out, $"account-list-{options.Size}.txt"), string.Create(CultureInfo.InvariantCulture,
        $"account list {options.Size}: median {stat.Median:0.0} ms, p95 {stat.P95:0.0} ms, {last!.Queries.Count} queries, {last.Queries.Sum(q => q.Rows)} rows; search status {(int)search.StatusCode}"));
}

static async Task<Iteration> RequestAsync(HttpClient client, Guid accountId, int year, int month)
{
    var recording = new RequestRecording();
    Recorder.Current = recording;
    var start = Stopwatch.GetTimestamp();
    using var response = await client.GetAsync($"v1/account/{accountId}/dashboard?year={year}&month={month}&upcomingDays=15");
    var bytes = await response.Content.ReadAsByteArrayAsync();
    var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    Recorder.Current = null;
    if (!response.IsSuccessStatusCode)
    {
        throw new InvalidOperationException($"Dashboard returned {(int)response.StatusCode}: {Encoding.UTF8.GetString(bytes)}");
    }

    return new Iteration(elapsed, bytes.LongLength, recording) { Body = Encoding.UTF8.GetString(bytes) };
}

static async Task DropSqlCachesAsync()
{
    await using var connection = new SqlConnection(BenchDatabase.ConnectionString);
    await connection.OpenAsync();
    await using var command = connection.CreateCommand();
    command.CommandText = "CHECKPOINT; DBCC DROPCLEANBUFFERS WITH NO_INFOMSGS; DBCC FREEPROCCACHE WITH NO_INFOMSGS;";
    _ = await command.ExecuteNonQueryAsync();
}

static Regex TraceId() => new("\"traceId\":\"[^\"]*\"", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

static string Counts(DashboardOutput d)
    => string.Create(CultureInfo.InvariantCulture,
        $"{d.Cards.Count} cards with {d.Cards.Sum(c => c.Invoices.Count)} invoices and {d.Cards.Sum(c => c.Invoices.Sum(i => i.Purchases.Count))} purchases listed, " +
        $"{d.Upcoming.Count} upcoming, {d.Weekly?.Rows.Count ?? 0} weekly rows, {d.ByCategory.Count} categories, {d.Recent.Count} recent, " +
        $"{d.Budget?.Top.Count ?? 0} budget categories");

/// <summary>The benchmark must never reach ConfigVault or a real database: drop any such setting from this process.</summary>
static void IsolateFromRealConfiguration()
{
    foreach (var key in Environment.GetEnvironmentVariables().Keys.Cast<string>())
    {
        if (key.StartsWith("ConfigVault__", StringComparison.OrdinalIgnoreCase) || key.StartsWith("Tenants__", StringComparison.OrdinalIgnoreCase) ||
            key.StartsWith("ConnectionStrings__", StringComparison.OrdinalIgnoreCase))
        {
            Environment.SetEnvironmentVariable(key, null);
        }
    }
}

namespace Andor.Accounts.Benchmarks
{
    /// <summary><see cref="Size"/>: movements per month; an "r" suffix (e.g. 200r) adds the richer classification of <see cref="Seeder"/>.</summary>
    internal sealed record BenchOptions(string Mode, string[] Sizes, string Size, int Months, int Iterations, int Warmup, string Out, bool KeepDb)
    {
        /// <summary>Back the seeded database up and capture the response bodies before measuring.</summary>
        public bool Capture { get; init; }

        /// <summary>A previous run's output folder: restore its databases instead of seeding.</summary>
        public string? RestoreFrom { get; init; }

        public int PerMonth => int.Parse(Size.TrimEnd('r'), CultureInfo.InvariantCulture);

        public bool Rich => Size.EndsWith('r');

        public static BenchOptions Parse(string[] args)
        {
            string? Value(string name)
            {
                var index = Array.IndexOf(args, name);
                return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
            }

            int Int(string name, int fallback) => Value(name) is { } v ? int.Parse(v, CultureInfo.InvariantCulture) : fallback;

            var sizes = (Value("--sizes") ?? "50,200,600,200r").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var output = Path.GetFullPath(Value("--out") ?? Path.Combine(Path.GetTempPath(), "andor-dashboard-bench",
                DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)));
            return new BenchOptions(Value("--mode") ?? "drive", sizes, Value("--size") ?? sizes[0], Int("--months", 24), Int("--iterations", 30),
                Int("--warmup", 5), output, args.Contains("--keep-db"))
            {
                Capture = args.Contains("--capture"),
                RestoreFrom = Value("--restore-from") is { } source ? Path.GetFullPath(source) : null,
            };
        }
    }
}
