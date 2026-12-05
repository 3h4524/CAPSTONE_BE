namespace APCS.Infrastructure.Options;

public sealed class InstagramOptions
{
    public const string SectionName = "Instagram";

    /// <summary>Meta App ID from App settings &gt; Basic.</summary>
    public string AppId { get; set; } = string.Empty;

    /// <summary>Meta App Secret; this value must remain server-side.</summary>
    public string AppSecret { get; set; } = string.Empty;

    /// <summary>Facebook Login for Business configuration ID.</summary>
    public string ConfigId { get; set; } = string.Empty;

    public string RedirectUri { get; set; } = "https://podivo.io.vn/api/integrations/instagram/oauth/callback";
    public string GraphVersion { get; set; } = "v27.0";
    public string RequiredPermissions { get; set; } = "instagram_basic,instagram_content_publish,pages_show_list,pages_read_engagement,business_management";
    public string OAuthReturnPagePath { get; set; } = "/instagram/callback";
    public int RequestTimeoutSeconds { get; set; } = 120;
    /// <summary>How often a container Meta is still processing is checked.</summary>
    public double StatusPollSeconds { get; set; } = 5;
    /// <summary>Maximum number of child media containers created at the same time for a carousel.</summary>
    public int MaxConcurrentContainerCreations { get; set; } = 4;
    /// <summary>Maximum number of attempts for transient Meta API failures.</summary>
    public int MaxRetryAttempts { get; set; } = 3;
    /// <summary>Initial delay between transient Meta API retries. Later retries use exponential backoff.</summary>
    public double RetryBaseDelaySeconds { get; set; } = 0.5;
    /// <summary>How long a container may stay in processing before the post is given up.</summary>
    public int MaxProcessingSeconds { get; set; } = 600;

    public bool IsOAuthConfigured => !string.IsNullOrWhiteSpace(AppId)
        && !string.IsNullOrWhiteSpace(AppSecret)
        && !string.IsNullOrWhiteSpace(ConfigId)
        && Uri.TryCreate(RedirectUri, UriKind.Absolute, out _);

    public string GraphBaseUrl => $"https://graph.facebook.com/{GraphVersion.Trim('/')}/";

    public string GraphOAuthTokenUrl => $"{GraphBaseUrl}oauth/access_token";
}
