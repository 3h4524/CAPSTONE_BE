using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using APCS.Application.Abstractions.Instagram;
using APCS.Common.Models;
using APCS.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace APCS.Infrastructure.Services;

/// <summary>Exchanges Facebook Login for Business authorization codes without exposing secrets to the browser.</summary>
public sealed class InstagramOAuthClient(
    IHttpClientFactory clients,
    IOptions<InstagramOptions> options,
    IOptions<AppOptions> appOptions) : IInstagramOAuthClient
{
    private readonly InstagramOptions instagram = options.Value;
    private readonly AppOptions app = appOptions.Value;

    public bool IsConfigured => instagram.IsOAuthConfigured;

    public string BuildAuthorizationUrl(string state)
    {
        var query = new Dictionary<string, string>
        {
            ["client_id"] = instagram.AppId,
            ["config_id"] = instagram.ConfigId,
            ["redirect_uri"] = instagram.RedirectUri,
            ["response_type"] = "code",
            ["state"] = state,
        };
        var baseUrl = $"https://www.facebook.com/{instagram.GraphVersion.Trim('/')}/dialog/oauth";
        return $"{baseUrl}?{string.Join('&', query.Select(pair => $"{pair.Key}={Uri.EscapeDataString(pair.Value)}"))}";
    }

    public string BuildReturnUrl(string outcome, string? selectionId = null, string? detail = null)
    {
        var path = instagram.OAuthReturnPagePath.StartsWith('/') ? instagram.OAuthReturnPagePath : $"/{instagram.OAuthReturnPagePath}";
        var query = $"instagram={Uri.EscapeDataString(outcome)}";
        if (!string.IsNullOrWhiteSpace(selectionId))
            query += $"&selection={Uri.EscapeDataString(selectionId)}";
        if (!string.IsNullOrWhiteSpace(detail))
            query += $"&reason={Uri.EscapeDataString(detail)}";
        return $"{app.BaseUrl.TrimEnd('/')}{path}?{query}";
    }

    public async Task<Result<InstagramOAuthToken>> ExchangeCodeAsync(
        string code,
        CancellationToken cancellationToken = default)
    {
        var tokenUrl = $"{instagram.GraphOAuthTokenUrl}?client_id={Uri.EscapeDataString(instagram.AppId)}"
            + $"&client_secret={Uri.EscapeDataString(instagram.AppSecret)}"
            + $"&redirect_uri={Uri.EscapeDataString(instagram.RedirectUri)}"
            + $"&code={Uri.EscapeDataString(code)}";
        using var tokenResponse = await clients.CreateClient("InstagramOAuth").GetAsync(tokenUrl, cancellationToken);
        var tokenBody = await ReadJsonAsync<TokenResponse>(tokenResponse, cancellationToken);
        if (!tokenResponse.IsSuccessStatusCode || string.IsNullOrWhiteSpace(tokenBody?.AccessToken))
            return Result.Failure<InstagramOAuthToken>(Failure(tokenBody?.Error));

        var longLivedUrl = $"{instagram.GraphOAuthTokenUrl}?grant_type=fb_exchange_token"
            + $"&client_id={Uri.EscapeDataString(instagram.AppId)}"
            + $"&client_secret={Uri.EscapeDataString(instagram.AppSecret)}"
            + $"&fb_exchange_token={Uri.EscapeDataString(tokenBody.AccessToken)}";
        using var longLivedResponse = await clients.CreateClient("InstagramOAuth").GetAsync(longLivedUrl, cancellationToken);
        var longLivedBody = await ReadJsonAsync<TokenResponse>(longLivedResponse, cancellationToken);
        if (!longLivedResponse.IsSuccessStatusCode || string.IsNullOrWhiteSpace(longLivedBody?.AccessToken))
            return Result.Failure<InstagramOAuthToken>(Failure(longLivedBody?.Error));

        var expiresAt = longLivedBody.ExpiresIn is > 0
            ? DateTime.UtcNow.AddSeconds(longLivedBody.ExpiresIn.Value)
            : (DateTime?)null;
        return Result.Success(new InstagramOAuthToken(longLivedBody.AccessToken, expiresAt));
    }

    public async Task<Result<IReadOnlySet<string>>> GetGrantedPermissionsAsync(
        string accessToken,
        CancellationToken cancellationToken = default)
    {
        var response = await GetGraphAsync<PermissionsResponse>("me/permissions", accessToken, cancellationToken);
        if (response.IsFailure)
            return Result.Failure<IReadOnlySet<string>>(response.Error);

        var granted = response.Value.Permissions
            .Where(item => string.Equals(item.Status, "granted", StringComparison.OrdinalIgnoreCase))
            .Select(item => item.PermissionName)
            .Where(permission => !string.IsNullOrWhiteSpace(permission))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Result.Success<IReadOnlySet<string>>(granted);
    }

    public async Task<Result<IReadOnlyList<InstagramPageAccount>>> GetInstagramAccountsAsync(
        string accessToken,
        CancellationToken cancellationToken = default)
    {
        var fields = Uri.EscapeDataString("id,name,instagram_business_account{id,username}");
        var response = await GetGraphAsync<PagesResponse>($"me/accounts?fields={fields}", accessToken, cancellationToken);
        if (response.IsFailure)
            return Result.Failure<IReadOnlyList<InstagramPageAccount>>(response.Error);

        var accounts = response.Value.Pages
            .Where(page => page.InstagramBusinessAccount is not null
                && !string.IsNullOrWhiteSpace(page.Id)
                && !string.IsNullOrWhiteSpace(page.InstagramBusinessAccount.Id))
            .Select(page => new InstagramPageAccount(
                page.Id!,
                page.Name ?? string.Empty,
                page.InstagramBusinessAccount!.Id!,
                page.InstagramBusinessAccount.Username))
            .ToArray();
        return Result.Success<IReadOnlyList<InstagramPageAccount>>(accounts);
    }

    private async Task<Result<TResponse>> GetGraphAsync<TResponse>(
        string path,
        string accessToken,
        CancellationToken cancellationToken)
        where TResponse : GraphResponse
    {
        var separator = path.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        var url = $"{GraphUrl(path)}{separator}access_token={Uri.EscapeDataString(accessToken)}";
        using var response = await clients.CreateClient("InstagramOAuth").GetAsync(url, cancellationToken);
        var body = await ReadJsonAsync<TResponse>(response, cancellationToken);
        if (!response.IsSuccessStatusCode || body is null)
            return Result.Failure<TResponse>(Failure(body?.Error));
        if (body.Error is not null)
            return Result.Failure<TResponse>(Failure(body.Error));
        return Result.Success(body);
    }

    private string GraphUrl(string path) => $"{instagram.GraphBaseUrl.TrimEnd('/')}/{path.TrimStart('/')}";

    private static async Task<TResponse?> ReadJsonAsync<TResponse>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<TResponse>(cancellationToken: cancellationToken);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static Error Failure(GraphError? error)
    {
        if (error?.Code == 190)
            return Error.Conflict("instagram.needs_reconnect", "Instagram authorization is no longer valid. Please connect Instagram again.");
        return new Error(
            "instagram.oauth_failed",
            "Instagram authorization could not be completed.",
            ErrorType.Validation);
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] long? ExpiresIn,
        [property: JsonPropertyName("error")] GraphError? Error);

    private abstract class GraphResponse
    {
        [JsonPropertyName("error")]
        public GraphError? Error { get; init; }
    }

    private sealed class PermissionsResponse : GraphResponse
    {
        [JsonPropertyName("data")]
        public IReadOnlyList<Permission>? Items { get; init; }

        public IReadOnlyList<Permission> Permissions => Items ?? [];
    }

    private sealed record Permission(
        [property: JsonPropertyName("permission")] string PermissionName,
        [property: JsonPropertyName("status")] string Status);

    private sealed class PagesResponse : GraphResponse
    {
        [JsonPropertyName("data")]
        public IReadOnlyList<Page>? PageData { get; init; }

        public IReadOnlyList<Page> Pages => PageData ?? [];
    }

    private sealed record Page(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("instagram_business_account")] InstagramBusinessAccount? InstagramBusinessAccount);

    private sealed record InstagramBusinessAccount(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("username")] string? Username);

    private sealed record GraphError(
        [property: JsonPropertyName("code")] int? Code,
        [property: JsonPropertyName("error_subcode")] int? ErrorSubcode,
        [property: JsonPropertyName("message")] string? Message);
}
