using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using APCS.Application.Features.Shops;
using APCS.Common.Models;
using APCS.Infrastructure.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace APCS.Infrastructure.Services;

/// <summary>
/// Publishes media to the Instagram account connected by the workflow owner. Meta downloads every URL itself, so each
/// URL must be publicly reachable.
/// </summary>
public sealed class InstagramPublishingService(
    IHttpClientFactory clients,
    IInstagramIntegrationService integrations,
    IOptions<InstagramOptions> options,
    ILogger<InstagramPublishingService>? logger = null) : IInstagramPublishingService
{
    public Task<Result<InstagramPublishResponse>> PublishImageAsync(
        Guid userId,
        string imageUrl,
        string? caption,
        CancellationToken cancellationToken = default) =>
        PublishAsync(userId, [new InstagramMedia(imageUrl)], caption, cancellationToken);

    public async Task<Result<InstagramPublishResponse>> PublishAsync(
        Guid userId,
        IReadOnlyList<InstagramMedia> media,
        string? caption,
        CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        if (media.Count == 0)
            return Result.Failure<InstagramPublishResponse>(Error.Validation("Instagram needs at least one photo or video to publish."));
        if (media.Count > IInstagramPublishingService.MaxCarouselItems)
            return Result.Failure<InstagramPublishResponse>(Error.Validation($"An Instagram post holds at most {IInstagramPublishingService.MaxCarouselItems} photos and videos."));
        if (media.Any(item => !Uri.TryCreate(item.Url, UriKind.Absolute, out _)))
            return Result.Failure<InstagramPublishResponse>(Error.Validation("Instagram requires a publicly reachable image URL."));

        var connection = await integrations.GetPublishingCredentialsAsync(userId, cancellationToken);
        if (connection.IsFailure)
            return Result.Failure<InstagramPublishResponse>(connection.Error);

        var accountId = connection.Value.InstagramAccountId;
        var graph = new Graph(
            clients.CreateClient("InstagramGraph"),
            settings,
            accountId,
            connection.Value.AccessToken,
            logger ?? NullLogger<InstagramPublishingService>.Instance);

        string containerId;
        if (media.Count == 1)
        {
            var single = media[0];
            var created = await graph.CreateContainerAsync(single.IsVideo
                ? new() { ["media_type"] = "REELS", ["video_url"] = single.Url, ["caption"] = caption ?? string.Empty }
                : new() { ["image_url"] = single.Url, ["caption"] = caption ?? string.Empty },
                single.IsVideo ? "the video" : "the photo", cancellationToken);
            if (created.IsFailure)
                return await FailureAsync(created.Error, graph.LastError, userId, accountId, cancellationToken);

            containerId = created.Value;
            if (single.IsVideo && await graph.WaitUntilFinishedAsync(containerId, cancellationToken) is { } reelNotReady)
                return await FailureAsync(reelNotReady, graph.LastError, userId, accountId, cancellationToken);
        }
        else
        {
            var children = new List<string>(media.Count);
            foreach (var (item, index) in media.Select((item, index) => (item, index)))
            {
                var child = await graph.CreateContainerAsync(item.IsVideo
                    ? new() { ["media_type"] = "VIDEO", ["video_url"] = item.Url, ["is_carousel_item"] = "true" }
                    : new() { ["image_url"] = item.Url, ["is_carousel_item"] = "true" },
                    $"item {index + 1} of {media.Count} ({(item.IsVideo ? "video" : "photo")})", cancellationToken);
                if (child.IsFailure)
                    return await FailureAsync(child.Error, graph.LastError, userId, accountId, cancellationToken);
                children.Add(child.Value);
            }

            foreach (var (item, id) in media.Zip(children))
                if (item.IsVideo && await graph.WaitUntilFinishedAsync(id, cancellationToken) is { } videoNotReady)
                    return await FailureAsync(videoNotReady, graph.LastError, userId, accountId, cancellationToken);

            var carousel = await graph.CreateContainerAsync(new()
            {
                ["media_type"] = "CAROUSEL",
                ["children"] = string.Join(',', children),
                ["caption"] = caption ?? string.Empty,
            }, "the carousel", cancellationToken);
            if (carousel.IsFailure)
                return await FailureAsync(carousel.Error, graph.LastError, userId, accountId, cancellationToken);

            containerId = carousel.Value;
            if (await graph.WaitUntilFinishedAsync(containerId, cancellationToken) is { } carouselNotReady)
                return await FailureAsync(carouselNotReady, graph.LastError, userId, accountId, cancellationToken);
        }

        using var publish = await graph.PostAsync("media_publish", new() { ["creation_id"] = containerId }, cancellationToken);
        var published = await graph.ReadAsync(publish, "media_publish", cancellationToken);
        if (!publish.IsSuccessStatusCode || string.IsNullOrWhiteSpace(published?.Id))
            return await FailureAsync(
                Error.Failure("instagram.publish_failed", "Instagram media could not be published: " + ErrorText(published)),
                graph.LastError,
                userId,
                accountId,
                cancellationToken);

        var permalink = published.Permalink ?? await graph.PermalinkAsync(published.Id, cancellationToken);
        return Result.Success(new InstagramPublishResponse(published.Id, permalink));
    }

    private async Task<Result<InstagramPublishResponse>> FailureAsync(
        Error error,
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

        return Result.Failure<InstagramPublishResponse>(error);
    }

    internal static string ErrorText(GraphResponse? response)
    {
        if (response?.Error is not { } error) return "Meta returned an unknown error.";
        var text = string.Join(" ", new[] { error.UserTitle, error.UserMessage ?? error.Message }
            .Where(part => !string.IsNullOrWhiteSpace(part)));
        if (string.IsNullOrWhiteSpace(text)) text = "Meta returned an unknown error.";
        var details = new List<string>();
        if (error.Code is { } code) details.Add($"code {code}");
        if (error.Subcode is { } subcode) details.Add($"subcode {subcode}");
        if (!string.IsNullOrWhiteSpace(error.TraceId)) details.Add($"fbtrace {error.TraceId}");
        return details.Count == 0 ? text : $"{text} ({string.Join(", ", details)})";
    }

    private sealed class Graph(HttpClient client, InstagramOptions settings, string accountId, string token, ILogger logger)
    {
        public GraphResponse? LastError { get; private set; }

        public Task<HttpResponseMessage> PostAsync(string edge, Dictionary<string, string> form, CancellationToken cancellationToken)
        {
            form["access_token"] = token;
            return client.PostAsync($"{accountId}/{edge}", new FormUrlEncodedContent(form), cancellationToken);
        }

        public async Task<GraphResponse?> ReadAsync(HttpResponseMessage response, string what, CancellationToken cancellationToken)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
                logger.LogWarning("Instagram Graph refused {What}: HTTP {Status} {Body}", what, (int)response.StatusCode, body);
            try
            {
                var parsed = string.IsNullOrWhiteSpace(body) ? null : JsonSerializer.Deserialize<GraphResponse>(body);
                LastError = parsed?.Error is null ? LastError : parsed;
                return parsed;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public async Task<Result<string>> CreateContainerAsync(Dictionary<string, string> form, string what, CancellationToken cancellationToken)
        {
            using var response = await PostAsync("media", form, cancellationToken);
            var created = await ReadAsync(response, what, cancellationToken);
            return response.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(created?.Id)
                ? Result.Success(created.Id)
                : Result.Failure<string>(Error.Failure("instagram.container_failed",
                    $"Instagram media container could not be created for {what}: {ErrorText(created)}"));
        }

        public async Task<Error?> WaitUntilFinishedAsync(string containerId, CancellationToken cancellationToken)
        {
            var waited = Stopwatch.StartNew();
            while (true)
            {
                using var response = await client.GetAsync(
                    $"{containerId}?fields=status_code,status&access_token={Uri.EscapeDataString(token)}", cancellationToken);
                var state = await ReadAsync(response, "the media status", cancellationToken);
                if (!response.IsSuccessStatusCode)
                    return Error.Failure("instagram.status_failed", "Instagram did not say whether the media is ready: " + ErrorText(state));
                switch (state?.StatusCode)
                {
                    case "FINISHED" or "PUBLISHED":
                        return null;
                    case "ERROR" or "EXPIRED":
                        return Error.Failure("instagram.processing_failed",
                            "Instagram could not process the media: " + (state.Status ?? state.StatusCode)
                            + ". Videos in a post must be MP4 (H.264/AAC), 3 to 60 seconds long.");
                }
                if (waited.Elapsed.TotalSeconds >= settings.MaxProcessingSeconds)
                    return Error.Failure("instagram.processing_timeout",
                        $"Instagram was still processing the media after {settings.MaxProcessingSeconds / 60} minutes. Retry this step.");
                if (settings.StatusPollSeconds > 0)
                    await Task.Delay(TimeSpan.FromSeconds(settings.StatusPollSeconds), cancellationToken);
            }
        }

        public async Task<string?> PermalinkAsync(string mediaId, CancellationToken cancellationToken)
        {
            try
            {
                using var response = await client.GetAsync($"{mediaId}?fields=permalink&access_token={Uri.EscapeDataString(token)}", cancellationToken);
                return response.IsSuccessStatusCode ? (await ReadAsync(response, "the permalink", cancellationToken))?.Permalink : null;
            }
            catch (HttpRequestException)
            {
                return null;
            }
        }
    }

    internal sealed record GraphResponse(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("permalink")] string? Permalink,
        [property: JsonPropertyName("status_code")] string? StatusCode,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("error")] GraphError? Error);

    internal sealed record GraphError(
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("code")] int? Code = null,
        [property: JsonPropertyName("error_subcode")] int? Subcode = null,
        [property: JsonPropertyName("error_user_title")] string? UserTitle = null,
        [property: JsonPropertyName("error_user_msg")] string? UserMessage = null,
        [property: JsonPropertyName("fbtrace_id")] string? TraceId = null);
}
