namespace APCS.Infrastructure.Options;

public sealed class LoginCaptchaOptions
{
    public const string SectionName = "Authentication:LoginCaptcha";

    public string ProjectId { get; set; } = "";
    public string SiteKey { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string AllowedHostnames { get; set; } = "";
}
