using System.ComponentModel.DataAnnotations;

namespace APCS.Infrastructure.Options;

/// <summary>Bounds the number of HTTP requests an API instance lets reach application code at once.</summary>
public sealed class GlobalRequestQueueOptions
{
    public const string SectionName = "GlobalRequestQueue";

    public bool Enabled { get; set; } = true;

    [Range(1, 10_000)]
    public int MaxConcurrentRequests { get; set; } = 100;

    [Range(0, 100_000)]
    public int QueueLimit { get; set; } = 500;
}
