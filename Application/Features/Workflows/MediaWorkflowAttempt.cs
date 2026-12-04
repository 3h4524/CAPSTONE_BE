using APCS.Application.Abstractions.Persistence;
using APCS.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace APCS.Application.Features.Workflows;

internal static class MediaWorkflowAttempt
{
    public static async Task QueueRegenerationAsync(IRepository<WorkflowNodeAttempt>? attempts,
        Guid nodeId, DateTime now, CancellationToken ct)
    {
        if (attempts is null) return;
        var latest = await LatestAsync(attempts, nodeId, ct);
        if (latest is { Status: "queued" or "running" })
        {
            latest.Status = "cancelled";
            latest.FinishedAt = now;
        }

        await attempts.AddAsync(new WorkflowNodeAttempt
        {
            Id = Guid.NewGuid(),
            WorkflowNodeRunId = nodeId,
            AttemptNumber = (latest?.AttemptNumber ?? 0) + 1,
            Trigger = "regenerate",
            Status = "queued",
            RequestedAt = now
        }, cancellationToken: ct);
    }

    public static async Task StartAsync(IRepository<WorkflowNodeAttempt>? attempts, MediaJob job, CancellationToken ct)
    {
        if (attempts is null) return;
        var latest = await LatestAsync(attempts, job.WorkflowNodeRunId, ct);
        if (latest is { Status: "queued" })
        {
            latest.Status = "running";
            latest.StartedAt = job.UpdatedAt;
            return;
        }

        if (latest is { Status: "running" })
        {
            latest.Status = "failed";
            latest.FinishedAt = job.UpdatedAt;
            latest.ErrorCode = "MEDIA_LEASE_EXPIRED";
        }

        await attempts.AddAsync(new WorkflowNodeAttempt
        {
            Id = Guid.NewGuid(),
            WorkflowNodeRunId = job.WorkflowNodeRunId,
            AttemptNumber = (latest?.AttemptNumber ?? 0) + 1,
            Trigger = job.Attempt > 1 ? "auto_retry" : latest is null ? "initial" : "manual_retry",
            Status = "running",
            RequestedAt = job.AvailableAt <= job.UpdatedAt ? job.AvailableAt : job.UpdatedAt,
            StartedAt = job.UpdatedAt
        }, cancellationToken: ct);
    }

    public static async Task FinishAsync(IRepository<WorkflowNodeAttempt>? attempts, Guid nodeId,
        string status, DateTime finishedAt, string? stage, string? errorCode, CancellationToken ct)
    {
        if (attempts is null) return;
        var attempt = await LatestAsync(attempts, nodeId, ct);
        if (attempt is not { Status: "running" }) return;

        attempt.Status = status;
        attempt.FinishedAt = finishedAt;
        attempt.FailureStage = stage;
        attempt.ErrorCode = errorCode;
    }

    private static async Task<WorkflowNodeAttempt?> LatestAsync(IRepository<WorkflowNodeAttempt> attempts,
        Guid nodeId, CancellationToken ct)
    {
        var id = await attempts.Query().Where(attempt => attempt.WorkflowNodeRunId == nodeId)
            .OrderByDescending(attempt => attempt.AttemptNumber).Select(attempt => (Guid?)attempt.Id).FirstOrDefaultAsync(ct);
        return id is { } attemptId ? await attempts.GetByIdAsync(attemptId, ct) : null;
    }
}
