using APCS.Common.Models;

namespace APCS.Application.Features.Shops;

public sealed record InstagramPublishResponse(string MediaId, string? Permalink);

/// <summary>One photo or video of an Instagram post, at a URL Meta can download.</summary>
public sealed record InstagramMedia(string Url, bool IsVideo = false);

public interface IInstagramPublishingService
{
    /// <summary>Most items one Instagram carousel post can hold.</summary>
    const int MaxCarouselItems = 10;

    /// <summary>
    /// Whether this server knows the Instagram account to publish to. Servers sharing a database each pick up unfinished
    /// publish steps, so one without it leaves Push to Instagram to a server that has it (WorkflowPublishService).
    /// </summary>
    bool IsConfigured { get; }

    Task<Result<InstagramPublishResponse>> PublishImageAsync(string imageUrl, string? caption, CancellationToken cancellationToken = default);

    /// <summary>
    /// Publishes one post: a single photo, a single video (as a Reel), or a carousel of up to
    /// <see cref="MaxCarouselItems"/> photos and videos, in the order given.
    /// </summary>
    Task<Result<InstagramPublishResponse>> PublishAsync(IReadOnlyList<InstagramMedia> media, string? caption, CancellationToken cancellationToken = default);
}
