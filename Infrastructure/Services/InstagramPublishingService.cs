using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using APCS.Application.Features.Shops;
using APCS.Application.Abstractions.AI;
using APCS.Common.Models;
using APCS.Infrastructure.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace APCS.Infrastructure.Services;

/// <summary>
/// Publishes to the Instagram account set in <see cref="InstagramOptions.AccountId"/> through the Graph API's content
/// publishing flow: a container per item, a carousel container around them when there are several, then media_publish.
/// Meta downloads every item itself, so each URL must be publicly reachable.
/// </summary>
public sealed class InstagramPublishingService(
    IHttpClientFactory clients,
    IOptions<InstagramOptions> options,
    ISystemApiKeyPool systemKeys,
    ILogger<InstagramPublishingService>? logger = null) : IInstagramPublishingService
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.AccountId);

    public Task<Result<InstagramPublishResponse>> PublishImageAsync(string imageUrl, string? caption, CancellationToken cancellationToken = default) =>
        PublishAsync([new InstagramMedia(imageUrl)], caption, cancellationToken);

    public async Task<Result<InstagramPublishResponse>> PublishAsync(IReadOnlyList<InstagramMedia> media, string? caption, CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.AccountId))
            return Result.Failure<InstagramPublishResponse>(Error.Conflict("instagram.not_configured", "Instagram AccountId is not configured."));
        if (media.Count == 0)
            return Result.Failure<InstagramPublishResponse>(Error.Validation("Instagram needs at least one photo or video to publish."));
        if (media.Count > IInstagramPublishingService.MaxCarouselItems)
            return Result.Failure<InstagramPublishResponse>(Error.Validation($"An Instagram post holds at most {IInstagramPublishingService.MaxCarouselItems} photos and videos."));
        if (media.Any(item => !Uri.TryCreate(item.Url, UriKind.Absolute, out _)))
            return Result.Failure<InstagramPublishResponse>(Error.Validation("Instagram requires a publicly reachable image URL."));

        await using var lease = await systemKeys.AcquireAsync(SystemApiKeyProviders.Instagram, cancellationToken);
        if (lease is null)
            return Result.Failure<InstagramPublishResponse>(Error.Conflict("instagram.key_unavailable", "No active Instagram system API key is available."));
        var graph = new Graph(clients.CreateClient("InstagramGraph"), settings, lease.ApiKey, logger ?? NullLogger<InstagramPublishingService>.Instance);

        string containerId;
        if (media.Count == 1)
        {
            // One photo is an image post; one video is published as a Reel, the only video post the API makes.
            var single = media[0];
            var created = await graph.CreateContainerAsync(single.IsVideo
                ? new() { ["media_type"] = "REELS", ["video_url"] = single.Url, ["caption"] = caption ?? string.Empty }
                : new() { ["image_url"] = single.Url, ["caption"] = caption ?? string.Empty },
                single.IsVideo ? "the video" : "the photo", cancellationToken);
            if (created.IsFailure) return Result.Failure<InstagramPublishResponse>(created.Error);
            containerId = created.Value;
            if (single.IsVideo && await graph.WaitUntilFinishedAsync(containerId, cancellationToken) is { } reelNotReady)
                return Result.Failure<InstagramPublishResponse>(reelNotReady);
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
                if (child.IsFailure) return Result.Failure<InstagramPublishResponse>(child.Error);
                children.Add(child.Value);
            }
            // A video is downloaded and processed by Meta before the carousel can hold it.
            foreach (var (item, id) in media.Zip(children))
                if (item.IsVideo && await graph.WaitUntilFinishedAsync(id, cancellationToken) is { } videoNotReady)
                    return Result.Failure<InstagramPublishResponse>(videoNotReady);

            var carousel = await graph.CreateContainerAsync(new()
            {
                ["media_type"] = "CAROUSEL",
                ["children"] = string.Join(',', children),
                ["caption"] = caption ?? string.Empty,
            }, "the carousel", cancellationToken);
            if (carousel.IsFailure) return Result.Failure<InstagramPublishResponse>(carousel.Error);
            containerId = carousel.Value;
            if (await graph.WaitUntilFinishedAsync(containerId, cancellationToken) is { } carouselNotReady)
                return Result.Failure<InstagramPublishResponse>(carouselNotReady);
        }

        using var publish = await graph.PostAsync("media_publish", new() { ["creation_id"] = containerId }, cancellationToken);
        var published = await graph.ReadAsync(publish, "media_publish", cancellationToken);
        if (!publish.IsSuccessStatusCode || string.IsNullOrWhiteSpace(published?.Id))
            return Result.Failure<InstagramPublishResponse>(Error.Failure("instagram.publish_failed", "Instagram media could not be published: " + ErrorText(published)));

        // media_publish answers with the id only: the link to the post is read afterwards, and missing it fails nothing.
        var permalink = published.Permalink ?? await graph.PermalinkAsync(published.Id, cancellationToken);
        return Result.Success(new InstagramPublishResponse(published.Id, permalink));
    }

    /// <summary>
    /// What Meta said went wrong. Its <c>message</c> alone is often "An unknown error occurred"; the user message, the
    /// code and subcode (e.g. 9004 / 2207052: the media could not be fetched from the URL) and the trace id say what and where.
    /// </summary>
    internal static string ErrorText(GraphResponse? response)
    {
        if (response?.Error is not { } error) return "Meta returned an unknown error.";
        var text = string.Join(" ", new[] { error.UserTitle, error.UserMessage ?? error.Message }.Where(part => !string.IsNullOrWhiteSpace(part)));
        if (string.IsNullOrWhiteSpace(text)) text = "Meta returned an unknown error.";
        var details = new List<string>();
        if (error.Code is { } code) details.Add($"code {code}");
        if (error.Subcode is { } subcode) details.Add($"subcode {subcode}");
        if (!string.IsNullOrWhiteSpace(error.TraceId)) details.Add($"fbtrace {error.TraceId}");
        return details.Count == 0 ? text : $"{text} ({string.Join(", ", details)})";
    }

    private sealed class Graph(HttpClient client, InstagramOptions settings, string token, ILogger logger)
    {
        public Task<HttpResponseMessage> PostAsync(string edge, Dictionary<string, string> form, CancellationToken cancellationToken)
        {
            form["access_token"] = token;
            return client.PostAsync($"{settings.AccountId}/{edge}", new FormUrlEncodedContent(form), cancellationToken);
        }

        /// <summary>Reads Meta's answer; a refused request is logged as Meta wrote it, without the request (it holds the token).</summary>
        public async Task<GraphResponse?> ReadAsync(HttpResponseMessage response, string what, CancellationToken cancellationToken)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
                logger.LogWarning("Instagram Graph refused {What}: HTTP {Status} {Body}", what, (int)response.StatusCode, body);
            try { return string.IsNullOrWhiteSpace(body) ? null : System.Text.Json.JsonSerializer.Deserialize<GraphResponse>(body); }
            catch (System.Text.Json.JsonException) { return null; }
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

        /// <summary>Waits until Meta has processed the container; null once it can be published, otherwise why it cannot.</summary>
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
