using APCS.Application.Abstractions.Persistence;
using APCS.Application.Features.BatchMockups.Dtos.Response;
using APCS.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace APCS.Application.Features.BatchMockups.Common;

/// <summary>
/// Tells the mock-ups that show a product as it is set up now from the ones left from an earlier setup. A mock-up that was
/// approved stays when its template is changed on Apply mock-up, as a video may be made from it; but what is reviewed,
/// listed and printed next is only what the job makes now.
/// </summary>
public interface ICurrentMockups
{
    /// <summary>
    /// The composites among <paramref name="rows"/> their job does not make any more: of a template taken out, of a mock-up
    /// removed for its design, or of a place of a round product nothing is printed on.
    /// </summary>
    Task<IReadOnlySet<Guid>> OutdatedAsync(IReadOnlyCollection<MockupImage> rows, CancellationToken cancellationToken = default);
}

/// <summary>What follows from knowing them, for the places that read a product's mock-ups.</summary>
public static class CurrentMockupsExtensions
{
    /// <summary>
    /// The rows that others took the place of: newer ones of the same template and color, and those of an earlier setup once
    /// the design has a composite of the present one among <paramref name="rows"/>. Until then they are all there is to show.
    /// </summary>
    public static async Task<IReadOnlySet<Guid>> ReplacedAsync(this ICurrentMockups? current, IReadOnlyCollection<MockupImage> rows,
        CancellationToken cancellationToken)
    {
        var replaced = MockupSources.Superseded(rows).ToHashSet();
        if (current is null)
            return replaced;
        var outdated = await current.OutdatedAsync(rows, cancellationToken);
        if (outdated.Count == 0)
            return replaced;
        var renewed = rows
            .Where(row => row.SourceType == MockupSources.Generated && row.DeletedAt == null && !outdated.Contains(row.Id))
            .Select(row => row.DesignImageId).ToHashSet();
        replaced.UnionWith(rows.Where(row => outdated.Contains(row.Id) && renewed.Contains(row.DesignImageId)).Select(row => row.Id));
        return replaced;
    }

    /// <summary>The rows without the ones <see cref="ReplacedAsync"/> names.</summary>
    public static async Task<IReadOnlyList<MockupImage>> CurrentAsync(this ICurrentMockups? current, IReadOnlyCollection<MockupImage> rows,
        CancellationToken cancellationToken)
    {
        var replaced = await current.ReplacedAsync(rows, cancellationToken);
        return rows.Where(row => !replaced.Contains(row.Id)).ToArray();
    }

    /// <summary>
    /// The rows something is sold from: the newest of each, and none of an earlier setup, whether or not the present one has
    /// any yet. A product is never listed or printed as it is not set up any more.
    /// </summary>
    public static async Task<IReadOnlyList<MockupImage>> SellableAsync(this ICurrentMockups? current, IReadOnlyCollection<MockupImage> rows,
        CancellationToken cancellationToken)
    {
        var left = MockupSources.Superseded(rows).ToHashSet();
        if (current is not null)
            left.UnionWith(await current.OutdatedAsync(rows, cancellationToken));
        return rows.Where(row => !left.Contains(row.Id)).ToArray();
    }
}

/// <inheritdoc cref="ICurrentMockups"/>
public sealed class CurrentMockups(IRepository<BatchJobProduct> jobProducts, IRepository<BatchJob> jobs, IRepository<MockupTemplate> templates) : ICurrentMockups
{
    public async Task<IReadOnlySet<Guid>> OutdatedAsync(IReadOnlyCollection<MockupImage> rows, CancellationToken cancellationToken = default)
    {
        // Only what a job makes can be left by it; an uploaded photo or an AI image is the seller's to keep.
        var made = rows.Where(row => row is { SourceType: MockupSources.Generated, BatchJobProductId: not null, MockupTemplateId: not null, DesignImageId: not null }).ToArray();
        if (made.Length == 0)
            return new HashSet<Guid>();

        var rowIds = made.Select(row => row.BatchJobProductId!.Value).Distinct().ToArray();
        var jobOfRow = (await jobProducts.Query().Where(row => rowIds.Contains(row.Id)).Select(row => new { row.Id, row.BatchJobId }).ToListAsync(cancellationToken))
            .ToDictionary(row => row.Id, row => row.BatchJobId);
        var jobIds = jobOfRow.Values.Distinct().ToArray();
        var setups = (await jobs.Query().Where(job => jobIds.Contains(job.Id)).Select(job => new { job.Id, job.Config }).ToListAsync(cancellationToken))
            .ToDictionary(job => job.Id, job => new Setup(job.Config));
        var templateIds = made.Select(row => row.MockupTemplateId!.Value).Distinct().ToArray();
        var photos = (await templates.Query().Where(template => templateIds.Contains(template.Id))
                .Select(template => new MockupTemplate { Id = template.Id, Kind = template.Kind, PrintAreaConfig = template.PrintAreaConfig })
                .ToListAsync(cancellationToken))
            .ToDictionary(template => template.Id);
        var parts = photos.Values.GroupBy(WrapPlaces.MainIdOf).ToDictionary(group => group.Key, group => WrapLayouts.PartsOf(group));

        return made
            .Where(row => photos.TryGetValue(row.MockupTemplateId!.Value, out var photo) && photo.Kind != MockupRules.ModelKind
                && jobOfRow.TryGetValue(row.BatchJobProductId!.Value, out var jobId) && setups.TryGetValue(jobId, out var setup)
                && !setup.Makes(row, photo, parts[WrapPlaces.MainIdOf(photo)]))
            .Select(row => row.Id)
            .ToHashSet();
    }

    /// <summary>What a job makes, as its settings are now.</summary>
    private sealed class Setup(string config)
    {
        private readonly IReadOnlyList<Guid> selection = MockupRules.ReadSelection(config);
        private readonly IReadOnlyDictionary<string, MockupOverrideDto> overrides = MockupRules.ReadOverrides(config);

        public bool Makes(MockupImage row, MockupTemplate photo, IReadOnlyDictionary<string, Abstractions.Storage.MockupPrintBox> parts)
        {
            // A job from before its templates were kept on it tells nothing.
            if (selection.Count == 0)
                return true;
            var designId = row.DesignImageId!.Value;
            var mainId = WrapPlaces.MainIdOf(photo);
            // Chosen for the job, or for this design's mock-up alone.
            if (!selection.Contains(mainId) && !overrides.Any(entry => IsOf(entry.Key, designId) && !entry.Value.Removed && entry.Value.MockupTemplateId == photo.Id))
                return false;
            if (overrides.TryGetValue(MockupRules.SlotKey(designId, photo.Id, row.GarmentColor), out var own) && own.Removed)
                return false;
            return WrapPlaces.Of(photo.PrintAreaConfig) is not { } place
                || WrapLayouts.Of(config, designId, mainId) is not { } items
                || WrapLayouts.PlacesOf(items, parts).Contains(place);
        }

        private static bool IsOf(string slotKey, Guid designId) => slotKey.StartsWith($"{designId:N}.", StringComparison.Ordinal);
    }
}
