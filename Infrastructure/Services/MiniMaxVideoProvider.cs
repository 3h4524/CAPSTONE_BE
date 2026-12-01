using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using APCS.Application.Abstractions.AI;
using APCS.Application.Features.Workflows;
using Microsoft.Extensions.Logging;

namespace APCS.Infrastructure.Services;

/// <summary>MiniMax H3 image-to-video adapter for newly planned AI video scenes.</summary>
public sealed class MiniMaxVideoProvider(IHttpClientFactory clients, ILogger<MiniMaxVideoProvider> logger, bool lite = false)
    : IAiVideoGenerationStrategy
{
    private const string BaseUrl = "https://api.minimax.io";
    private const int MaxClipBytes = 100_000_000;
    private static readonly Regex TaskId = new("^[A-Za-z0-9_-]{1,128}$", RegexOptions.CultureInvariant);

    public string ProviderKey => AiVideoModel.ProviderKey;
    public string ModelKey => lite ? AiVideoModel.LiteModelKey : AiVideoModel.ModelKey;
    public string ModelName => lite ? AiVideoModel.LiteModelName : AiVideoModel.ModelName;

    public Task<string> StartAsync(string apiKey, string sourceImageUrl, string prompt, string aspectRatio,
        int durationSeconds, bool people, CancellationToken ct) =>
        StartAsync(apiKey, sourceImageUrl, prompt, aspectRatio, durationSeconds, people, null, ct);

    public Task<string> StartAsync(string apiKey, string sourceImageUrl, string prompt, string aspectRatio,
        int durationSeconds, bool people, Region? sourceCrop, CancellationToken ct) =>
        StartAsync(apiKey, sourceImageUrl, prompt, aspectRatio, durationSeconds, people, sourceCrop, null, ct);

    /// <param name="callbackUrl">
    /// MiniMax first sends it a <c>challenge</c> to echo back within three seconds, then posts the task's state each time it
    /// changes, in the shape of the task query. Null asks for no calls: the task is then followed by asking about it only.
    /// </param>
    public Task<string> StartAsync(string apiKey, string sourceImageUrl, string prompt, string aspectRatio,
        int durationSeconds, bool people, Region? sourceCrop, string? callbackUrl, CancellationToken ct) =>
        StartAsync(apiKey, sourceImageUrl, prompt, aspectRatio, durationSeconds, people, sourceCrop, callbackUrl, false, ct);

    /// <param name="referenceImage">
    /// Sends the whole approved image as a <c>reference_image</c> (reference-to-video) instead of the cropped
    /// <c>first_frame</c>. MiniMax refuses the two together, and Lite needs a concrete ratio for it.
    /// </param>
    public Task<string> StartAsync(string apiKey, string sourceImageUrl, string prompt, string aspectRatio,
        int durationSeconds, bool people, Region? sourceCrop, string? callbackUrl, bool referenceImage, CancellationToken ct) =>
        StartAsync(apiKey, sourceImageUrl, prompt, aspectRatio, durationSeconds, people, sourceCrop, callbackUrl, referenceImage, null, ct);

    /// <param name="backgroundImageUrl">
    /// The location's public Cloudinary image, sent after the product as a second <c>reference_image</c> ("reference image
    /// 2" in the prompt). MiniMax fetches it itself; only a reference shot can have one.
    /// </param>
    public async Task<string> StartAsync(string apiKey, string sourceImageUrl, string prompt, string aspectRatio,
        int durationSeconds, bool people, Region? sourceCrop, string? callbackUrl, bool referenceImage,
        string? backgroundImageUrl, CancellationToken ct)
    {
        byte[] firstFrame;
        try
        {
            ValidateSettings(prompt, aspectRatio, durationSeconds);
            if (backgroundImageUrl is not null && (!referenceImage || !IsBackgroundImageUrl(backgroundImageUrl)))
                throw new AiVideoNotSubmittedException("The background image must be a public Cloudinary image sent with a reference image.");
            var preparer = new MiniMaxFirstFramePreparer(clients);
            firstFrame = referenceImage
                ? await preparer.PrepareReferenceAsync(sourceImageUrl, ct)
                : await preparer.PrepareAsync(sourceImageUrl, aspectRatio, sourceCrop, ct);
        }
        catch (Exception ex) when (ex is not AiVideoNotSubmittedException)
        {
            var message = ex is OperationCanceledException && ct.IsCancellationRequested
                ? "Stopped before the request was sent."
                : ex is TaskCanceledException
                    ? "Timed out reading the approved source image."
                    : $"Could not prepare the approved source image: {ex.Message}";
            throw new AiVideoNotSubmittedException(message, ex);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + "/v2/video_generation");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        var content = new List<object>
        {
            new { type = "text", text = prompt },
            new
            {
                type = "image_url",
                image_url = new { url = "data:image/png;base64," + Convert.ToBase64String(firstFrame) },
                role = referenceImage ? AiShotImageRoles.Reference : "first_frame"
            }
        };
        // The reference images are numbered in the order they are sent: the product is 1, the location 2.
        if (backgroundImageUrl is not null)
            content.Add(new { type = "image_url", image_url = new { url = backgroundImageUrl }, role = AiShotImageRoles.Reference });
        var payload = new Dictionary<string, object>
        {
            ["model"] = ModelName,
            ["content"] = content,
            ["resolution"] = AiVideoModel.Resolution,
            ["duration"] = durationSeconds,
            // H3 derives image-to-video ratio from the prepared first frame, which is already cut to `aspectRatio`;
            // Lite cannot derive it and is told. A reference image is not cut to the video, so its ratio is always told.
            ["ratio"] = lite || referenceImage ? aspectRatio : "adaptive"
        };
        if (!string.IsNullOrWhiteSpace(callbackUrl)) payload["callback_url"] = callbackUrl;
        request.Content = JsonContent.Create(payload);

        HttpResponseMessage sent;
        try
        {
            sent = await clients.CreateClient("MiniMax").SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError is HttpRequestError.NameResolutionError
            or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError)
        {
            throw new AiVideoNotSubmittedException($"Could not reach MiniMax: {ex.Message}", ex);
        }

        using var response = sent;
        if (!response.IsSuccessStatusCode) throw await RefusedAsync(response, "start", ct);

        string? taskId;
        try
        {
            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            taskId = GetString(body.RootElement, "task_id");
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or IOException)
        {
            throw new AiVideoSubmissionUnknownException("MiniMax accepted the request, but its answer could not be read.", ex);
        }

        if (string.IsNullOrWhiteSpace(taskId) || !TaskId.IsMatch(taskId) || taskId.Contains("..", StringComparison.Ordinal))
        {
            logger.LogWarning("MiniMax accepted the request but returned an unexpected task id: {TaskId}", taskId);
            throw new AiVideoSubmissionUnknownException("MiniMax accepted the request, but did not return a task id that can be followed.");
        }

        return taskId;
    }

    public async Task<VeoOperationResult> PollAsync(string apiKey, string operationName, CancellationToken ct)
    {
        if (!TaskId.IsMatch(operationName) || operationName.Contains("..", StringComparison.Ordinal))
            throw new ArgumentException("Invalid MiniMax task id.", nameof(operationName));

        using var request = new HttpRequestMessage(HttpMethod.Get,
            BaseUrl + "/v2/query/video_generation/" + Uri.EscapeDataString(operationName));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using var response = await clients.CreateClient("MiniMax")
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode) throw await RefusedAsync(response, "poll", ct);

        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (body.RootElement.ValueKind != JsonValueKind.Object ||
            !body.RootElement.TryGetProperty("task", out var task) || task.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("MiniMax returned an invalid task response.");
        if (!string.Equals(GetString(task, "id"), operationName, StringComparison.Ordinal) ||
            !string.Equals(GetString(task, "model"), ModelName, StringComparison.Ordinal))
            throw new InvalidOperationException("MiniMax returned a different task or model than requested.");

        var status = GetString(task, "status")?.ToLowerInvariant();
        if (status is "queued" or "running") return new(false, null, null);
        if (status == "succeeded")
        {
            if (!task.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Object ||
                string.IsNullOrWhiteSpace(GetString(content, "url")))
                throw new InvalidOperationException("MiniMax completed the task without a video URL.");
            return new(true, GetString(content, "url"), null);
        }
        if (status is "failed" or "cancelled")
        {
            string? failure = status == "cancelled" ? "MiniMax cancelled the video task." : "MiniMax could not generate the video.";
            if (task.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                var code = GetString(error, "code");
                var detail = Shorten(GetString(error, "message"));
                if (!string.IsNullOrWhiteSpace(detail)) failure = string.IsNullOrWhiteSpace(code) ? detail : $"{detail} ({code})";
                if (IsContentRefusal(code, detail)) failure = ContentPolicyFailure + (detail is null ? "." : $": {failure}");
            }
            return new(true, null, failure);
        }

        throw new InvalidOperationException("MiniMax returned an unknown task status.");
    }

    public async Task<byte[]> DownloadAsync(string apiKey, string videoUri, CancellationToken ct)
    {
        if (!Uri.TryCreate(videoUri, UriKind.Absolute, out var uri))
            throw new InvalidOperationException("Untrusted MiniMax video URL.");

        for (var redirect = 0; redirect < 4; redirect++)
        {
            EnsureTrustedVideoUri(uri);
            // The output URL is temporary and self-authorizing. Never send the seller's API key to a CDN.
            using var response = await clients.CreateClient("MiniMax")
                .SendAsync(new HttpRequestMessage(HttpMethod.Get, uri), HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is HttpStatusCode.Moved or HttpStatusCode.Redirect or HttpStatusCode.RedirectMethod
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                var next = response.Headers.Location ?? throw new InvalidOperationException("MiniMax returned an invalid video redirect.");
                uri = next.IsAbsoluteUri ? next : new Uri(uri, next);
                continue;
            }
            if (!response.IsSuccessStatusCode) throw await RefusedAsync(response, "download", ct);

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            var bytes = await ReadLimitedAsync(stream, MaxClipBytes, "MiniMax clip exceeds 100 MB.", ct);
            if (bytes.Length < 1024 || !bytes.AsSpan(4, 4).SequenceEqual("ftyp"u8))
                throw new InvalidOperationException("MiniMax returned an invalid MP4 clip.");
            return bytes;
        }

        throw new InvalidOperationException("Too many MiniMax download redirects.");
    }

    private async Task<AiVideoProviderException> RefusedAsync(HttpResponseMessage response, string step, CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        logger.LogWarning("MiniMax refused the {Step} request with status {Status}: {Body}", step,
            (int)response.StatusCode, body.Length > 2000 ? body[..2000] : body);
        string? detail = null;
        try
        {
            using var parsed = JsonDocument.Parse(body);
            if (parsed.RootElement.ValueKind == JsonValueKind.Object &&
                parsed.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
                detail = Shorten(GetString(error, "message"));
        }
        catch (JsonException) { /* Some provider/CDN refusals have a non-JSON body. */ }
        if (IsContentRefusal(null, detail ?? body)) detail = ContentPolicyFailure + (detail is null ? "." : $": {detail}");
        return new AiVideoProviderException((int)response.StatusCode, detail);
    }

    /// <summary>The start of the failure text of a clip MiniMax refused for its content, so it reads apart from a fault.</summary>
    public const string ContentPolicyFailure = "MiniMax blocked this clip under its content policy";

    // MiniMax refuses sensitive input or output with codes 1026 and 1027, and says "sensitive" in the message.
    internal static bool IsContentRefusal(string? code, string? message) =>
        code is "1026" or "1027" ||
        (message is not null && (message.Contains("sensitive", StringComparison.OrdinalIgnoreCase) ||
                                 message.Contains("content policy", StringComparison.OrdinalIgnoreCase)));

    private static void ValidateSettings(string prompt, string aspectRatio, int durationSeconds)
    {
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > 7000)
            throw new ArgumentException("MiniMax prompt must contain 1 to 7000 characters.", nameof(prompt));
        if (durationSeconds is < 4 or > 15 || !VideoOutputFormats.SupportsAiAspect(aspectRatio))
            throw new ArgumentException("Unsupported MiniMax video settings.");
    }

    private static bool IsBackgroundImageUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        string.Equals(uri.Host, "res.cloudinary.com", StringComparison.OrdinalIgnoreCase);

    private static void EnsureTrustedVideoUri(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttps || !IsTrustedHost(uri.Host))
            throw new InvalidOperationException("Untrusted MiniMax video URL.");
    }

    private static bool IsTrustedHost(string host) =>
        IsDomainOrSubdomain(host, "minimax.io") ||
        IsDomainOrSubdomain(host, "minimax.chat") ||
        IsDomainOrSubdomain(host, "hailuoai.com");

    private static bool IsDomainOrSubdomain(string host, string domain) =>
        string.Equals(host, domain, StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);

    private static string? GetString(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() : null;

    private static string? Shorten(string? text)
    {
        var line = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length == 0 ? null : line.Length > 400 ? line[..400] + "…" : line;
    }

    private static async Task<byte[]> ReadLimitedAsync(Stream stream, int limit, string message, CancellationToken ct)
    {
        await using var memory = new MemoryStream();
        var buffer = new byte[81920];
        int count;
        while ((count = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (memory.Length + count > limit) throw new InvalidOperationException(message);
            await memory.WriteAsync(buffer.AsMemory(0, count), ct);
        }
        return memory.ToArray();
    }
}
