namespace APCS.Infrastructure.Options;

public sealed class InstagramOptions
{
    public const string SectionName = "Instagram";
    public string? AccessToken { get; set; }
    public string? AccountId { get; set; }
    public string GraphBaseUrl { get; set; } = "https://graph.facebook.com/v27.0/";
    public int RequestTimeoutSeconds { get; set; } = 120;
    /// <summary>How often a container Meta is still processing (a video, a carousel) is checked.</summary>
    public double StatusPollSeconds { get; set; } = 5;
    /// <summary>How long a container may stay in processing before the post is given up.</summary>
    public int MaxProcessingSeconds { get; set; } = 600;
}
