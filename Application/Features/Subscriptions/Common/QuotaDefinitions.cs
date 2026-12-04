using APCS.Application.Features.Subscriptions.Dtos.Response;
using APCS.Domain.Entities;

namespace APCS.Application.Features.Subscriptions.Common;

/// <summary>
/// Builds the usage cards on the Subscription Page from the current period's usage.
/// </summary>
/// <remarks>
/// Plans differ by feature and have no monthly quotas, so each card reports what was used with a
/// limit of 0, which the client shows as "no limit". Data-driven so a new usage figure is a single
/// entry, not a new code path.
/// </remarks>
public static class QuotaDefinitions
{
    private sealed record Definition(
        string Code,
        string Label,
        string Unit,
        Func<UsageStatistic?, decimal> Used);

    private static readonly IReadOnlyList<Definition> Definitions =
    [
        new Definition(
            "image_generation",
            "Image generation",
            "images",
            usage => usage?.ImagesGenerated ?? 0)
    ];

    /// <summary>
    /// Builds one <see cref="UsageQuotaDto"/> per definition for the (possibly uninitialized)
    /// current-period usage.
    /// </summary>
    public static IReadOnlyList<UsageQuotaDto> Build(UsageStatistic? usage) =>
        Build(usage, null, 0m);

    /// <summary>
    /// Builds usage quota cards including tracked storage against the plan's storage allowance when measured.
    /// </summary>
    public static IReadOnlyList<UsageQuotaDto> Build(
        UsageStatistic? usage,
        StorageUsageMeasurement? storage,
        decimal storageQuotaGb)
    {
        var items = Definitions
            .Select(definition => new UsageQuotaDto(
                definition.Code,
                definition.Label,
                definition.Used(usage),
                0m,
                definition.Unit,
                0m,
                false))
            .ToList();

        if (storage is not null)
        {
            const decimal bytesPerGigabyte = 1024m * 1024m * 1024m;
            var usedGb = Math.Round(storage.TrackedBytes / bytesPerGigabyte, 2, MidpointRounding.AwayFromZero);
            var limitGb = storageQuotaGb > 0 ? storageQuotaGb : 0m;
            var percentUsed = limitGb > 0
                ? Math.Clamp(Math.Round(usedGb / limitGb * 100m, 1, MidpointRounding.AwayFromZero), 0m, 100m)
                : 0m;
            items.Add(new UsageQuotaDto(
                "storage",
                "Storage",
                usedGb,
                limitGb,
                "GB",
                percentUsed,
                limitGb > 0 && usedGb >= limitGb));
        }

        return items;
    }
}
