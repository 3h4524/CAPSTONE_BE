using System.Text.Json;
using APCS.Domain.Entities;

namespace APCS.Application.Features.Workflows;

/// <summary>
/// The final video an Export ZIP packages: the file of the approved video as it was rendered, pinned at the storage version it
/// had when the export was planned. It is the same file the seller downloads on its own; the export never renders it again.
/// </summary>
public static class ExportFinalVideo
{
    /// <summary>The saved timeline of this render, used to cut scene files without rebuilding the scenes.</summary>
    public static Storyboard? Timeline(PromoVideo video)
    {
        try
        {
            using var snapshot = JsonDocument.Parse(video.ConfigSnapshot);
            if (!snapshot.RootElement.TryGetProperty("storyboard", out var value)) return null;
            var board = value.Deserialize<Storyboard>(WorkflowJson.Options);
            return board is not null && board.Fingerprint == video.Fingerprint && board.Scenes is { Count: > 0 } ? board : null;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentNullException) { return null; }
    }

    /// <summary>
    /// True when the payload names the video's final file and thumbnail exactly as the video still has them. A video with no file
    /// yet, or rendered again since the export was planned, does not match: the export fails rather than package another version.
    /// </summary>
    public static bool Matches(ExportJobPayload payload, PromoVideo video) =>
        payload.VideoId == video.Id && video.Status == DeferredRender.VideoCompleted &&
        !string.IsNullOrEmpty(payload.VideoStorageKey) && !string.IsNullOrEmpty(payload.VideoStorageVersion) &&
        !string.IsNullOrEmpty(payload.ThumbnailStorageKey) && !string.IsNullOrEmpty(payload.ThumbnailStorageVersion) &&
        video.StorageKey == payload.VideoStorageKey && video.StorageVersion == payload.VideoStorageVersion &&
        video.ThumbnailStorageKey == payload.ThumbnailStorageKey && video.ThumbnailStorageVersion == payload.ThumbnailStorageVersion;
}
