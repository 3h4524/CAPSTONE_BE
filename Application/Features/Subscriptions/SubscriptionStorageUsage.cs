using APCS.Application.Abstractions.Persistence;
using APCS.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace APCS.Application.Features.Subscriptions;

public interface ISubscriptionStorageUsage
{
    Task<StorageUsageMeasurement> GetAsync(Guid userId, CancellationToken ct = default);
}

public sealed class SubscriptionStorageUsage(
    IRepository<DesignImage> designs,
    IRepository<MockupImage> mockups,
    IRepository<PromoVideo> videos,
    IRepository<ExportPackage> exports,
    TimeProvider time) : ISubscriptionStorageUsage
{
    public async Task<StorageUsageMeasurement> GetAsync(Guid userId, CancellationToken ct = default)
    {
        const decimal bytesPerStoredMegabyte = 1024m * 1024m;
        var now = time.GetUtcNow().UtcDateTime;
        var images = await MeasureAsync(designs.Query()
            .Where(x => x.Product.UserId == userId && x.DeletedAt == null && x.StorageKey != "")
            .Select(x => (decimal?)x.FileSizeMb * bytesPerStoredMegabyte), ct);
        var mockupFiles = await MeasureAsync(mockups.Query()
            .Where(x => x.Product.UserId == userId && x.DeletedAt == null && x.StorageVersion != null && x.StorageKey != "")
            .Select(x => (decimal?)x.StorageBytes), ct);
        var videoFiles = await MeasureAsync(videos.Query()
            .Where(x => x.Product.UserId == userId && x.DeletedAt == null && x.StorageKey != null && x.StorageKey != "")
            .Select(x => x.FileSizeMb * bytesPerStoredMegabyte), ct);
        var zipFiles = await MeasureAsync(exports.Query()
            .Where(x => x.UserId == userId && x.Status == "ready" && x.ExpiresAt > now && x.StorageKey != null && x.StorageKey != "")
            .Select(x => x.FileSizeMb * bytesPerStoredMegabyte), ct);
        return new StorageUsageMeasurement(images.TrackedBytes + mockupFiles.TrackedBytes + videoFiles.TrackedBytes + zipFiles.TrackedBytes,
            images.UnmeasuredFiles + mockupFiles.UnmeasuredFiles + videoFiles.UnmeasuredFiles + zipFiles.UnmeasuredFiles);
    }

    private static async Task<StorageUsageMeasurement> MeasureAsync(IQueryable<decimal?> bytes, CancellationToken ct) =>
        await bytes.GroupBy(_ => 1).Select(group => new StorageUsageMeasurement(
            group.Sum(size => size > 0 ? size : 0) ?? 0,
            group.Count(size => size == null || size <= 0)))
            .SingleOrDefaultAsync(ct) ?? new StorageUsageMeasurement(0, 0);
}

/// <summary>Measured bytes in saved primary files and the number of files without a known size.</summary>
public sealed record StorageUsageMeasurement(decimal TrackedBytes, int UnmeasuredFiles);
