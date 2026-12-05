using APCS.Common.Models;

namespace APCS.Application.Abstractions.Instagram;

/// <summary>Reads the Instagram account represented by a user OAuth/access token.</summary>
public interface IInstagramAccountClient
{
    Task<Result<InstagramAccountInfo>> ResolveAsync(
        string accessToken,
        string? expectedInstagramAccountId,
        CancellationToken cancellationToken = default);
}

public sealed record InstagramAccountInfo(string Id, string? Username);
