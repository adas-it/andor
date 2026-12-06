using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.Benchmarks;

/// <summary>The call path of the current async flow ("IDashboardService.GetAsync > IDashboardQueries.BetweenAsync").</summary>
internal static class Stage
{
    public static readonly AsyncLocal<string?> Path = new();

    /// <summary>Label for database commands issued outside any decorated service (authorization, middleware).</summary>
    public const string Pipeline = "(pipeline: authorization + middleware)";
}

internal sealed record StageSample(string Path, double Ms);

internal sealed record ParameterSnapshot(string Name, object? Value, DbType DbType, SqlDbType? SqlDbType, int Size, byte Precision, byte Scale,
    ParameterDirection Direction);

internal sealed record QuerySample(string Path, string Sql, IReadOnlyList<ParameterSnapshot> Parameters, double ExecMs, double TotalMs, int Rows);

/// <summary>What one request did: the inclusive time of each decorated call and every database command.</summary>
internal sealed class RequestRecording
{
    private readonly object _gate = new();
    public List<StageSample> Stages { get; } = [];
    public List<QuerySample> Queries { get; } = [];

    public void Add(StageSample sample)
    {
        lock (_gate)
        {
            Stages.Add(sample);
        }
    }

    public void Add(QuerySample sample)
    {
        lock (_gate)
        {
            Queries.Add(sample);
        }
    }
}

/// <summary>The recording the benchmark loop is filling; null while seeding (nothing is recorded).</summary>
internal static class Recorder
{
    private static volatile RequestRecording? _current;

    public static RequestRecording? Current
    {
        get => _current;
        set => _current = value;
    }
}

/// <summary>
/// Times every call made through a decorated interface (inclusive, until the returned task completes) and sets
/// <see cref="Stage.Path"/> so the database commands issued inside are attributed to it.
/// </summary>
public class TimingProxy : DispatchProxy
{
    private object _target = null!;
    private string _name = string.Empty;

    internal static object Create(Type serviceType, object target)
    {
        var proxy = DispatchProxy.Create(serviceType, typeof(TimingProxy));
        var timing = (TimingProxy)proxy;
        timing._target = target;
        timing._name = serviceType.Name;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        var parent = Stage.Path.Value;
        var path = parent is null ? $"{_name}.{targetMethod.Name}" : $"{parent} > {_name}.{targetMethod.Name}";
        var recording = Recorder.Current;
        var start = Stopwatch.GetTimestamp();
        object? result;
        Stage.Path.Value = path;
        try
        {
            result = targetMethod.Invoke(_target, args);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Throw(exception.InnerException);
            throw;
        }
        finally
        {
            Stage.Path.Value = parent;
        }

        if (recording is null)
        {
            return result;
        }

        if (result is Task task)
        {
            _ = task.ContinueWith(_ => recording.Add(new StageSample(path, Stopwatch.GetElapsedTime(start).TotalMilliseconds)),
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        else
        {
            recording.Add(new StageSample(path, Stopwatch.GetElapsedTime(start).TotalMilliseconds));
        }

        return result;
    }
}

internal static class TimingDecoration
{
    /// <summary>Wraps the registered implementation of <paramref name="serviceType"/> in a <see cref="TimingProxy"/>.</summary>
    public static void Decorate(this IServiceCollection services, Type serviceType)
    {
        var descriptor = services.LastOrDefault(d => d.ServiceType == serviceType && !d.IsKeyedService)
                         ?? throw new InvalidOperationException($"{serviceType.Name} is not registered.");
        _ = services.Remove(descriptor);
        services.Add(new ServiceDescriptor(serviceType, sp => TimingProxy.Create(serviceType, Inner(sp, descriptor)), descriptor.Lifetime));
    }

    private static object Inner(IServiceProvider sp, ServiceDescriptor descriptor)
    {
        if (descriptor.ImplementationInstance is not null)
        {
            return descriptor.ImplementationInstance;
        }

        if (descriptor.ImplementationFactory is not null)
        {
            return descriptor.ImplementationFactory(sp);
        }

        return ActivatorUtilities.CreateInstance(sp, descriptor.ImplementationType!);
    }
}

/// <summary>
/// Times every database command: <c>exec</c> = until SQL Server returns the first result (server work + network),
/// <c>total</c> = until EF disposes the reader (adds reading every row and materializing the entities). Rows = rows read.
/// </summary>
internal sealed class QueryTimingInterceptor : DbCommandInterceptor
{
    private sealed record Pending(string Path, long Start, double ExecMs);

    private readonly ConcurrentDictionary<DbCommand, Pending> _pending = new();

    private static string PathNow => Stage.Path.Value ?? Stage.Pipeline;

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Begin(command);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData,
        InterceptionResult<DbDataReader> result)
    {
        Begin(command);
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        Executed(command);
        return base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
    }

    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
    {
        Executed(command);
        return base.ReaderExecuted(command, eventData, result);
    }

    public override InterceptionResult DataReaderDisposing(DbCommand command, DataReaderDisposingEventData eventData, InterceptionResult result)
    {
        if (_pending.TryRemove(command, out var pending) && Recorder.Current is { } recording)
        {
            recording.Add(new QuerySample(pending.Path, command.CommandText, Snapshot(command), pending.ExecMs,
                Stopwatch.GetElapsedTime(pending.Start).TotalMilliseconds, eventData.ReadCount));
        }

        return base.DataReaderDisposing(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Begin(command);
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<object?> ScalarExecutedAsync(DbCommand command, CommandExecutedEventData eventData, object? result,
        CancellationToken cancellationToken = default)
    {
        if (_pending.TryRemove(command, out var pending) && Recorder.Current is { } recording)
        {
            var ms = Stopwatch.GetElapsedTime(pending.Start).TotalMilliseconds;
            recording.Add(new QuerySample(pending.Path, command.CommandText, Snapshot(command), ms, ms, 1));
        }

        return base.ScalarExecutedAsync(command, eventData, result, cancellationToken);
    }

    private void Begin(DbCommand command)
    {
        if (Recorder.Current is not null)
        {
            _pending[command] = new Pending(PathNow, Stopwatch.GetTimestamp(), 0);
        }
    }

    private void Executed(DbCommand command)
    {
        if (_pending.TryGetValue(command, out var pending))
        {
            _pending[command] = pending with { ExecMs = Stopwatch.GetElapsedTime(pending.Start).TotalMilliseconds };
        }
    }

    private static List<ParameterSnapshot> Snapshot(DbCommand command)
        => command.Parameters.Cast<DbParameter>()
            .Select(p => new ParameterSnapshot(p.ParameterName, p.Value, p.DbType, (p as SqlParameter)?.SqlDbType, p.Size, p.Precision, p.Scale,
                p.Direction))
            .ToList();
}
