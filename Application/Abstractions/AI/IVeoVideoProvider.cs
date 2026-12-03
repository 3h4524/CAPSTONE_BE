using APCS.Application.Features.Workflows;

namespace APCS.Application.Abstractions.AI;

/// <summary>
/// The provider answered with an HTTP error. It created no operation, so nothing is being generated or billed.
/// </summary>
public class AiVideoProviderException(int statusCode, string? detail = null) : Exception($"AI video provider request failed with status {statusCode}.")
{
    public int StatusCode { get; } = statusCode;

    /// <summary>Provider-specific details, when returned.</summary>
    public string? Detail { get; } = detail;
}

public sealed class VeoProviderException(int statusCode, string? detail = null) : AiVideoProviderException(statusCode, detail);

/// <summary>The request failed before anything was sent to the provider, so nothing can have been generated or billed.</summary>
public sealed class AiVideoNotSubmittedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The provider accepted the request, but its answer could not be used: a clip may be generated and billed
/// that cannot be followed, so the request must not be sent again without the seller deciding.
/// </summary>
public sealed class AiVideoSubmissionUnknownException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Only the backend handles seller credentials and provider video URLs.</summary>
public interface IVeoVideoProvider
{
    Task<string> StartAsync(string apiKey, string sourceImageUrl, string prompt, string aspectRatio,
        int durationSeconds, bool people, CancellationToken ct);
    Task<string> StartAsync(string apiKey, string sourceImageUrl, string prompt, string aspectRatio,
        int durationSeconds, bool people, Region? sourceCrop, CancellationToken ct) =>
        StartAsync(apiKey, sourceImageUrl, prompt, aspectRatio, durationSeconds, people, ct);
    /// <param name="callbackUrl">Where the provider calls back when the operation changes state. A provider that cannot call
    /// back ignores it, and the operation is then followed by asking about it only.</param>
    Task<string> StartAsync(string apiKey, string sourceImageUrl, string prompt, string aspectRatio,
        int durationSeconds, bool people, Region? sourceCrop, string? callbackUrl, CancellationToken ct) =>
        StartAsync(apiKey, sourceImageUrl, prompt, aspectRatio, durationSeconds, people, sourceCrop, ct);
    /// <param name="referenceImage">
    /// Sends the approved image as a reference to the product rather than as the opening frame; no crop is applied. A
    /// provider that cannot make a video from a reference refuses it before any request.
    /// </param>
    Task<string> StartAsync(string apiKey, string sourceImageUrl, string prompt, string aspectRatio,
        int durationSeconds, bool people, Region? sourceCrop, string? callbackUrl, bool referenceImage, CancellationToken ct) =>
        referenceImage
            ? throw new AiVideoNotSubmittedException("This AI video model cannot make a video from a reference image.")
            : StartAsync(apiKey, sourceImageUrl, prompt, aspectRatio, durationSeconds, people, sourceCrop, callbackUrl, ct);
    /// <param name="backgroundImageUrl">
    /// A public image of the location the product is filmed in, sent after the product as reference image 2; null sends
    /// none. A provider that cannot take it refuses it before any request.
    /// </param>
    Task<string> StartAsync(string apiKey, string sourceImageUrl, string prompt, string aspectRatio,
        int durationSeconds, bool people, Region? sourceCrop, string? callbackUrl, bool referenceImage,
        string? backgroundImageUrl, CancellationToken ct) =>
        backgroundImageUrl is null
            ? StartAsync(apiKey, sourceImageUrl, prompt, aspectRatio, durationSeconds, people, sourceCrop, callbackUrl, referenceImage, ct)
            : throw new AiVideoNotSubmittedException("This AI video model cannot film the product in a chosen background.");
    Task<VeoOperationResult> PollAsync(string apiKey, string operationName, CancellationToken ct);
    Task<byte[]> DownloadAsync(string apiKey, string videoUri, CancellationToken ct);
}

/// <summary>A provider strategy that owns one provider/model combination.</summary>
public interface IAiVideoGenerationStrategy : IVeoVideoProvider
{
    string ProviderKey { get; }
    string ModelKey { get; }
    string ModelName { get; }
}

/// <summary>Resolves the provider strategy captured in a scene's immutable generation plan.</summary>
public interface IAiVideoGenerationStrategyFactory
{
    IAiVideoGenerationStrategy Resolve(string providerKey, string modelKey);
}

/// <param name="Done">Whether the provider has finished the operation.</param>
/// <param name="VideoUri">Where the clip can be downloaded, when one was made.</param>
/// <param name="Failure">Why a finished operation has no clip, in the provider's words where available.</param>
/// <param name="NotCharged">The provider explicitly stated that the attempt without a clip was not billed.</param>
public sealed record VeoOperationResult(bool Done, string? VideoUri, string? Failure, bool NotCharged = false);
