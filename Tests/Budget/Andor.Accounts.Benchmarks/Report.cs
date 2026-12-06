using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Andor.Accounts.Benchmarks;

/// <summary>One measured request: wall time (TestServer client), body size and what the decorators/interceptor saw.</summary>
internal sealed record Iteration(double HttpMs, long Bytes, RequestRecording Recording)
{
    public string Body { get; init; } = string.Empty;
}

internal sealed record Stat(double Median, double P95, double Min, double Max)
{
    public static Stat Of(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(x => x).ToArray();
        if (sorted.Length == 0)
        {
            return new Stat(0, 0, 0, 0);
        }

        double Rank(double p) => sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Length) - 1, 0, sorted.Length - 1)];
        var median = sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;
        return new Stat(median, Rank(0.95), sorted[0], sorted[^1]);
    }
}

internal sealed record StageRow(string Path, double Calls, Stat Inclusive, Stat Db, double Queries, double Rows);

internal sealed record QueryRow(string Id, string Path, string Sql, double Count, Stat Exec, Stat Total, Stat Rows);

internal sealed record ScenarioResult(
    string Name,
    int Year,
    int Month,
    int Iterations,
    Stat Http,
    Stat GetAsync,
    Stat GetAsyncExclusive,
    Stat PipelineDb,
    Stat FrameworkResidual,
    Stat DbTotal,
    Stat DbExec,
    double QueriesPerRequest,
    double RowsPerRequest,
    long Bytes,
    IReadOnlyList<StageRow> Stages,
    IReadOnlyList<QueryRow> Queries,
    Iteration? Cold);

internal static partial class Report
{
    private const string Root = "IDashboardService.GetAsync";

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    public static string Key(QuerySample q) => q.Path + "\n" + q.Sql;

    public static ScenarioResult Aggregate(string name, int year, int month, IReadOnlyList<Iteration> iterations, Iteration? cold,
        IReadOnlyDictionary<string, string> queryIds)
    {
        var stagePaths = iterations.SelectMany(i => i.Recording.Stages.Select(s => s.Path)).Distinct().ToList();
        var stages = stagePaths.Select(path => new StageRow(path,
                iterations.Average(i => i.Recording.Stages.Count(s => s.Path == path)),
                Stat.Of(iterations.Select(i => i.Recording.Stages.Where(s => s.Path == path).Sum(s => s.Ms))),
                Stat.Of(iterations.Select(i => i.Recording.Queries.Where(q => q.Path == path).Sum(q => q.TotalMs))),
                iterations.Average(i => i.Recording.Queries.Count(q => q.Path == path)),
                iterations.Average(i => i.Recording.Queries.Where(q => q.Path == path).Sum(q => q.Rows))))
            .OrderBy(s => s.Path.StartsWith(Root, StringComparison.Ordinal) ? 1 : 0)
            .ThenBy(s => FirstSeen(iterations[0], s.Path))
            .ToList();

        var pipelineRow = Stat.Of(iterations.Select(i => i.Recording.Queries.Where(q => q.Path == Stage.Pipeline).Sum(q => q.TotalMs)));
        if (iterations.Any(i => i.Recording.Queries.Any(q => q.Path == Stage.Pipeline)))
        {
            stages.Insert(0, new StageRow(Stage.Pipeline, 0, pipelineRow, pipelineRow,
                iterations.Average(i => i.Recording.Queries.Count(q => q.Path == Stage.Pipeline)),
                iterations.Average(i => i.Recording.Queries.Where(q => q.Path == Stage.Pipeline).Sum(q => q.Rows))));
        }

        var queries = iterations.SelectMany(i => i.Recording.Queries).Select(Key).Distinct()
            .Select(key =>
            {
                var samples = iterations.Select(i => i.Recording.Queries.Where(q => Key(q) == key).ToList()).ToList();
                var first = samples.First(s => s.Count > 0)[0];
                return new QueryRow(queryIds[key], first.Path, first.Sql, samples.Average(s => s.Count), Stat.Of(samples.Select(s => s.Sum(q => q.ExecMs))),
                    Stat.Of(samples.Select(s => s.Sum(q => q.TotalMs))), Stat.Of(samples.Select(s => (double)s.Sum(q => q.Rows))));
            })
            .OrderBy(q => q.Id, StringComparer.Ordinal)
            .ToList();

        return new ScenarioResult(name, year, month, iterations.Count,
            Stat.Of(iterations.Select(i => i.HttpMs)),
            Stat.Of(iterations.Select(i => Inclusive(i, Root))),
            Stat.Of(iterations.Select(i => Inclusive(i, Root) - Children(i, Root))),
            pipelineRow,
            Stat.Of(iterations.Select(i => i.HttpMs - RootTotal(i))),
            Stat.Of(iterations.Select(i => i.Recording.Queries.Sum(q => q.TotalMs))),
            Stat.Of(iterations.Select(i => i.Recording.Queries.Sum(q => q.ExecMs))),
            iterations.Average(i => i.Recording.Queries.Count),
            iterations.Average(i => i.Recording.Queries.Sum(q => q.Rows)),
            iterations[^1].Bytes,
            stages,
            queries,
            cold);
    }

    private static int FirstSeen(Iteration iteration, string path)
    {
        var index = iteration.Recording.Stages.FindIndex(s => s.Path == path);
        return index < 0 ? int.MaxValue : index;
    }

    private static double Inclusive(Iteration i, string path) => i.Recording.Stages.Where(s => s.Path == path).Sum(s => s.Ms);

    /// <summary>Inclusive time of the direct children of <paramref name="path"/>.</summary>
    private static double Children(Iteration i, string path)
        => i.Recording.Stages.Where(s => s.Path.StartsWith(path + " > ", StringComparison.Ordinal) &&
                                         !s.Path[(path.Length + 3)..].Contains(" > ", StringComparison.Ordinal))
            .Sum(s => s.Ms);

    /// <summary>Everything the decorators and the interceptor accounted for at the top level of the request.</summary>
    private static double RootTotal(Iteration i)
        => i.Recording.Stages.Where(s => !s.Path.Contains(" > ", StringComparison.Ordinal)).Sum(s => s.Ms) +
           i.Recording.Queries.Where(q => q.Path == Stage.Pipeline).Sum(q => q.TotalMs);

    public static string Short(string sql, int max = 220)
    {
        var flat = Spaces().Replace(sql, " ").Trim();
        return flat.Length <= max ? flat : flat[..max] + " …";
    }

    private static string F(double value) => value.ToString(value >= 100 ? "0" : "0.0", CultureInfo.InvariantCulture);

    private static string S(Stat stat) => $"{F(stat.Median)} / {F(stat.P95)}";

    public static string Markdown(string perMonth, Seeder.Summary? seed, IReadOnlyList<ScenarioResult> scenarios, IReadOnlyList<PlanSummary> plans,
        Stat serialization, string counts, IReadOnlyList<ExperimentResult> experiments, long sqlBytes)
    {
        PlanSummary? Plan(string id) => plans.FirstOrDefault(p => p.QueryId == id);
        var md = new StringBuilder();
        md.AppendLine(CultureInfo.InvariantCulture, $"# Dashboard benchmark — {perMonth} movements/month");
        md.AppendLine();
        if (seed is not null)
        {
            md.AppendLine(CultureInfo.InvariantCulture,
                $"Dataset: {seed.Movements} movements ({seed.Deleted} deleted, {seed.Planned} planned, {seed.CardPurchases} card purchases, " +
                $"{seed.InvoicePayments} invoice payments, {seed.Splits} split with {seed.Lines} lines); account aggregate: {seed.Categories} categories, " +
                $"{seed.SubCategories} subcategories, {seed.PaymentMethods} payment methods, {seed.Members} members, {seed.Invites} invites. " +
                $"Seeded in {seed.Seconds:0} s.");
            md.AppendLine();
        }

        md.AppendLine(CultureInfo.InvariantCulture, $"Payload contents: {counts}. JSON serialization of the response object alone (median / p95): {S(serialization)} ms.");
        md.AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture,
            $"SQL Server → app traffic for one current-month request (sum of each statement's TDS bytes, measured on the plan re-run): {sqlBytes / 1048576.0:0.00} MiB.");
        md.AppendLine();

        foreach (var s in scenarios)
        {
            md.AppendLine(CultureInfo.InvariantCulture, $"## {s.Name} ({s.Year}-{s.Month:00}), {s.Iterations} iterations — times in ms, median / p95");
            md.AppendLine();
            md.AppendLine("| Measure | ms |");
            md.AppendLine("|---|---|");
            if (s.Cold is { } cold)
            {
                md.AppendLine(CultureInfo.InvariantCulture,
                    $"| Cold request (fresh process, SQL buffers and plan cache dropped) | {F(cold.HttpMs)} ({cold.Recording.Queries.Count} queries, DB {F(cold.Recording.Queries.Sum(q => q.TotalMs))}) |");
            }

            md.AppendLine(CultureInfo.InvariantCulture, $"| HTTP total (TestServer, warm) | {S(s.Http)} |");
            md.AppendLine(CultureInfo.InvariantCulture, $"| IDashboardService.GetAsync (inclusive) | {S(s.GetAsync)} |");
            md.AppendLine(CultureInfo.InvariantCulture, $"| GetAsync exclusive: in-memory computation + DTO mapping | {S(s.GetAsyncExclusive)} |");
            md.AppendLine(CultureInfo.InvariantCulture, $"| Pipeline DB (authorization/middleware commands not inside a timed service) | {S(s.PipelineDb)} |");
            md.AppendLine(CultureInfo.InvariantCulture, $"| Framework residual (routing, auth CPU, serialization, TestServer) | {S(s.FrameworkResidual)} |");
            md.AppendLine(CultureInfo.InvariantCulture, $"| All DB commands: until reader disposed (exec + read + materialize) | {S(s.DbTotal)} |");
            md.AppendLine(CultureInfo.InvariantCulture, $"| All DB commands: until first result (exec) | {S(s.DbExec)} |");
            md.AppendLine(CultureInfo.InvariantCulture, $"| Commands per request / rows read per request | {s.QueriesPerRequest:0.#} / {s.RowsPerRequest:0} |");
            md.AppendLine(CultureInfo.InvariantCulture, $"| Response body | {s.Bytes:N0} bytes |");
            md.AppendLine();

            md.AppendLine("### Stages (inclusive time; DB = commands issued directly by that call)");
            md.AppendLine();
            md.AppendLine("| Stage | calls | inclusive | DB | queries | rows |");
            md.AppendLine("|---|---|---|---|---|---|");
            foreach (var stage in s.Stages)
            {
                md.AppendLine(CultureInfo.InvariantCulture,
                    $"| {stage.Path.Replace(">", "&gt;", StringComparison.Ordinal)} | {stage.Calls:0.#} | {S(stage.Inclusive)} | {S(stage.Db)} | {stage.Queries:0.#} | {stage.Rows:0} |");
            }

            md.AppendLine();
            md.AppendLine("### Queries");
            md.AppendLine();
            md.AppendLine("Rows = rows EF read (DataReaderDisposing.ReadCount; EF reports 0 for the follow-up statements of a split query). " +
                          "Plan rows / KB = the statement re-run alone with the same parameters.");
            md.AppendLine();
            md.AppendLine("| Id | issued by | count | exec | total | rows | plan rows | KB | SQL (shortened) |");
            md.AppendLine("|---|---|---|---|---|---|---|---|---|");
            foreach (var q in s.Queries)
            {
                var by = q.Path.Split(" > ")[^1];
                md.AppendLine(CultureInfo.InvariantCulture,
                    $"| {q.Id} | {by} | {q.Count:0.#} | {S(q.Exec)} | {S(q.Total)} | {q.Rows.Median:0} | {Plan(q.Id)?.Rows} | {Plan(q.Id)?.BytesReceived / 1024} | `{Short(q.Sql, 160).Replace("|", "\\|", StringComparison.Ordinal)}` |");
            }

            md.AppendLine();
        }

        if (experiments.Count > 0)
        {
            md.AppendLine("## Experiments: loading the Account (benchmark-only variants, production code unchanged)");
            md.AppendLine();
            md.AppendLine("| Variant | ms (median / p95) | SQL bytes received | commands |");
            md.AppendLine("|---|---|---|---|");
            foreach (var e in experiments)
            {
                md.AppendLine(CultureInfo.InvariantCulture, $"| {e.Name} | {S(e.Ms)} | {e.Bytes:N0} | {e.Commands} |");
            }

            md.AppendLine();
        }

        if (plans.Count > 0)
        {
            md.AppendLine("## Actual execution plans (statement re-run alone with STATISTICS XML/IO)");
            md.AppendLine();
            foreach (var p in plans)
            {
                md.AppendLine(CultureInfo.InvariantCulture,
                    $"- **{p.QueryId}** ({p.File}): {p.Rows} rows, ~{p.BytesReceived / 1024.0:0} KB received, CPU {p.CpuMs} ms, elapsed {p.ElapsedMs} ms, {p.LogicalReads} logical reads ({string.Join("; ", p.ReadsByTable)})");
                foreach (var op in p.Operators)
                {
                    md.AppendLine(CultureInfo.InvariantCulture, $"  - {op}");
                }

                foreach (var missing in p.MissingIndexes)
                {
                    md.AppendLine(CultureInfo.InvariantCulture, $"  - MISSING INDEX {missing}");
                }
            }

            md.AppendLine();
        }

        return md.ToString();
    }
}
