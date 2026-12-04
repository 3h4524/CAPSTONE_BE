namespace APCS.Infrastructure.Options;

public sealed class ReplicationHealthOptions
{
    public int TimeoutSeconds { get; set; } = 5;
    public long MaximumReplayGapBytes { get; set; } = 16 * 1024 * 1024;
    public int ReadLockTimeoutMilliseconds { get; set; } = 5_000;
}
