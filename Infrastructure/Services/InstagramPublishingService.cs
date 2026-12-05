using System.Diagnostics;
using System.Net;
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
            if (created.Result.IsFailure)
                return await FailureAsync(created.Result.Error, created.MetaError, userId, accountId, cancellationToken);

            containerId = created.Result.Value;
            if (single.IsVideo && await graph.WaitUntilFinishedAsync(containerId, cancellationToken) is { } reelNotReady)
                return await FailureAsync(reelNotReady, graph.LastError, userId, accountId, cancellationToken);
        }
        else
        {
            var children = await graph.CreateCarouselChildrenAsync(media, cancellationToken);
            if (children.Result.IsFailure)
                return await FailureAsync(children.Result.Error, children.MetaError, userId, accountId, cancellationToken);

            foreach (var (item, id) in media.Zip(children.Result.Value))
                if (item.IsVideo && await graph.WaitUntilFinishedAsync(id, cancellationToken) is { } videoNotReady)
                    return await FailureAsync(videoNotReady, graph.LastError, userId, accountId, cancellationToken);

            var carousel = await graph.CreateContainerAsync(new()
            {
                ["media_type"] = "CAROUSEL",
                ["children"] = string.Join(',', children.Result.Value),
                ["caption"] = caption ?? string.Empty,
            }, "the carousel", cancellationToken);
            if (carousel.Result.IsFailure)
                return await FailureAsync(carousel.Result.Error, carousel.MetaError, userId, accountId, cancellationToken);

            containerId = carousel.Result.Value;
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

        public async Task<HttpResponseMessage> PostAsync(string edge, Dictionary<string, string> form, CancellationToken cancellationToken)
        {
            return await SendWithRetryAsync(() =>
            {
                var request = new Dictionary<string, string>(form) { ["access_token"] = token };
                return client.PostAsync($"{accountId}/{edge}", new FormUrlEncodedContent(request), cancellationToken);
            }, cancellationToken);
        }

        public async Task<(Result<IReadOnlyList<string>> Result, GraphResponse? MetaError)> CreateCarouselChildrenAsync(
            IReadOnlyList<InstagramMedia> media, CancellationToken cancellationToken)
        {
            using var gate = new SemaphoreSlim(Math.Clamp(settings.MaxConcurrentContainerCreations, 1, media.Count));
            var tasks = media.Select((item, index) => CreateChildAsync(item, index, media.Count, gate, cancellationToken)).ToArray();
            var results = await Task.WhenAll(tasks);
            var failure = results.FirstOrDefault(result => result.Result is { IsFailure: true });
            return failure.Result is not null
                ? (Result.Failure<IReadOnlyList<string>>(failure.Result.Error), failure.MetaError)
                : (Result.Success<IReadOnlyList<string>>(results.Select(result => result.Result.Value).ToArray()), null);
        }

        private async Task<(Result<string> Result, GraphResponse? MetaError)> CreateChildAsync(
            InstagramMedia item, int index, int total, SemaphoreSlim gate, CancellationToken cancellationToken)
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                var result = await CreateContainerAsync(item.IsVideo
                    ? new() { ["media_type"] = "VIDEO", ["video_url"] = item.Url, ["is_carousel_item"] = "true" }
                    : new() { ["image_url"] = item.Url, ["is_carousel_item"] = "true" },
                    $"item {index + 1} of {total} ({(item.IsVideo ? "video" : "photo")})", cancellationToken);
                return (result.Result, result.MetaError);
            }
            finally
            {
                gate.Release();
            }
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

        public async Task<(Result<string> Result, GraphResponse? MetaError)> CreateContainerAsync(
            Dictionary<string, string> form, string what, CancellationToken cancellationToken)
        {
            using var response = await PostAsync("media", form, cancellationToken);
            var created = await ReadAsync(response, what, cancellationToken);
            return response.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(created?.Id)
                ? (Result.Success(created.Id), created)
                : (Result.Failure<string>(Error.Failure("instagram.container_failed",
                    $"Instagram media container could not be created for {what}: {ErrorText(created)}")), created);
        }

        public async Task<Error?> WaitUntilFinishedAsync(string containerId, CancellationToken cancellationToken)
        {
            var waited = Stopwatch.StartNew();
            var pollAttempt = 0;
            while (true)
            {
                using var response = await SendWithRetryAsync(() => client.GetAsync(
                    $"{containerId}?fields=status_code,status&access_token={Uri.EscapeDataString(token)}", cancellationToken), cancellationToken);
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
                {
                    var poll = Math.Max(1, settings.StatusPollSeconds) * Math.Pow(2, Math.Min(4, pollAttempt++));
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(poll, 30)), cancellationToken);
                }
            }
        }

        private async Task<HttpResponseMessage> SendWithRetryAsync(
            Func<Task<HttpResponseMessage>> send, CancellationToken cancellationToken)
        {
            var attempts = Math.Clamp(settings.MaxRetryAttempts, 1, 5);
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    var response = await send();
                    if (attempt >= attempts || !IsTransient(response.StatusCode)) return response;
                    response.Dispose();
                }
                catch (HttpRequestException) when (attempt < attempts)
                {
                }

                var delay = Math.Max(0, settings.RetryBaseDelaySeconds) * Math.Pow(2, attempt - 1);
                if (delay > 0) await Task.Delay(TimeSpan.FromSeconds(Math.Min(delay, 30)), cancellationToken);
            }
        }

        private static bool IsTransient(HttpStatusCode statusCode) =>
            statusCode == HttpStatusCode.TooManyRequests || (int)statusCode >= 500;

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
