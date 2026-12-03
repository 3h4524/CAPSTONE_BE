using System.Diagnostics.Metrics;
using System.Diagnostics;
using APCS.Application.Abstractions.Commerce;
using APCS.Infrastructure.Options;
using APCS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace APCS.Infrastructure.BackgroundServices;

/// <summary>
/// Removes technical data that is no longer needed and compacts old market payloads.
/// Business history such as invoices, subscriptions and audit logs is intentionally not touched.
/// </summary>
public sealed class RetentionWorker(
    IServiceProvider serviceProvider,
    IOptions<RetentionOptions> options,
    TimeProvider timeProvider,
    ILogger<RetentionWorker> logger) : BackgroundService
{
    private static readonly Meter Meter = new("APCS.Retention", "1.0.0");
    private static readonly Counter<long> OutboxDeleted = Meter.CreateCounter<long>("retention_media_outbox_rows_deleted");
    private static readonly Counter<long> TestReportsDeleted = Meter.CreateCounter<long>("retention_test_report_rows_deleted");
    private static readonly Counter<long> AuthTokensDeleted = Meter.CreateCounter<long>("retention_auth_token_rows_deleted");
    private static readonly Counter<long> SnapshotsCompacted = Meter.CreateCounter<long>("retention_market_snapshot_rows_compacted");
    private static readonly Counter<long> AuditLogsDeleted = Meter.CreateCounter<long>("retention_audit_log_rows_deleted");
    private static readonly Counter<long> WorkflowRunsDeleted = Meter.CreateCounter<long>("retention_workflow_run_rows_deleted");
    private static readonly Counter<long> LockSkips = Meter.CreateCounter<long>("retention_lock_skips");
    private static readonly Counter<long> Failures = Meter.CreateCounter<long>("retention_run_failures");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("retention_cleanup_duration_ms", "ms");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            logger.LogInformation("Retention worker is disabled.");
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.Value.IntervalMinutes));
        await RunOnceAsync(stoppingToken);

        while (await timer.WaitForNextTickAsync(stoppingToken))
            await RunOnceAsync(stoppingToken);
    }

    internal async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        IServiceScope? scope = null;

        try
        {
            scope = serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.OpenConnectionAsync(cancellationToken);
            var lockAcquired = await db.Database.SqlQueryRaw<bool>("""
                SELECT pg_try_advisory_lock(hashtextextended('APCS.RetentionWorker', 0)) AS "Value"
                """).SingleAsync(cancellationToken);
            if (!lockAcquired)
            {
                LockSkips.Add(1);
                logger.LogInformation("Retention pass skipped because another instance owns the worker lock.");
                return;
            }

            var settings = options.Value;

            var beforeOutboxBytes = await RelationSizeAsync(db, "media_job_outbox", cancellationToken);
            var beforeReportBytes = await RelationSizeAsync(db, "test_report_runs", cancellationToken);
            var beforeAuthTokenBytes = await RelationSizeAsync(db, "auth_tokens", cancellationToken);
            var beforeMarketSnapshotBytes = await RelationSizeAsync(db, "market_listing_snapshots", cancellationToken);
            var beforeAuditLogBytes = await RelationSizeAsync(db, "audit_logs", cancellationToken);
            var beforeWorkflowRunBytes = await RelationSizeAsync(db, "workflow_runs", cancellationToken);

            var outboxDeleted = await DeletePublishedOutboxAsync(
                db, now.AddDays(-settings.MediaOutboxDays), settings.BatchSize, cancellationToken);
            var reportsDeleted = await DeleteFinishedReportsAsync(
                db, now.AddDays(-settings.TestReportDays), settings.BatchSize, cancellationToken);
            var authTokensDeleted = await DeleteExpiredAuthTokensAsync(
                db, now.AddDays(-settings.AuthTokenGraceDays), settings.BatchSize, cancellationToken);
            var auditLogsDeleted = await DeleteOldAuditLogsAsync(
                db, now.AddDays(-settings.AuditLogDays), settings.BatchSize, cancellationToken);
            var workflowRunsDeleted = await DeleteFinishedWorkflowRunsAsync(
                db, now.AddDays(-settings.WorkflowRunDays), settings.BatchSize, cancellationToken);

            var compacted = 0;
            var marketQueries = scope.ServiceProvider.GetRequiredService<IMarketListingQueries>();
            for (var batch = 0; batch < settings.MaxMarketSnapshotBatchesPerRun; batch++)
            {
                var count = await marketQueries.CompactSupersededSnapshotsAsync(
                    now.AddDays(-settings.MarketSnapshotFullTextDays), settings.MarketSnapshotBatchSize, cancellationToken);
                compacted += count;
                if (count < settings.MarketSnapshotBatchSize)
                    break;
            }

            OutboxDeleted.Add(outboxDeleted);
            TestReportsDeleted.Add(reportsDeleted);
            AuthTokensDeleted.Add(authTokensDeleted);
            SnapshotsCompacted.Add(compacted);
            AuditLogsDeleted.Add(auditLogsDeleted);
            WorkflowRunsDeleted.Add(workflowRunsDeleted);
            Duration.Record(ElapsedMilliseconds(started));

            var afterOutboxBytes = await RelationSizeAsync(db, "media_job_outbox", cancellationToken);
            var afterReportBytes = await RelationSizeAsync(db, "test_report_runs", cancellationToken);
            var afterAuthTokenBytes = await RelationSizeAsync(db, "auth_tokens", cancellationToken);
            var afterMarketSnapshotBytes = await RelationSizeAsync(db, "market_listing_snapshots", cancellationToken);
            var afterAuditLogBytes = await RelationSizeAsync(db, "audit_logs", cancellationToken);
            var afterWorkflowRunBytes = await RelationSizeAsync(db, "workflow_runs", cancellationToken);
            logger.LogInformation(
                "Retention pass completed. OutboxDeleted={OutboxDeleted}, TestReportsDeleted={TestReportsDeleted}, " +
                "AuthTokensDeleted={AuthTokensDeleted}, AuditLogsDeleted={AuditLogsDeleted}, " +
                "WorkflowRunsDeleted={WorkflowRunsDeleted}, " +
                "MarketSnapshotsCompacted={MarketSnapshotsCompacted}, DurationMs={DurationMs}, " +
                "OutboxBytesBefore={OutboxBytesBefore}, OutboxBytesAfter={OutboxBytesAfter}, " +
                "TestReportBytesBefore={TestReportBytesBefore}, TestReportBytesAfter={TestReportBytesAfter}, " +
                "AuthTokenBytesBefore={AuthTokenBytesBefore}, AuthTokenBytesAfter={AuthTokenBytesAfter}, " +
                "MarketSnapshotBytesBefore={MarketSnapshotBytesBefore}, MarketSnapshotBytesAfter={MarketSnapshotBytesAfter}, " +
                "AuditLogBytesBefore={AuditLogBytesBefore}, AuditLogBytesAfter={AuditLogBytesAfter}, " +
                "WorkflowRunBytesBefore={WorkflowRunBytesBefore}, WorkflowRunBytesAfter={WorkflowRunBytesAfter}",
                outboxDeleted, reportsDeleted, authTokensDeleted, auditLogsDeleted, workflowRunsDeleted, compacted,
                ElapsedMilliseconds(started), beforeOutboxBytes,
                afterOutboxBytes, beforeReportBytes, afterReportBytes, beforeAuthTokenBytes, afterAuthTokenBytes,
                beforeMarketSnapshotBytes, afterMarketSnapshotBytes, beforeAuditLogBytes, afterAuditLogBytes,
                beforeWorkflowRunBytes, afterWorkflowRunBytes);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Failures.Add(1);
            Duration.Record(ElapsedMilliseconds(started));
            logger.LogError(exception, "Retention pass failed.");
        }
        finally
        {
            var db = scope?.ServiceProvider.GetService<AppDbContext>();
            if (db is not null)
            {
                try
                {
                    await db.Database.ExecuteSqlRawAsync(
                        "SELECT pg_advisory_unlock(hashtextextended('APCS.RetentionWorker', 0))",
                        CancellationToken.None);
                    await db.Database.CloseConnectionAsync();
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "Could not release the retention worker lock.");
                }
            }
            scope?.Dispose();
        }
    }

    private static Task<int> DeletePublishedOutboxAsync(
        AppDbContext db, DateTime cutoffUtc, int batchSize, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM public.media_job_outbox
            WHERE event_id IN (
                SELECT event_id
                FROM public.media_job_outbox
                WHERE published_at IS NOT NULL AND published_at < {cutoffUtc}
                ORDER BY published_at
                LIMIT {batchSize})
            """, cancellationToken);

    private static Task<int> DeleteFinishedReportsAsync(
        AppDbContext db, DateTime cutoffUtc, int batchSize, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM public.test_report_runs
            WHERE id IN (
                SELECT id
                FROM public.test_report_runs
                WHERE created_at_utc < {cutoffUtc} AND status <> 'running'
                ORDER BY created_at_utc
                LIMIT {batchSize})
            """, cancellationToken);

    private static Task<int> DeleteExpiredAuthTokensAsync(
        AppDbContext db, DateTime cutoffUtc, int batchSize, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM public.auth_tokens
            WHERE id IN (
                SELECT id
                FROM public.auth_tokens
                WHERE expires_at < {cutoffUtc}
                   OR (revoked_at IS NOT NULL AND revoked_at < {cutoffUtc})
                ORDER BY expires_at
                LIMIT {batchSize})
            """, cancellationToken);

    private static Task<int> DeleteOldAuditLogsAsync(
        AppDbContext db, DateTime cutoffUtc, int batchSize, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM public.audit_logs
            WHERE id IN (
                SELECT id
                FROM public.audit_logs
                WHERE created_at < {cutoffUtc}
                ORDER BY created_at, id
                LIMIT {batchSize})
            """, cancellationToken);

    private static async Task<int> DeleteFinishedWorkflowRunsAsync(
        AppDbContext db, DateTime cutoffUtc, int batchSize, CancellationToken cancellationToken)
    {
        var candidateIds = await db.Database.SqlQueryRaw<Guid>("""
            SELECT r.id AS "Value"
            FROM public.workflow_runs r
            WHERE r.created_at < @cutoff
              AND r.status IN ('completed', 'failed', 'cancelled')
              AND NOT EXISTS (
                  SELECT 1 FROM public.workflow_runs child
                  WHERE child.parent_run_id = r.id)
              AND NOT EXISTS (
                  SELECT 1 FROM public.export_packages p
                  WHERE p.workflow_run_id = r.id)
              AND NOT EXISTS (
                  SELECT 1 FROM public.media_jobs m
                  WHERE m.workflow_run_id = r.id)
              AND NOT EXISTS (
                  SELECT 1
                  FROM public.workflow_node_runs n
                  INNER JOIN public.media_jobs m ON m.workflow_node_run_id = n.id
                  WHERE n.workflow_run_id = r.id)
              AND NOT EXISTS (
                  SELECT 1 FROM public.promo_videos v
                  WHERE v.workflow_run_id = r.id)
            ORDER BY r.created_at, r.id
            LIMIT @batch
            """,
            new Npgsql.NpgsqlParameter("cutoff", cutoffUtc),
            new Npgsql.NpgsqlParameter("batch", batchSize))
            .ToListAsync(cancellationToken);

        if (candidateIds.Count == 0)
            return 0;

        var ids = new Npgsql.NpgsqlParameter<Guid[]>("ids", candidateIds.ToArray())
        {
            NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Uuid
        };
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            "DELETE FROM public.workflow_node_runs WHERE workflow_run_id = ANY (@ids)",
            [ids], cancellationToken);
        var deleted = await db.Database.ExecuteSqlRawAsync(
            "DELETE FROM public.workflow_runs WHERE id = ANY (@ids)",
            [ids], cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return deleted;
    }

    private static Task<long> RelationSizeAsync(
        AppDbContext db, string table, CancellationToken cancellationToken) => table switch
    {
        "media_job_outbox" => db.Database.SqlQueryRaw<long>(
                "SELECT pg_total_relation_size('public.media_job_outbox') AS \"Value\"")
            .SingleAsync(cancellationToken),
        "test_report_runs" => db.Database.SqlQueryRaw<long>(
                "SELECT pg_total_relation_size('public.test_report_runs') AS \"Value\"")
            .SingleAsync(cancellationToken),
        "auth_tokens" => db.Database.SqlQueryRaw<long>(
                "SELECT pg_total_relation_size('public.auth_tokens') AS \"Value\"")
            .SingleAsync(cancellationToken),
        "market_listing_snapshots" => db.Database.SqlQueryRaw<long>(
                "SELECT pg_total_relation_size('public.market_listing_snapshots') AS \"Value\"")
            .SingleAsync(cancellationToken),
        "audit_logs" => db.Database.SqlQueryRaw<long>(
                "SELECT pg_total_relation_size('public.audit_logs') AS \"Value\"")
            .SingleAsync(cancellationToken),
        "workflow_runs" => db.Database.SqlQueryRaw<long>(
                "SELECT pg_total_relation_size('public.workflow_runs') AS \"Value\"")
            .SingleAsync(cancellationToken),
        _ => throw new ArgumentOutOfRangeException(nameof(table), table, "Unknown retention table.")
    };

    private static double ElapsedMilliseconds(long timestamp) =>
        Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;
}
