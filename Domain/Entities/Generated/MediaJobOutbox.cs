using System;
using System.Collections.Generic;

namespace APCS.Domain.Entities;

public partial class MediaJobOutbox
{
    public Guid EventId { get; set; }

    public Guid JobId { get; set; }

    public long QueueVersion { get; set; }

    public string Kind { get; set; } = null!;

    public DateTime AvailableAt { get; set; }

    public DateTime? PublishedAt { get; set; }

    public Guid? ClaimToken { get; set; }

    public DateTime? ClaimUntil { get; set; }

    public int Attempts { get; set; }

    public DateTime NextAttemptAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual MediaJob Job { get; set; } = null!;
}
