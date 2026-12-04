using APCS.Application.Abstractions.Caching;
using APCS.Application.Abstractions.Commerce;
using APCS.Application.Abstractions.Persistence;
using APCS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace APCS.Application.Features.Shops;

/// <summary>Whether one more listing may go to the seller's Etsy shop now, and if not, from when.</summary>
public sealed record ListingPaceDecision(bool Allowed, DateTime? RetryAtUtc = null, string? Reason = null)
{
    public static readonly ListingPaceDecision Go = new(true);
}

/// <summary>How many listings a shop of a given age gets per hour and per day.</summary>
/// <param name="Stage">The shop's age in the seller's words, for the message.</param>
public sealed record ListingPaceLimit(int PerHour, int PerDay, string Stage);

/// <summary>
/// APCS's own limits, not Etsy's: Etsy publishes none, but reads a young shop that adds many listings at once as a
/// possible fraud or spam account. A shop's pace grows with its age; a shop of unknown age counts as new.
/// </summary>
public static class ListingPaceRules
{
    public static ListingPaceLimit For(DateTimeOffset? openedAt, DateTimeOffset now)
    {
        var age = openedAt is { } opened ? now - opened : TimeSpan.Zero;
        return age < TimeSpan.FromDays(30) ? new ListingPaceLimit(3, 10, "under 30 days old")
            : age < TimeSpan.FromDays(90) ? new ListingPaceLimit(8, 25, "under 90 days old")
            : new ListingPaceLimit(25, 100, "established");
    }
}

/// <summary>Keeps the listings APCS adds to one seller's Etsy shop at a pace a real shop keeps.</summary>
public interface IListingPace
{
    /// <summary>Counts the listings APCS added for the seller in the last day (direct and through Printify).</summary>
    Task<ListingPaceDecision> CheckAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// The same, counting <paramref name="alsoGoing"/> listings on their way to the shop that are not sent yet. When
    /// only those are in the way, the answer is to look again in a minute: they may still not be sent.
    /// </summary>
    Task<ListingPaceDecision> CheckAsync(Guid userId, int alsoGoing, CancellationToken cancellationToken);
}

public sealed class ListingPace(
    ShopService shops,
    IEtsyShopClient etsy,
    ICacheService cache,
    IRepository<EtsyUploadLog> etsyLogs,
    IRepository<PrintifyUploadLog> printifyLogs,
    TimeProvider time,
    ILogger<ListingPace> logger) : IListingPace
{
    private static readonly TimeSpan OpenedLifetime = TimeSpan.FromDays(1);

    internal static string OpenedKey(Guid userId) => $"etsy:shop-opened:v1:{userId}";

    /// <summary>How long a listing kept back only by others on their way waits before asking again.</summary>
    internal static readonly TimeSpan AskAgainAfter = TimeSpan.FromMinutes(1);

    public Task<ListingPaceDecision> CheckAsync(Guid userId, CancellationToken cancellationToken) => CheckAsync(userId, 0, cancellationToken);

    public async Task<ListingPaceDecision> CheckAsync(Guid userId, int alsoGoing, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var limit = ListingPaceRules.For(await OpenedAtAsync(userId, cancellationToken), now);
        var since = now.UtcDateTime.AddDays(-1);

        var direct = await etsyLogs.Query()
            .Where(row => row.EtsyIntegration.UserId == userId && row.EtsyListingId != null && row.AttemptedAt >= since)
            .Select(row => row.AttemptedAt)
            .ToListAsync(cancellationToken);
        // A Printify product counts from when it was sent to Etsy; one only made on Printify adds no listing. Products
        // made in the last month are read: one made earlier and published today is rare enough to leave out.
        var madeSince = since.AddDays(-30);
        var printifyStates = await printifyLogs.Query()
            .Where(row => row.PrintifyIntegration.UserId == userId && row.SyncType == "create" && row.UploadStatus == "success"
                && row.CompletedAt != null && row.CompletedAt >= madeSince && row.ApiResponse != null)
            .Select(row => row.ApiResponse)
            .ToListAsync(cancellationToken);
        var throughPrintify = printifyStates
            .Select(json => PrintifyService.LogState.Read(json).PublishRequestedAt)
            .OfType<DateTime>()
            .Where(at => at >= since)
            .ToList();
        var added = direct.Concat(throughPrintify).Order().ToList();
        var retryAt = RetryAt(added, limit, now.UtcDateTime);
        // Listings on their way count as sent now; a step kept back by them alone asks again soon, as they may fail.
        if (retryAt is null && alsoGoing > 0 && RetryAt([.. added, .. Enumerable.Repeat(now.UtcDateTime, alsoGoing)], limit, now.UtcDateTime) is not null)
            retryAt = now.UtcDateTime + AskAgainAfter;
        return retryAt is not { } at
            ? ListingPaceDecision.Go
            : new ListingPaceDecision(false, at,
                $"Etsy watches shops that add many listings at once. While your shop is {limit.Stage}, APCS adds at most {limit.PerHour} listings an hour " +
                $"and {limit.PerDay} a day; the next one can go at {at:yyyy-MM-dd HH:mm} UTC.");
    }

    /// <summary>When one more listing may go, after <paramref name="added"/> (in time order); null for now.</summary>
    private static DateTime? RetryAt(List<DateTime> added, ListingPaceLimit limit, DateTime now)
    {
        var lastHour = added.Where(at => at >= now.AddHours(-1)).ToList();
        return added.Count >= limit.PerDay ? added[^limit.PerDay].AddDays(1)
            : lastHour.Count >= limit.PerHour ? lastHour[^limit.PerHour].AddHours(1)
            : null;
    }

    /// <summary>When the seller's connected shop opened; null when it is not connected or Etsy cannot say.</summary>
    private async Task<DateTimeOffset?> OpenedAtAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (await cache.GetAsync<ShopOpened>(OpenedKey(userId), cancellationToken) is { } cached)
            return cached.OpenedAtUtc;
        try
        {
            if (await shops.ConnectedAccessAsync(userId, cancellationToken) is not { } access)
                return null;
            var shop = await etsy.GetShopAsync(access.AccessToken, access.Integration.EtsyShopId, cancellationToken);
            await cache.SetAsync(OpenedKey(userId), new ShopOpened(shop.OpenedAtUtc), OpenedLifetime, cancellationToken);
            return shop.OpenedAtUtc;
        }
        catch (Exception exception) when (exception is EtsyApiException or HttpRequestException)
        {
            logger.LogWarning("The opening date of user {UserId}'s Etsy shop could not be read: {Error}.", userId, exception.GetType().Name);
            return null;
        }
    }

    internal sealed record ShopOpened(DateTimeOffset? OpenedAtUtc);
}
