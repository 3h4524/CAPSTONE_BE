using APCS.Common.Models;

namespace APCS.Application.Abstractions.Instagram;

/// <summary>Application-facing Instagram OAuth settings.</summary>
public sealed class InstagramOAuthSettings
{
    public const string SectionName = "Instagram";

    public string RequiredPermissions { get; set; } = "instagram_basic,instagram_content_publish,pages_show_list,pages_read_engagement,business_management";
}

/// <summary>Handles the server-side Facebook Login for Business OAuth exchange used for Instagram.</summary>
public interface IInstagramOAuthClient
{
    bool IsConfigured { get; }

    string BuildAuthorizationUrl(string state);

    string BuildReturnUrl(string outcome, string? selectionId = null, string? detail = null);

    Task<Result<InstagramOAuthToken>> ExchangeCodeAsync(
        string code,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlySet<string>>> GetGrantedPermissionsAsync(
        string accessToken,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<InstagramPageAccount>>> GetInstagramAccountsAsync(
        string accessToken,
        CancellationToken cancellationToken = default);
}

/// <summary>Credentials returned after the Facebook Login for Business authorization-code exchange.</summary>
public sealed record InstagramOAuthToken(
    string AccessToken,
    DateTime? ExpiresAtUtc);

/// <summary>An Instagram Professional account exposed through a managed Facebook Page.</summary>
public sealed record InstagramPageAccount(
    string PageId,
    string PageName,
    string InstagramAccountId,
    string? InstagramUsername);
