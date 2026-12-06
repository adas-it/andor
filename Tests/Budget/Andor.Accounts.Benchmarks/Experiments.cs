using System.Diagnostics;
using System.Globalization;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Benchmarks;

internal sealed record ExperimentResult(string Name, Stat Ms, long Bytes, int Commands);

/// <summary>
/// Benchmark-only variants of the account load (production code is unchanged): how much of
/// <c>IAccountQueriesRepository.GetByIdAsync</c> is the single-query cartesian product, measured on the same data.
/// </summary>
internal static class Experiments
{
    public static async Task<List<ExperimentResult>> RunAsync(Guid accountId, int warmup, int iterations)
    {
        var id = AccountId.Load(accountId);
        var variants = new (string Name, Func<AccountsContext, Task<Account?>> Load)[]
        {
            ("Account as GetByIdAsync loads it today (AsNoTracking, auto-includes, single query)",
                c => c.Account.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id)),
            ("Same includes with AsSplitQuery()",
                c => c.Account.AsNoTracking().AsSplitQuery().FirstOrDefaultAsync(a => a.Id == id)),
            ("Only currency, classification and payment methods (no members/invites), AsSplitQuery()",
                c => c.Account.AsNoTracking().IgnoreAutoIncludes().AsSplitQuery()
                    .Include(a => a.Currency)
                    .Include(a => a.Categories).ThenInclude(x => x.Category)
                    .Include(a => a.SubCategories).ThenInclude(x => x.SubCategory).ThenInclude(x => x!.Category)
                    .Include(a => a.PaymentMethods).ThenInclude(x => x.PaymentMethod)
                    .FirstOrDefaultAsync(a => a.Id == id)),
        };

        var results = new List<ExperimentResult>();
        foreach (var (name, load) in variants)
        {
            var times = new List<double>();
            long bytes = 0;
            var commands = 0;
            for (var i = 0; i < warmup + iterations; i++)
            {
                await using var context = new AccountsContext(BenchDatabase.Options());
                var connection = (SqlConnection)context.Database.GetDbConnection();
                await connection.OpenAsync();
                connection.StatisticsEnabled = true;
                var start = Stopwatch.GetTimestamp();
                _ = await load(context) ?? throw new InvalidOperationException("Account not found.");
                var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                var statistics = connection.RetrieveStatistics();
                if (i >= warmup)
                {
                    times.Add(elapsed);
                    bytes = Convert.ToInt64(statistics["BytesReceived"], CultureInfo.InvariantCulture);
                    commands = Convert.ToInt32(statistics["SelectCount"], CultureInfo.InvariantCulture);
                }
            }

            results.Add(new ExperimentResult(name, Stat.Of(times), bytes, commands));
        }

        return results;
    }
}
