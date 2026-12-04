using System.Net.Http.Json;
using System.Text.Json.Serialization;
using APCS.Application.Features.Shops;
using APCS.Application.Abstractions.AI;
using APCS.Common.Models;
using APCS.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace APCS.Infrastructure.Services;

public sealed class InstagramPublishingService(
    IHttpClientFactory clients,
    IOptions<InstagramOptions> options,
    ISystemApiKeyPool systemKeys) : IInstagramPublishingService
{
    public async Task<Result<InstagramPublishResponse>> PublishImageAsync(string imageUrl, string? caption, CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.AccountId))
            return Result.Failure<InstagramPublishResponse>(Error.Conflict("instagram.not_configured", "Instagram AccountId is not configured."));
        if (!Uri.TryCreate(imageUrl, UriKind.Absolute, out _))
            return Result.Failure<InstagramPublishResponse>(Error.Validation("Instagram requires a publicly reachable image URL."));

        await using var lease = await systemKeys.AcquireAsync(SystemApiKeyProviders.Instagram, cancellationToken);
        if (lease is null)
            return Result.Failure<InstagramPublishResponse>(Error.Conflict("instagram.key_unavailable", "No active Instagram system API key is available."));
        var client = clients.CreateClient("InstagramGraph");
        using var create = await client.PostAsync($"{settings.AccountId}/media", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["image_url"] = imageUrl,
            ["caption"] = caption ?? string.Empty,
            ["access_token"] = lease.ApiKey,
        }), cancellationToken);
        var created = await create.Content.ReadFromJsonAsync<GraphResponse>(cancellationToken: cancellationToken);
        if (!create.IsSuccessStatusCode || string.IsNullOrWhiteSpace(created?.Id))
            return Result.Failure<InstagramPublishResponse>(Error.Failure("instagram.container_failed", "Instagram media container could not be created: " + ErrorText(created)));

        using var publish = await client.PostAsync($"{settings.AccountId}/media_publish", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["creation_id"] = created.Id,
            ["access_token"] = lease.ApiKey,
        }), cancellationToken);
        var published = await publish.Content.ReadFromJsonAsync<GraphResponse>(cancellationToken: cancellationToken);
        if (!publish.IsSuccessStatusCode || string.IsNullOrWhiteSpace(published?.Id))
            return Result.Failure<InstagramPublishResponse>(Error.Failure("instagram.publish_failed", "Instagram media could not be published: " + ErrorText(published)));

        return Result.Success(new InstagramPublishResponse(published.Id, published.Permalink));
    }

    private static string ErrorText(GraphResponse? response) => response?.Error?.Message ?? "Meta returned an unknown error.";

    private sealed record GraphResponse(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("permalink")] string? Permalink,
        [property: JsonPropertyName("error")] GraphError? Error);
    private sealed record GraphError([property: JsonPropertyName("message")] string? Message);
}
