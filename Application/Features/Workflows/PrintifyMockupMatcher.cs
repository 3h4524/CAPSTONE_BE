using System.Text.RegularExpressions;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Features.Shops;
using APCS.Application.Features.Shops.Dtos.Response;
using APCS.Common.Models;
using APCS.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace APCS.Application.Features.Workflows;

/// <summary>What Printify makes for a product, read from its approved mock-ups, and what the seller should know.</summary>
/// <param name="TemplateName">The system template the mock-ups show, whose name is the Printify product's.</param>
/// <param name="MockupId">A mock-up of that template: the print is placed as it shows.</param>
public sealed record PrintifyMockupMatch(PrintifyProductSetup Setup, string TemplateName, IReadOnlyList<string> Warnings, Guid? MockupId = null)
{
    /// <summary>One line for the run panel: what is made, by whom, in which colors and sizes.</summary>
    public string Summary =>
        $"{Setup.BlueprintTitle} by {Setup.PrintProviderTitle}{(Setup.Colors is { Count: > 0 } colors ? $" in {string.Join(", ", colors)}" : "")} ({string.Join(", ", Setup.Sizes ?? [])})";
}

/// <summary>Reads the Printify product of a product from the mock-ups the seller approved.</summary>
public interface IPrintifyMockupMatcher
{
    /// <summary>
    /// The Printify product the approved mock-ups show, or null when none of them uses a system template: the seller's
    /// own templates are made by their own provider, chosen on the node.
    /// </summary>
    /// <param name="config">The node's settings: a provider or sizes the seller chose there are kept.</param>
    Task<Result<PrintifyMockupMatch?>> MatchAsync(Guid productId, PrintifyPublishConfig config, CancellationToken cancellationToken);
}

/// <summary>
/// A system mock-up template is named after the Printify product (blueprint) its photo shows, and each garment color of
/// the mock-ups has a Printify color name in <c>printify_color_map</c>. The blueprint is found by that name (an admin
/// link of the template wins), the colors through that map, and the provider is the one that makes the most of those
/// colors, a US one first, then the cheapest US shipping. Mock-ups of a garment's other sides (back, sleeves) are left out:
/// they belong to their front's template.
/// </summary>
public sealed class PrintifyMockupMatcher(
    IRepository<MockupImage> mockups,
    IMockupTemplatePrintifyLinkRepository links,
    IPrintifyColorMapRepository colorMap,
    IPrintifyService printify,
    BatchMockups.Common.ICurrentMockups? current = null) : IPrintifyMockupMatcher
{
    /// <summary>Sizes made when neither the node nor the template's link names any.</summary>
    internal static readonly string[] DefaultSizes = ["S", "M", "L", "XL", "2XL", "3XL"];

    /// <summary>Why a product whose template was changed is not made yet.</summary>
    internal const string NothingApproved =
        "None of the mock-ups of the template chosen on Apply mock-up is approved yet; the approved ones are of a template used before. "
        + "Approve the new mock-ups on Mockup Approval, then retry this step.";

    /// <summary>Providers whose catalog is read to choose one; the list comes US first.</summary>
    internal const int ProvidersCompared = 8;

    public async Task<Result<PrintifyMockupMatch?>> MatchAsync(Guid productId, PrintifyPublishConfig config, CancellationToken cancellationToken)
    {
        var everApproved = await mockups.Query()
            .Include(mockup => mockup.MockupTemplate)
            .Where(mockup => mockup.ProductId == productId && mockup.DeletedAt == null && mockup.ApprovalStatus == "approved"
                && mockup.ApprovedRevision == mockup.MetadataRevision && mockup.MockupTemplate != null && mockup.MockupTemplate.UserId == null)
            .OrderBy(mockup => mockup.CreatedAt)
            .ToListAsync(cancellationToken);
        var approved = await BatchMockups.Common.CurrentMockupsExtensions.SellableAsync(current, everApproved, cancellationToken);
        // Never another template's product because its mock-ups were approved before the template was changed.
        if (approved.Count == 0 && everApproved.Count > 0)
            return Result.Failure<PrintifyMockupMatch?>(Error.Validation(NothingApproved));
        if (approved.Count == 0)
            return Result.Success<PrintifyMockupMatch?>(null);

        var warnings = new List<string>();
        // A back or sleeve photo is a template of its own, kept with its garment's front: it is that garment, so it counts
        // as its front's template, also when only that side was approved (it is then printed on its own side).
        static Guid GarmentOf(MockupImage mockup) =>
            BatchMockups.Common.MockupRules.MainTemplateId(mockup.MockupTemplate!.PrintAreaConfig) ?? mockup.MockupTemplate.Id;
        // One listing is one Printify product: the garment most mock-ups show, the first one used on a tie.
        var shown = approved.GroupBy(GarmentOf).OrderByDescending(group => group.Count()).First().ToArray();
        var garmentId = GarmentOf(shown[0]);
        var front = shown.FirstOrDefault(mockup => mockup.MockupTemplate!.Id == garmentId)?.MockupTemplate;
        var several = approved.Select(GarmentOf).Distinct().Count() > 1;

        var link = (await links.GetAsync([garmentId], cancellationToken)).GetValueOrDefault(garmentId);
        long blueprintId;
        string blueprintTitle;
        if (link is not null)
            (blueprintId, blueprintTitle) = (link.BlueprintId, link.BlueprintTitle);
        else if (front is null)
            return Result.Failure<PrintifyMockupMatch?>(Error.Validation(
                $"Only another side of the garment is approved ({shown[0].MockupTemplate!.Name}), and its template is not linked to a Printify product. Link the template on the admin templates page, or approve its front mock-up."));
        else
        {
            // Also once the template was deleted and another took its name.
            var givenName = BatchMockups.Common.TemplateNames.Given(front.Name);
            var found = await printify.SearchBlueprintsAsync(givenName, cancellationToken);
            if (found.IsFailure)
                return Result.Failure<PrintifyMockupMatch?>(found.Error);
            var key = Key(givenName);
            if (found.Value.FirstOrDefault(item => Key(item.Title) == key || Key($"{item.Brand} {item.Model}") == key) is not { } blueprint)
                return Result.Failure<PrintifyMockupMatch?>(Error.Validation(
                    $"No Printify product is named \"{givenName}\", the template the mock-ups use. Name the template after its Printify product, or link it on the admin templates page."));
            (blueprintId, blueprintTitle) = (blueprint.Id, blueprint.Title);
        }

        var templateName = front is null ? blueprintTitle : BatchMockups.Common.TemplateNames.Given(front.Name);
        if (several)
            warnings.Add($"The mock-ups show several products; Printify makes {templateName}, the one most of them show.");

        // A mock-up left in its photo's own color names none: the template's color is that photo's.
        var hexes = shown
            .Select(mockup => mockup.GarmentColor ?? mockup.MockupTemplate!.GarmentColor)
            .OfType<string>()
            .Select(hex => hex.Trim().ToUpperInvariant())
            .Distinct()
            .ToArray();
        var names = await colorMap.NamesAsync(blueprintId, hexes, cancellationToken);
        var unmapped = hexes.Where(hex => !names.ContainsKey(hex)).ToArray();
        if (unmapped.Length > 0)
            warnings.Add($"No Printify color is set for {string.Join(", ", unmapped)}; left out.");
        var wanted = hexes.Where(names.ContainsKey).Select(hex => names[hex]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        // A mug's mock-ups name no color: it is made in one only, or in none to choose, and that is the one made.
        var oneColor = hexes.Length == 0;
        if (wanted.Length == 0 && !oneColor)
            return Result.Failure<PrintifyMockupMatch?>(Error.Validation(
                $"None of the mock-up colors ({string.Join(", ", hexes)}) has a Printify color yet, so Push to Printify cannot tell which colors to make."));
        var noColor = Error.Validation("The mock-ups name no garment color, so Push to Printify cannot tell which colors to make.");

        var providers = await printify.GetProvidersAsync(blueprintId, cancellationToken);
        if (providers.IsFailure)
            return Result.Failure<PrintifyMockupMatch?>(providers.Error);
        var chosen = config.PrintProviderId ?? link?.PrintProviderId;
        var candidates = providers.Value
            .OrderByDescending(provider => provider.Id == chosen)
            .Take(ProvidersCompared)
            .ToArray();
        if (candidates.Length == 0)
            return Result.Failure<PrintifyMockupMatch?>(Error.Validation($"No print provider makes {blueprintTitle} on Printify right now."));

        var offers = new List<Offer>();
        var read = false;
        for (var order = 0; order < candidates.Length; order++)
        {
            var provider = candidates[order];
            var catalog = await printify.GetCatalogAsync(blueprintId, provider.Id, cancellationToken);
            if (catalog.IsFailure)
                continue;
            read = true;
            if (oneColor && catalog.Value.Colors.Count > 1)
                continue;
            var colors = oneColor ? catalog.Value.Colors.ToArray() : wanted
                .Select(name => catalog.Value.Colors.FirstOrDefault(color => string.Equals(color, name, StringComparison.OrdinalIgnoreCase)))
                .OfType<string>()
                .ToArray();
            offers.Add(new Offer(provider, catalog.Value, colors, order));
        }
        if (offers.Count == 0 && read)
            return Result.Failure<PrintifyMockupMatch?>(noColor);
        if (offers.Count == 0)
            return Result.Failure<PrintifyMockupMatch?>(Error.Failure("Printify.CatalogUnavailable", "Printify's catalog could not be read. Retry this step in a moment."));

        // The seller's provider is kept while it makes any of the colors; otherwise the best maker of them.
        var offer = offers.FirstOrDefault(item => item.Provider.Id == chosen && (oneColor || item.Colors.Length > 0))
            ?? offers.OrderByDescending(item => item.Colors.Length)
                .ThenByDescending(item => IsUnitedStates(item.Provider.Country))
                .ThenBy(item => item.Catalog.UsShippingFirstItem ?? decimal.MaxValue)
                .ThenBy(item => item.Order)
                .First();
        if (offer.Colors.Length == 0 && !oneColor)
            return Result.Failure<PrintifyMockupMatch?>(Error.Validation(
                $"No print provider makes {blueprintTitle} in {string.Join(", ", wanted)}. Check the Printify color names in printify_color_map."));
        if (chosen is { } kept && offer.Provider.Id != kept)
            warnings.Add($"The chosen provider does not make these colors of {blueprintTitle}; {offer.Provider.Title} is used.");
        var missing = wanted.Where(name => !offer.Colors.Contains(name, StringComparer.OrdinalIgnoreCase)).ToArray();
        if (missing.Length > 0)
            warnings.Add($"{offer.Provider.Title} does not make {string.Join(", ", missing)}; left out.");

        IReadOnlyList<string> wantedSizes = config.Sizes is { Count: > 0 } ? config.Sizes
            : link?.DefaultSizes is { Count: > 0 } ? link.DefaultSizes
            : DefaultSizes;
        var sizes = offer.Catalog.Sizes.Where(size => wantedSizes.Contains(size, StringComparer.OrdinalIgnoreCase)).ToArray();
        // None of the sizes wanted (a tote bag or a mug is not made in S to 3XL): one size, rather than all of them, whose
        // print areas and prices differ.
        if (sizes.Length == 0)
        {
            sizes = offer.Catalog.Sizes.Take(1).ToArray();
            if (offer.Catalog.Sizes.Count > 1)
                warnings.Add($"Only {sizes[0]} of {blueprintTitle} is made; choose the other sizes ({string.Join(", ", offer.Catalog.Sizes.Skip(1))}) on Push to Printify.");
        }

        var setup = new PrintifyProductSetup(blueprintId, blueprintTitle, offer.Provider.Id, offer.Provider.Title, offer.Colors, sizes,
            config.Position ?? "front", NoColorOption: offer.Colors.Length == 0);
        return Result.Success<PrintifyMockupMatch?>(new PrintifyMockupMatch(setup, templateName, warnings,
            (shown.FirstOrDefault(mockup => mockup.MockupTemplate!.Id == garmentId) ?? shown[0]).Id));
    }

    private sealed record Offer(PrintifyProviderDto Provider, PrintifyCatalogDto Catalog, string[] Colors, int Order);

    /// <summary>A name compared without case, punctuation or extra spaces: "Bella+Canvas 3001" is "bella canvas 3001".</summary>
    internal static string Key(string name) => Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", " ", RegexOptions.None, TimeSpan.FromMilliseconds(100)).Trim();

    private static bool IsUnitedStates(string? country) =>
        country is not null && (country.Equals("US", StringComparison.OrdinalIgnoreCase) || country.Equals("USA", StringComparison.OrdinalIgnoreCase)
            || country.Contains("United States", StringComparison.OrdinalIgnoreCase));
}
