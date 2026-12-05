using APCS.Common.Models;

namespace APCS.Application.Features.Shops;

public sealed record InstagramPublishResponse(string MediaId, string? Permalink);

/// <summary>One photo or video of an Instagram post, at a URL Meta can download.</summary>
public sealed record InstagramMedia(string Url, bool IsVideo = false);

public interface IInstagramPublishingService
{
    /// <summary>Most items one Instagram carousel post can hold.</summary>
    const int MaxCarouselItems = 10;

    Task<Result<InstagramPublishResponse>> PublishImageAsync(
        Guid userId,
        string imageUrl,
        string? caption,
        CancellationToken cancellationToken = default);

    /// <summary>Publishes a photo, Reel, or carousel for the seller's connected Instagram account.</summary>
    Task<Result<InstagramPublishResponse>> PublishAsync(
        Guid userId,
        IReadOnlyList<InstagramMedia> media,
        string? caption,
        CancellationToken cancellationToken = default);
}
