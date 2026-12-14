using APCS.Infrastructure.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace APCS.Infrastructure.Persistence;

/// <summary>Checks the writer and the read pools without modifying application rows.</summary>
public sealed class ReplicationHealthCheck(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    WriterDataSource writerDataSource,
    IOptions<ReplicationHealthOptions> options,
    ILogger<ReplicationHealthCheck> logger) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(options.Value.TimeoutSeconds, 1, 60)));
        var data = new Dictionary<string, object>();
        try
        {
            await using var primary = await writerDataSource.DataSource.OpenConnectionAsync(timeout.Token);
            await using var writerProbe = new NpgsqlCommand("SELECT pg_is_in_recovery(), pg_current_wal_lsn()::text", primary);
            await using var reader = await writerProbe.ExecuteReaderAsync(timeout.Token);
            await reader.ReadAsync(timeout.Token);
            if (reader.GetBoolean(0)) return HealthCheckResult.Unhealthy("The configured writer is a standby.");
            var lsn = reader.GetString(1);
            await reader.CloseAsync();
            using var scope = scopes.CreateScope();
            var degraded = false;
            foreach (var (key, setting) in new[] { ("UserReads", "ReadReplicaUser"), ("AnalyticsReads", "ReadReplicaAnalytics") })
            {
                var source = scope.ServiceProvider.GetRequiredKeyedService<ReadReplicaDataSource>(key).DataSource;
                await using var read = await source.OpenConnectionAsync(timeout.Token);
                await using var probe = new NpgsqlCommand("""
                    SELECT pg_is_in_recovery(),
                      CASE WHEN pg_is_in_recovery() THEN
                        GREATEST(pg_wal_lsn_diff(CAST(@lsn AS pg_lsn), pg_last_wal_replay_lsn()), 0)
                      ELSE 0 END
                    """, read);
                probe.Parameters.AddWithValue("lsn", lsn);
                await using var result = await probe.ExecuteReaderAsync(timeout.Token);
                await result.ReadAsync(timeout.Token);
                var standby = result.GetBoolean(0);
                var gap = result.IsDBNull(1) ? decimal.MaxValue : result.GetDecimal(1);
                var replicaConfigured = options.Value.UseReadReplicas
                    && !string.IsNullOrWhiteSpace(configuration.GetConnectionString(setting));
                var outcome = standby ? "standby" : replicaConfigured ? "primary_fallback" : "primary_only";
                ReadRoutingMetrics.Probes.Add(1, new("pool", key), new("outcome", outcome));
                if (standby) ReadRoutingMetrics.ReplayGap.Record((double)gap, new("pool", key), new("host", read.Host));
                data[key] = new { Host = read.Host, read.Port, Outcome = outcome, ReplayGapBytes = gap };
                degraded |= Evaluate(replicaConfigured, standby, gap, options.Value.MaximumReplayGapBytes) == HealthStatus.Degraded;
                logger.LogInformation("Database read probe Pool={Pool}, Host={Host}, Outcome={Outcome}, ReplayGapBytes={ReplayGapBytes}", key, read.Host, outcome, gap);
            }
            return degraded
                ? HealthCheckResult.Degraded("Reads are falling back to primary or replication exceeds the replay-gap threshold.", data: data)
                : HealthCheckResult.Healthy("Writer and read pools are reachable.", data);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            ReadRoutingMetrics.Probes.Add(1, new KeyValuePair<string, object?>("outcome", "failed"));
            logger.LogWarning("Database readiness probe failed: {ExceptionType}", exception.GetType().Name);
            return HealthCheckResult.Unhealthy("A database pool is unavailable or the probe timed out.", data: data);
        }
    }

    internal static HealthStatus Evaluate(bool replicaConfigured, bool standby, decimal replayGapBytes, long maximumReplayGapBytes) =>
        (replicaConfigured && !standby) || (standby && replayGapBytes > Math.Max(0, maximumReplayGapBytes))
            ? HealthStatus.Degraded : HealthStatus.Healthy;
}
