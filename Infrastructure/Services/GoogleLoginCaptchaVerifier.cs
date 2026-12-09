using System.Net.Http.Json;
using System.Text.Json;
using APCS.Application.Abstractions.Authentication;
using APCS.Infrastructure.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace APCS.Infrastructure.Services;

public sealed class GoogleLoginCaptchaVerifier(
    HttpClient client,
    IOptions<LoginCaptchaOptions> options,
    IOptions<AppOptions> appOptions,
    ILogger<GoogleLoginCaptchaVerifier> logger) : ILoginCaptchaVerifier
{
    public const string ApiKeyHeader = "X-Goog-Api-Key";
    private const string LoginAction = "LOGIN";

    private readonly LoginCaptchaOptions settings = options.Value;
    private readonly string[] allowedHostnames = options.Value.AllowedHostnames.Split(
        ';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public string? SiteKey =>
        string.IsNullOrWhiteSpace(settings.ProjectId) ||
        string.IsNullOrWhiteSpace(settings.SiteKey) ||
        string.IsNullOrWhiteSpace(settings.ApiKey)
            ? null
            : settings.SiteKey.Trim();

    public async Task<LoginCaptchaResult> VerifyAsync(string token, CancellationToken cancellationToken)
    {
        if (SiteKey is not { } siteKey)
        {
            return LoginCaptchaResult.Unavailable;
        }

        var project = Uri.EscapeDataString(settings.ProjectId.Trim());
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://recaptchaenterprise.googleapis.com/v1/projects/{project}/assessments");
        request.Headers.Add(ApiKeyHeader, settings.ApiKey.Trim());
        request.Content = JsonContent.Create(new { @event = new { token, siteKey, expectedAction = LoginAction } });

        try
        {
            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("The login CAPTCHA assessment returned HTTP {StatusCode}.", (int)response.StatusCode);
                return LoginCaptchaResult.Unavailable;
            }

            var assessment = await response.Content.ReadFromJsonAsync<Assessment>(cancellationToken);
            if (assessment?.TokenProperties is not { } properties)
            {
                logger.LogWarning("The login CAPTCHA assessment omitted its token properties.");
                return LoginCaptchaResult.Unavailable;
            }

            return properties.Valid &&
                string.Equals(properties.Action, LoginAction, StringComparison.OrdinalIgnoreCase) &&
                IsAllowedHostname(properties.Hostname)
                ? LoginCaptchaResult.Valid
                : LoginCaptchaResult.Invalid;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            exception is HttpRequestException or OperationCanceledException or JsonException)
        {
            logger.LogWarning("The login CAPTCHA assessment could not be completed.");
            return LoginCaptchaResult.Unavailable;
        }
    }

    private bool IsAllowedHostname(string? hostname) =>
        allowedHostnames.Length > 0
            ? allowedHostnames.Contains(hostname, StringComparer.OrdinalIgnoreCase)
            : Uri.TryCreate(appOptions.Value.BaseUrl, UriKind.Absolute, out var appUrl) &&
                string.Equals(appUrl.Host, hostname, StringComparison.OrdinalIgnoreCase);

    private sealed record Assessment(TokenProperties? TokenProperties);
    private sealed record TokenProperties(bool Valid, string? Hostname, string? Action);
}
