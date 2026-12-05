using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using APCS.Application.Abstractions.Instagram;
using APCS.Common.Models;

namespace APCS.Infrastructure.Services;

/// <summary>Validates a seller's Instagram token and resolves the account it represents.</summary>
public sealed class InstagramAccountClient(IHttpClientFactory clients) : IInstagramAccountClient
{
    public async Task<Result<InstagramAccountInfo>> ResolveAsync(
        string accessToken,
        string? expectedInstagramAccountId,
        CancellationToken cancellationToken = default)
    {
        var path = string.IsNullOrWhiteSpace(expectedInstagramAccountId)
            ? "me?fields=id,username"
            : $"{Uri.EscapeDataString(expectedInstagramAccountId.Trim())}?fields=id,username";
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await clients.CreateClient("InstagramGraph").SendAsync(request, cancellationToken);
        GraphResponse? body;
        try
        {
            body = await response.Content.ReadFromJsonAsync<GraphResponse>(cancellationToken: cancellationToken);
        }
        catch (System.Text.Json.JsonException)
        {
            body = null;
        }
        if (!response.IsSuccessStatusCode || string.IsNullOrWhiteSpace(body?.Id))
            return Result.Failure<InstagramAccountInfo>(body?.Error?.Code == 190
                ? Error.Conflict("instagram.needs_reconnect", "Instagram authorization is no longer valid. Please connect Instagram again.")
                : Error.Validation("Meta did not accept this Instagram connection."));
        if (!string.IsNullOrWhiteSpace(expectedInstagramAccountId)
            && !string.Equals(expectedInstagramAccountId.Trim(), body.Id, StringComparison.Ordinal))
            return Result.Failure<InstagramAccountInfo>(new Error(
                "instagram.account_mismatch",
                "The access token does not belong to the supplied Instagram account ID.",
                ErrorType.Validation));
        return Result.Success(new InstagramAccountInfo(body.Id, body.Username));
    }

    private sealed record GraphResponse(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("username")] string? Username,
        [property: JsonPropertyName("error")] GraphError? Error);

    private sealed record GraphError(
        [property: JsonPropertyName("code")] int? Code,
        [property: JsonPropertyName("message")] string? Message);
}
