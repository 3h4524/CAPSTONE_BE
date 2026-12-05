using APCS.Common.Models;

namespace APCS.Application.Features.Shops;

public sealed record InstagramPublishResponse(string MediaId, string? Permalink);

public interface IInstagramPublishingService
{
    Task<Result<InstagramPublishResponse>> PublishImageAsync(
        Guid userId,
        string imageUrl,
        string? caption,
        CancellationToken cancellationToken = default);
}
