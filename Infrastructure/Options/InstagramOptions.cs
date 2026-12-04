namespace APCS.Infrastructure.Options;

public sealed class InstagramOptions
{
    public const string SectionName = "Instagram";
    public string? AccessToken { get; set; }
    public string? AccountId { get; set; }
    public string GraphBaseUrl { get; set; } = "https://graph.facebook.com/v27.0/";
    public int RequestTimeoutSeconds { get; set; } = 120;
}
