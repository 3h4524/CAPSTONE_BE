using System.Net.Http.Json;
using System.Text.Json.Serialization;
using APCS.Application.Features.Shops;
using APCS.Common.Models;

namespace APCS.Infrastructure.Services;

public sealed class InstagramPublishingService(
    IHttpClientFactory clients,
    IInstagramIntegrationService integrations) : IInstagramPublishingService
{
    public async Task<Result<InstagramPublishResponse>> PublishImageAsync(
        Guid userId,
        string imageUrl,
        string? caption,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(imageUrl, UriKind.Absolute, out _))
            return Result.Failure<InstagramPublishResponse>(Error.Validation("Instagram requires a publicly reachable image URL."));

        var connection = await integrations.GetPublishingCredentialsAsync(userId, cancellationToken);
        if (connection.IsFailure)
            return Result.Failure<InstagramPublishResponse>(connection.Error);

        var client = clients.CreateClient("InstagramGraph");
        using var create = await client.PostAsync($"{connection.Value.InstagramAccountId}/media", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["image_url"] = imageUrl,
            ["caption"] = caption ?? string.Empty,
            ["access_token"] = connection.Value.AccessToken,
        }), cancellationToken);
        var created = await create.Content.ReadFromJsonAsync<GraphResponse>(cancellationToken: cancellationToken);
        if (!create.IsSuccessStatusCode || string.IsNullOrWhiteSpace(created?.Id))
            return await FailureAsync("instagram.container_failed", created, userId, connection.Value.InstagramAccountId, cancellationToken);

        using var publish = await client.PostAsync($"{connection.Value.InstagramAccountId}/media_publish", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["creation_id"] = created.Id,
            ["access_token"] = connection.Value.AccessToken,
        }), cancellationToken);
        var published = await publish.Content.ReadFromJsonAsync<GraphResponse>(cancellationToken: cancellationToken);
        if (!publish.IsSuccessStatusCode || string.IsNullOrWhiteSpace(published?.Id))
            return await FailureAsync("instagram.publish_failed", published, userId, connection.Value.InstagramAccountId, cancellationToken);

        return Result.Success(new InstagramPublishResponse(published.Id, published.Permalink));
    }

    private async Task<Result<InstagramPublishResponse>> FailureAsync(
        string code,
        GraphResponse? response,
        Guid userId,
        string instagramAccountId,
        CancellationToken cancellationToken)
    {
        if (response?.Error?.Code == 190)
        {
            await integrations.MarkNeedsReconnectAsync(userId, instagramAccountId, cancellationToken);
            return Result.Failure<InstagramPublishResponse>(Error.Conflict(
                "instagram.needs_reconnect",
                "Instagram authorization is no longer valid. Please connect Instagram again."));
        }

        return Result.Failure<InstagramPublishResponse>(Error.Failure(
            code,
            "Instagram could not complete the publishing request."));
    }

    private sealed record GraphResponse(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("permalink")] string? Permalink,
        [property: JsonPropertyName("error")] GraphError? Error);
    private sealed record GraphError(
        [property: JsonPropertyName("code")] int? Code,
        [property: JsonPropertyName("error_subcode")] int? ErrorSubcode,
        [property: JsonPropertyName("message")] string? Message);
}
