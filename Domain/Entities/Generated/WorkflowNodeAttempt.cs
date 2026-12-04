using System;
using System.Collections.Generic;

namespace APCS.Domain.Entities;

public partial class WorkflowNodeAttempt
{
    public Guid Id { get; set; }

    public Guid WorkflowNodeRunId { get; set; }

    public int AttemptNumber { get; set; }

    public string Trigger { get; set; } = null!;

    public string Status { get; set; } = null!;

    public DateTime RequestedAt { get; set; }

    public DateTime? StartedAt { get; set; }

    public DateTime? FinishedAt { get; set; }

    public string? FailureStage { get; set; }

    public string? ErrorCode { get; set; }

    public string? ErrorSummary { get; set; }

    public virtual WorkflowNodeRun WorkflowNodeRun { get; set; } = null!;
}
