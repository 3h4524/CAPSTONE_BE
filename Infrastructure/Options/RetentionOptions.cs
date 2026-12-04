using System.ComponentModel.DataAnnotations;
using APCS.Common.Constants;

namespace APCS.Infrastructure.Options;

/// <summary>Controls the safe, batched retention pass run by the API.</summary>
public sealed class RetentionOptions
{
    public const string SectionName = ConfigurationSections.Retention;

    /// <summary>Whether the background cleanup is active.</summary>
    public bool Enabled { get; set; }

    /// <summary>How often the cleanup pass runs.</summary>
    [Range(5, 10080)]
    public int IntervalMinutes { get; set; } = 1440;

    /// <summary>Maximum rows removed by one SQL statement.</summary>
    [Range(100, 10000)]
    public int BatchSize { get; set; } = 1000;

    /// <summary>Maximum rows compacted in one market snapshot statement.</summary>
    [Range(1000, 10000)]
    public int MarketSnapshotBatchSize { get; set; } = 5000;

    /// <summary>Published media outbox rows older than this are removed.</summary>
    [Range(1, 365)]
    public int MediaOutboxDays { get; set; } = 7;

    /// <summary>Finished test reports older than this are removed.</summary>
    [Range(7, 730)]
    public int TestReportDays { get; set; } = 90;

    /// <summary>Expired or revoked authentication tokens older than this are removed.</summary>
    [Range(1, 365)]
    public int AuthTokenGraceDays { get; set; } = 7;

    /// <summary>Superseded market snapshots keep their full payload for this many days.</summary>
    [Range(1, 365)]
    public int MarketSnapshotFullTextDays { get; set; } = 7;

    /// <summary>Maximum batches of market snapshots compacted by one pass.</summary>
    [Range(1, 100)]
    public int MaxMarketSnapshotBatchesPerRun { get; set; } = 10;

    /// <summary>Audit log rows older than this are removed.</summary>
    [Range(1, 3650)]
    public int AuditLogDays { get; set; } = 730;

    /// <summary>Terminal workflow runs older than this are removed when no dependent artifact references them.</summary>
    [Range(1, 3650)]
    public int WorkflowRunDays { get; set; } = 365;
}
