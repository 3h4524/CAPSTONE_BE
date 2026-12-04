using System.Text.Json;
using System.Text.Json.Nodes;
using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.BatchMockups.Dtos.Response;
using APCS.Domain.Entities;

namespace APCS.Application.Features.BatchMockups.Common;

/// <summary>
/// The places of a print that wraps around a round product, as Printify's editor names them: by the side a mug's handle
/// is on, the center when it is behind. A round product has no front or back, so its template has a photo of each place
/// (the template's own and, as its other sides, one for each further place). All of them are in the one print area that
/// goes around the product, where the design is arranged (<see cref="WrapLayouts"/>).
/// </summary>
public static class WrapPlaces
{
    public const string Left = "left";
    public const string Center = "center";
    public const string Right = "right";

    /// <summary>From left to right on the print laid flat.</summary>
    public static readonly IReadOnlyList<string> All = [Left, Center, Right];

    /// <summary>The place whose photo leads, when it is printed: a mug is shown with its handle on the right.</summary>
    private static readonly IReadOnlyList<string> LeadOrder = [Right, Left, Center];

    private const string PlaceKey = "place";

    /// <summary>The place a template's photo shows, or null for a photo that names none.</summary>
    public static string? Of(string? printAreaConfig)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(printAreaConfig) && JsonNode.Parse(printAreaConfig)?[PlaceKey] is JsonValue value
                && value.TryGetValue<string>(out var place) && All.Contains(place) ? place : null;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The config with the place its photo shows; null takes it off.</summary>
    public static string With(string json, string? place)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(json) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            root = new JsonObject();
        }
        root.Remove(PlaceKey);
        if (place is not null)
            root[PlaceKey] = place;
        return root.ToJsonString();
    }

    /// <summary>The photo that is the template itself, of those chosen for its places; the others are its other sides.</summary>
    public static string MainOf(IEnumerable<string> places) =>
        new[] { Center, Left, Right }.First(places.Contains);

    /// <summary>The view a place is kept under as another side of its template: never the center, which is the template itself.</summary>
    public static string ViewOf(string place) => place == Right ? MockupRules.ViewRight : MockupRules.ViewLeft;

    /// <summary>What is printed unless the seller chooses: both sides of the handle, as mugs are usually sold, else all there are.</summary>
    public static IReadOnlyList<string> Default(IReadOnlyCollection<string> available) =>
        available.Contains(Left) && available.Contains(Right) ? [Left, Right] : All.Where(available.Contains).ToList();

    /// <summary>The places printed of those a template has: the chosen ones it has, else the default.</summary>
    public static IReadOnlyList<string> Printed(IReadOnlyCollection<string> available, IReadOnlyList<string>? chosen)
    {
        var kept = All.Where(place => available.Contains(place) && chosen?.Contains(place) == true).ToList();
        return kept.Count > 0 ? kept : Default(available);
    }

    /// <summary>The place whose mock-up leads a design's.</summary>
    public static string? Lead(IEnumerable<string> printed) => LeadOrder.FirstOrDefault(printed.Contains);

    /// <summary>
    /// These templates and their other sides without the places the job does not print. A template that names no place is
    /// kept, whatever it shows.
    /// </summary>
    public static List<MockupTemplate> PrintedOnly(IReadOnlyCollection<MockupTemplate> templatesWithSides,
        IReadOnlyDictionary<Guid, IReadOnlyList<string>> chosen)
    {
        var printed = PrintedByMain(templatesWithSides, chosen);
        return templatesWithSides
            .Where(template => Of(template.PrintAreaConfig) is not { } place || printed[MainIdOf(template)].Contains(place))
            .ToList();
    }

    /// <summary>The template whose mock-up leads for each template that has places, by the id of either.</summary>
    public static IReadOnlySet<Guid> Leads(IReadOnlyCollection<MockupTemplate> templatesWithSides, IReadOnlyDictionary<Guid, IReadOnlyList<string>> chosen)
    {
        var printed = PrintedByMain(templatesWithSides, chosen);
        return templatesWithSides
            .Where(template => Of(template.PrintAreaConfig) is { } place && Lead(printed[MainIdOf(template)]) == place)
            .Select(template => template.Id)
            .ToHashSet();
    }

    private static Dictionary<Guid, IReadOnlyList<string>> PrintedByMain(IEnumerable<MockupTemplate> templatesWithSides,
        IReadOnlyDictionary<Guid, IReadOnlyList<string>> chosen) =>
        templatesWithSides
            .Select(template => (Main: MainIdOf(template), Place: Of(template.PrintAreaConfig)))
            .Where(item => item.Place is not null)
            .GroupBy(item => item.Main)
            .ToDictionary(group => group.Key, group => Printed(group.Select(item => item.Place!).ToHashSet(), chosen.GetValueOrDefault(group.Key)));

    internal static Guid MainIdOf(MockupTemplate template) => MockupRules.MainTemplateId(template.PrintAreaConfig) ?? template.Id;
}
