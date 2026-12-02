namespace APCS.Application.Abstractions.Moderation;

/// <summary>
/// The platform's own content check (guardrail) for seller text sent to an image or video provider and for the images
/// a provider returns. It never throws for an unavailable check: the verdict says <see cref="ModerationDecision.Unchecked"/>
/// for an output, and lets an input through, as docs/CONTENT_MODERATION.md describes.
/// </summary>
public interface IContentModerationService
{
    /// <summary>
    /// Checks the untrusted text of one request together (one Gemini call at most). Empty fields are ignored, and a
    /// request with no text left is allowed without any check. <paramref name="blocklistOnly"/> skips the Gemini
    /// check; only for text that is checked in full again before it reaches a provider. Seller input that is saved (a
    /// product added, edited or imported from a file) is always checked in full.
    /// </summary>
    Task<ModerationVerdict> CheckTextAsync(
        IReadOnlyList<ModerationText> texts,
        ModerationContext context,
        CancellationToken cancellationToken = default,
        bool blocklistOnly = false);

    /// <summary>
    /// Whether <see cref="CheckImageAsync"/> would really look at an image now: false while the Gemini check is switched
    /// off or has no key, so a caller need not fetch an image only to have it waved through.
    /// </summary>
    Task<bool> ChecksImagesAsync(CancellationToken cancellationToken = default);

    /// <summary>Checks one image a provider returned.</summary>
    Task<ModerationVerdict> CheckImageAsync(
        byte[] imageBytes,
        string mimeType,
        ModerationContext context,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The decision last recorded for an output image, or null when it was never checked (an image made before the
    /// guardrail, or while it was disabled).
    /// </summary>
    Task<ModerationDecision?> GetLatestOutputDecisionAsync(
        string subjectType,
        Guid subjectId,
        CancellationToken cancellationToken = default);
}
