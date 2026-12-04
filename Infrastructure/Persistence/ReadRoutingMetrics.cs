using System.Data.Common;
using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace APCS.Infrastructure.Persistence;

internal sealed class ReadRoutingMetrics(string pool, ILogger<ReadRoutingMetrics> logger) : DbCommandInterceptor
{
    internal static readonly Meter Meter = new("APCS.Replication", "1.0.0");
    private static readonly Counter<long> Commands = Meter.CreateCounter<long>("database_read_commands_total");
    private static readonly Counter<long> Failures = Meter.CreateCounter<long>("database_read_command_failures_total");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("database_read_command_duration_ms", "ms");
    internal static readonly Counter<long> Probes = Meter.CreateCounter<long>("database_read_probes_total");
    internal static readonly Histogram<double> ReplayGap = Meter.CreateHistogram<double>("database_replica_replay_gap_bytes", "By");

    private static string Endpoint(DbCommand command)
    {
        if (command.Connection is not NpgsqlConnection connection)
            return "unknown";

        return $"{connection.Host}:{connection.Port}";
    }

    private void Record(DbCommand command, CommandExecutedEventData data)
    {
        var endpoint = Endpoint(command);
        var host = (command.Connection as NpgsqlConnection)?.Host ?? "unknown";
        Commands.Add(1, new("pool", pool), new("host", host));
        Duration.Record(data.Duration.TotalMilliseconds, new("pool", pool), new("host", host));
        logger.LogInformation(
            "Database read completed Pool={Pool} Endpoint={Endpoint} DurationMs={DurationMs}",
            pool, endpoint, data.Duration.TotalMilliseconds);
    }

    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
    { Record(command, eventData); return result; }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
        DbDataReader result, CancellationToken cancellationToken = default)
    { Record(command, eventData); return ValueTask.FromResult(result); }

    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    { Record(command, eventData); return result; }

    public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
        int result, CancellationToken cancellationToken = default)
    { Record(command, eventData); return ValueTask.FromResult(result); }

    public override object? ScalarExecuted(DbCommand command, CommandExecutedEventData eventData, object? result)
    { Record(command, eventData); return result; }

    public override ValueTask<object?> ScalarExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
        object? result, CancellationToken cancellationToken = default)
    { Record(command, eventData); return ValueTask.FromResult(result); }

    public override void CommandFailed(DbCommand command, CommandErrorEventData eventData)
    {
        var endpoint = Endpoint(command);
        var host = (command.Connection as NpgsqlConnection)?.Host ?? "unknown";
        Failures.Add(1, new("pool", pool), new("host", host));

        var sqlState = (eventData.Exception as PostgresException)?.SqlState;
        var failureKind = sqlState == "55P03" ? "lock_timeout" : "transient_or_connection_failure";
        logger.LogWarning(
            "Database read failed; retry/failover may select another endpoint Pool={Pool} Endpoint={Endpoint} FailureKind={FailureKind} SqlState={SqlState} ErrorType={ErrorType}",
            pool, endpoint, failureKind, sqlState ?? "n/a", eventData.Exception.GetType().Name);
    }

    public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData, CancellationToken cancellationToken = default)
    { CommandFailed(command, eventData); return Task.CompletedTask; }
}
