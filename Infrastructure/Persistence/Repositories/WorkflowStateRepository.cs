using APCS.Application.Abstractions.Persistence;
using APCS.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace APCS.Infrastructure.Persistence.Repositories;

public sealed class WorkflowStateRepository(AppDbContext db) : IWorkflowStateRepository
{
    public async Task LockOwnerAsync(Guid ownerId, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({ownerId.ToString()}, 0))", cancellationToken);

    public async Task<bool> TryReserveSystemAiAsync(Guid reservationId, Guid userId, DateTime now, string kind,
        int? daily, int? monthly, CancellationToken ct, int units = 1)
    {
        // Serialize reservations for this account across API instances within the caller's transaction.
        var lockKey = $"system-ai-{kind}:{userId}";
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct);
        var day = now.Date;
        var month = day.AddDays(1 - day.Day);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.system_ai_clip_reservations (id, user_id, reserved_at, kind, units)
            SELECT {reservationId}, {userId}, {now}, {kind}, {units}
            WHERE EXISTS (
                SELECT 1 FROM public.system_ai_clip_reservations
                WHERE id = {reservationId} AND user_id = {userId} AND kind = {kind}
            ) OR (
                SELECT ({monthly} IS NULL OR COALESCE(sum(units), 0) + {units} <= {monthly})
                    AND ({daily} IS NULL OR COALESCE(sum(units) FILTER (WHERE reserved_at >= {day}), 0) + {units} <= {daily})
                FROM public.system_ai_clip_reservations
                WHERE user_id = {userId} AND kind = {kind} AND reserved_at >= {month}
            )
            ON CONFLICT (id) DO UPDATE SET id = EXCLUDED.id
            WHERE system_ai_clip_reservations.user_id = EXCLUDED.user_id
              AND system_ai_clip_reservations.kind = EXCLUDED.kind
            """, ct);
        return inserted == 1;
    }

      public async Task<bool> TryReserveTrialAiAsync(Guid reservationId, Guid userId, DateTime now,
          DateTime trialStartedAt, DateTime trialEndsAt, string kind, int daily, int total, CancellationToken ct, int units = 1)
      {
          var lockKey = $"trial-ai-{kind}:{userId}";
          await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct);
          var day = now.Date;
          var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
              INSERT INTO public.system_ai_clip_reservations (id, user_id, reserved_at, kind, units)
              SELECT {reservationId}, {userId}, {now}, {kind}, {units}
              WHERE EXISTS (
                  SELECT 1 FROM public.system_ai_clip_reservations
                  WHERE id = {reservationId} AND user_id = {userId} AND kind = {kind}
              ) OR (
                  SELECT COALESCE(sum(units), 0) + {units} <= {total}
                      AND COALESCE(sum(units) FILTER (WHERE reserved_at >= {day}), 0) + {units} <= {daily}
                  FROM public.system_ai_clip_reservations
                  WHERE user_id = {userId} AND kind = {kind}
                    AND reserved_at >= {trialStartedAt} AND reserved_at < {trialEndsAt}
              )
              ON CONFLICT (id) DO UPDATE SET id = EXCLUDED.id
              WHERE system_ai_clip_reservations.user_id = EXCLUDED.user_id
                AND system_ai_clip_reservations.kind = EXCLUDED.kind
              """, ct);
          return inserted == 1;
      }

    public async Task ReleaseSystemAiAsync(Guid reservationId, CancellationToken ct) =>
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM public.system_ai_clip_reservations WHERE id = {reservationId}", ct);

    public Task<WorkflowRun?> LockRunAsync(Guid id, CancellationToken ct) => db.WorkflowRuns.FromSqlInterpolated($"SELECT * FROM public.workflow_runs WHERE id = {id} FOR UPDATE").FirstOrDefaultAsync(ct);
    public Task<Workflow?> LockWorkflowAsync(Guid id, CancellationToken ct) => db.Workflows.FromSqlInterpolated($"SELECT * FROM public.workflows WHERE id = {id} FOR UPDATE").FirstOrDefaultAsync(ct);
    public Task<MockupImage?> LockMockupAsync(Guid id, CancellationToken ct) => db.MockupImages.FromSqlInterpolated($"SELECT * FROM public.mockup_images WHERE id = {id} FOR UPDATE").FirstOrDefaultAsync(ct);
    public async Task<MediaJob?> LockJobAsync(Guid id, CancellationToken ct)
    {
        var tracked = db.ChangeTracker.Entries<MediaJob>().FirstOrDefault(e => e.Entity.Id == id);
        if (tracked != null) tracked.State = EntityState.Detached;
        return await db.MediaJobs.FromSqlInterpolated($"SELECT * FROM media_jobs WHERE id = {id} FOR UPDATE").FirstOrDefaultAsync(ct);
    }
    public Task<MediaJob?> ClaimAsync(DateTime now, Guid token, CancellationToken ct) =>
        ClaimAsync(now, token, "media", ct);

    public async Task<MediaJob?> ClaimAsync(DateTime now, Guid token, string capability, CancellationToken ct)
    {
        var qualityOnly = string.Equals(capability, "video_quality", StringComparison.Ordinal);
        // An exhausted render or export job is settled together with its run by IMediaLeaseRecovery before a media
        // claim. A video quality job has no run to keep in step, so it is still failed here in one update.
        if (qualityOnly)
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE media_jobs SET status = 'failed', error_message = 'Worker lease expired after maximum attempts.', updated_at = {now} WHERE status = 'leased' AND lease_expires_at < {now} AND attempt >= maximum_attempts AND kind = 'video_quality'", ct);
        var jobs = qualityOnly
            ? await db.MediaJobs.FromSqlInterpolated($"WITH candidate AS (SELECT id FROM media_jobs WHERE kind = 'video_quality' AND (status = 'queued' AND available_at <= {now} OR status = 'leased' AND lease_expires_at < {now}) AND attempt < maximum_attempts ORDER BY available_at FOR UPDATE SKIP LOCKED LIMIT 1) UPDATE media_jobs j SET status = 'leased', attempt = attempt + 1, lease_token = {token}, lease_expires_at = {now.AddMinutes(2)}, heartbeat_at = {now}, updated_at = {now} FROM candidate c WHERE j.id = c.id RETURNING j.*").ToListAsync(ct)
            : await db.MediaJobs.FromSqlInterpolated($"WITH candidate AS (SELECT id FROM media_jobs m WHERE kind IN ('render', 'export_zip') AND (status = 'queued' AND available_at <= {now} OR status = 'leased' AND lease_expires_at < {now}) AND attempt < maximum_attempts AND (SELECT count(*) FROM media_jobs l WHERE l.user_id = m.user_id AND l.id <> m.id AND l.kind IN ('render', 'export_zip') AND l.status = 'leased' AND l.lease_expires_at >= {now}) < {MaximumLeasedPerUser} ORDER BY available_at FOR UPDATE SKIP LOCKED LIMIT 1) UPDATE media_jobs j SET status = 'leased', attempt = attempt + 1, lease_token = {token}, lease_expires_at = {now.AddMinutes(2)}, heartbeat_at = {now}, updated_at = {now} FROM candidate c WHERE j.id = c.id RETURNING j.*").ToListAsync(ct);
        return jobs.SingleOrDefault();
    }

    /// <summary>
    /// Renders and exports one seller may have in progress at once, so a batch of videos shares the workers with
    /// everyone else instead of taking them all.
    /// </summary>
    public const int MaximumLeasedPerUser = 2;

    public async Task<MediaJob?> ClaimMediaAsync(Guid jobId, long queueVersion, DateTime now, Guid token, CancellationToken ct)
    {
        var rows = await db.MediaJobs.FromSqlInterpolated($"UPDATE media_jobs SET status = 'leased', attempt = attempt + 1, lease_token = {token}, lease_expires_at = {now.AddMinutes(2)}, heartbeat_at = {now}, updated_at = {now} WHERE id = {jobId} AND queue_version = {queueVersion} AND kind IN ('render', 'export_zip') AND status = 'queued' AND available_at <= {now} AND attempt < maximum_attempts AND (SELECT count(*) FROM media_jobs l WHERE l.user_id = media_jobs.user_id AND l.id <> media_jobs.id AND l.kind IN ('render', 'export_zip') AND l.status = 'leased' AND l.lease_expires_at >= {now}) < {MaximumLeasedPerUser} RETURNING *").ToListAsync(ct);
        return rows.SingleOrDefault();
    }

    public Task<WorkflowRunGroup?> LockRunGroupAsync(Guid id, CancellationToken ct) =>
        db.WorkflowRunGroups.FromSqlInterpolated($"SELECT * FROM public.workflow_run_groups WHERE id = {id} FOR UPDATE").FirstOrDefaultAsync(ct);

    public Task<WorkflowRun?> ClaimQueuedGroupRunAsync(CancellationToken ct) =>
        db.WorkflowRuns.FromSqlInterpolated($"""
            SELECT r.* FROM public.workflow_runs r
            WHERE r.run_group_id IS NOT NULL AND (r.status = 'queued' OR (
                r.status = 'running'
                AND EXISTS (SELECT 1 FROM public.workflow_node_runs e
                    WHERE e.workflow_run_id = r.id AND e.node_type = 'export-zip' AND e.status = 'pending')
                -- A group still starting its runs product by product may have siblings to come.
                AND EXISTS (SELECT 1 FROM public.workflow_run_groups g
                    WHERE g.id = r.run_group_id AND g.status <> 'waiting_for_targets')
                AND NOT EXISTS (
                    SELECT 1 FROM public.workflow_runs sibling
                    WHERE sibling.run_group_id = r.run_group_id AND (
                        NOT EXISTS (SELECT 1 FROM public.workflow_node_runs v WHERE v.workflow_run_id = sibling.id
                            AND v.node_type = 'generate-video' AND v.status = 'succeeded')
                        OR NOT EXISTS (SELECT 1 FROM public.workflow_node_runs review WHERE review.workflow_run_id = sibling.id
                            AND review.node_type = 'review-video' AND review.status = 'succeeded')))))
            ORDER BY r.created_at, r.id LIMIT 1 FOR UPDATE OF r SKIP LOCKED
            """).FirstOrDefaultAsync(ct);

    public Task<WorkflowRun?> ClaimStalledGroupRunAsync(DateTime untouchedSince, string preparingStage, string writingStage, CancellationToken ct) =>
        db.WorkflowRuns.FromSqlInterpolated($"""
            SELECT r.* FROM public.workflow_runs r
            WHERE r.run_group_id IS NOT NULL
              AND EXISTS (SELECT 1 FROM public.workflow_node_runs n
                  WHERE n.workflow_run_id = r.id AND n.status = 'running' AND n.updated_at < {untouchedSince}
                    AND ((r.status = 'running' AND n.node_type = 'generate-video' AND n.stage = {preparingStage})
                      OR (r.status IN ('running', 'waiting_for_review', 'waiting_for_input', 'failed')
                          AND n.node_type = 'generate-listing' AND n.stage = {writingStage})))
            ORDER BY r.created_at, r.id LIMIT 1 FOR UPDATE OF r SKIP LOCKED
            """).FirstOrDefaultAsync(ct);

    public async Task<LeaseRenewal?> RenewLeaseAsync(Guid jobId, Guid leaseToken, string stage, int progress, DateTime now, DateTime leaseUntil,
        int stepThreshold, CancellationToken ct)
    {
        var renewed = await db.Database.SqlQuery<RenewedRow>($"""
            WITH previous AS (SELECT id, stage, progress FROM public.media_jobs WHERE id = {jobId} FOR UPDATE)
            UPDATE public.media_jobs j
            SET progress = GREATEST(j.progress, {progress}), stage = {stage}, heartbeat_at = {now}, lease_expires_at = {leaseUntil}
            FROM previous p
            WHERE j.id = p.id AND j.status = 'leased' AND j.lease_token = {leaseToken} AND j.lease_expires_at > {now}
              AND EXISTS (SELECT 1 FROM public.workflow_runs r WHERE r.id = j.workflow_run_id
                  AND (r.status = 'running' OR j.kind = 'render' AND r.status IN ('waiting_for_review', 'queued')))
            RETURNING j.workflow_run_id AS "RunId", j.workflow_node_run_id AS "NodeRunId",
              (SELECT r.run_group_id FROM public.workflow_runs r WHERE r.id = j.workflow_run_id) AS "RunGroupId",
              p.stage AS "PreviousStage", p.progress AS "PreviousProgress", j.progress AS "Progress",
              CASE WHEN j.kind = 'export_zip' THEN 'export-zip' ELSE 'generate-video' END AS "NodeType"
            """).ToListAsync(ct);
        if (renewed.SingleOrDefault() is not { } row) return null;
        var writeStep = row.PreviousStage != stage || row.Progress - row.PreviousProgress >= stepThreshold;
        var targetNode = row.NodeRunId;
        var nodeType = row.NodeType;
        if (writeStep && row.NodeType == "generate-video")
        {
            // With the final render deferred, Generate Video is done already: the progress belongs to the step waiting for the file.
            var generateStatus = await db.WorkflowNodeRuns.Where(node => node.Id == row.NodeRunId).Select(node => node.Status).SingleAsync(ct);
            if (generateStatus != "running")
            {
                var waiting = (await db.WorkflowNodeRuns.AsNoTracking()
                    .Where(node => node.WorkflowRunId == row.RunId && node.Status == "running"
                        && (node.NodeType == "export-zip" || node.NodeType == "publish-etsy" || node.NodeType == "publish-instagram"))
                    .Select(node => new { node.Id, node.NodeType, node.OutputSnapshot }).ToListAsync(ct))
                    .FirstOrDefault(node => node.OutputSnapshot.Contains("\"awaitingRender\":true", StringComparison.Ordinal));
                if (waiting is null) writeStep = false;
                else { targetNode = waiting.Id; nodeType = waiting.NodeType; }
            }
        }
        if (writeStep)
            await db.WorkflowNodeRuns.Where(node => node.Id == targetNode)
                .ExecuteUpdateAsync(set => set.SetProperty(node => node.Progress, row.Progress).SetProperty(node => node.Stage, stage), ct);
        return new(row.RunId, row.RunGroupId, stage, row.Progress, writeStep, nodeType);
    }

    private sealed record RenewedRow(Guid RunId, Guid NodeRunId, Guid? RunGroupId, string? PreviousStage, int PreviousProgress, int Progress, string NodeType);

    public async Task<IReadOnlyList<FailedMediaJob>> FindFailedJobsOfRunningRunsAsync(int limit, CancellationToken ct) =>
        await db.MediaJobs.AsNoTracking()
            .Where(job => job.Status == "failed" && (job.Kind == "render" || job.Kind == "export_zip") && job.WorkflowRun.Status == "running"
                // A render whose Generate Video step already ended is the final render of a video that waits for a step to need it.
                && !(job.Kind == "render" && job.WorkflowNodeRun.Status == "succeeded"))
            .OrderBy(job => job.UpdatedAt)
            .Select(job => new FailedMediaJob(job.WorkflowRunId, job.WorkflowNodeRunId, job.ErrorMessage))
            .Take(limit)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<ExpiredMediaLease>> FindExpiredMediaLeasesAsync(DateTime now, int limit, CancellationToken ct) =>
        await db.MediaJobs.AsNoTracking()
            .Where(job => (job.Kind == "render" || job.Kind == "export_zip") && job.Status == "leased" && job.LeaseExpiresAt < now)
            .OrderBy(job => job.LeaseExpiresAt)
            .Select(job => new ExpiredMediaLease(job.Id, job.WorkflowRunId))
            .Take(limit)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<ClipPhaseJob>> FindClipPhaseJobsAsync(int limit, CancellationToken ct) =>
        await db.MediaJobs.AsNoTracking()
            .Where(job => job.Kind == "render" && job.Status == "generating_clips")
            .OrderBy(job => job.AvailableAt).ThenBy(job => job.Id)
            .Select(job => new ClipPhaseJob(job.Id, job.WorkflowRunId, job.UserId, job.Payload, job.WorkflowRun.Status))
            .Take(limit)
            .ToListAsync(ct);

    public Task<bool> HasMediaWorkInFlightAsync(DateTime updatedSince, CancellationToken ct) =>
        db.MediaJobs.AsNoTracking().AnyAsync(job => (job.Kind == "render" || job.Kind == "export_zip")
            && (job.Status == "queued" || job.Status == "leased") && job.UpdatedAt >= updatedSince, ct);

    public async Task<string> GetMediaClaimStatusAsync(Guid jobId, long queueVersion, DateTime now, CancellationToken ct) =>
        await db.Database.SqlQuery<string>($"SELECT COALESCE((SELECT CASE WHEN status = 'leased' THEN 'busy' WHEN status = 'queued' AND attempt < maximum_attempts THEN 'not_due' ELSE 'obsolete' END FROM media_jobs WHERE id = {jobId} AND queue_version = {queueVersion} AND kind IN ('render', 'export_zip')), 'obsolete') AS \"Value\"").SingleAsync(ct);
}
