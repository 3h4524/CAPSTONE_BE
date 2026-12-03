using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.BatchMockups.Dtos.Response;
using APCS.Domain.Entities;

namespace APCS.Application.Features.BatchMockups.Common;

/// <summary>
/// How a design is arranged on the print that wraps around a round product, laid flat as in Printify's editor: one or more
/// copies of it, each in a box of the print. A job has an arrangement for each such template and a design may have its
/// own. Every photo of the template shows what of the arrangement faces it, and Printify prints the same one.
/// </summary>
public static class WrapLayouts
{
    public const int MaximumItems = 6;

    /// <summary>The smallest a copy can be, as a share of the print's width or height.</summary>
    public const double MinimumSize = 0.02;

    /// <summary>The arrangement of each selected template, by template id.</summary>
    public const string ConfigKey = "mockupTemplateWraps";

    /// <summary>The arrangements of single designs, by design id and then template id.</summary>
    public const string DesignsConfigKey = "mockupDesignWraps";

    public const string Grid = "grid";
    public const string BrickHorizontal = "brick_horizontal";
    public const string BrickVertical = "brick_vertical";

    /// <summary>The largest gap between two copies of a pattern, as a share of the design.</summary>
    public const double MaximumSpacing = 3;

    /// <summary>The width of a print made as one picture: about what a mug is printed at.</summary>
    public const int SheetWidthPx = 2700;

    private const double Tolerance = 0.0005;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Why this arrangement can't be kept, or null when it can.</summary>
    public static string? Problem(IReadOnlyList<WrapItemDto>? items) =>
        items is not { Count: > 0 and <= MaximumItems } ? $"A print holds 1 to {MaximumItems} copies of the design."
        : items.Any(item => item is null || !IsOnPrint(item)) ? "Every copy of the design must be on the print."
        : null;

    // Its middle is on the print: a turned copy that fits it may lie in a box that does not.
    private static bool IsOnPrint(WrapItemDto item) =>
        new[] { item.X, item.Y, item.Width, item.Height, item.Rotation }.All(double.IsFinite)
        && item.Width >= MinimumSize - Tolerance && item.Height >= MinimumSize - Tolerance
        && item.Width <= 4 && item.Height <= 4
        && item.X + item.Width / 2 is >= 0 and <= 1 && item.Y + item.Height / 2 is >= 0 and <= 1
        && Math.Abs(item.Rotation) <= MockupRules.MaximumRotation
        && (item.Pattern is null || IsPattern(item.Pattern));

    private static bool IsPattern(WrapPatternDto pattern) =>
        pattern.Kind is Grid or BrickHorizontal or BrickVertical
        && pattern.SpacingX is >= 0 and <= MaximumSpacing && pattern.SpacingY is >= 0 and <= MaximumSpacing;

    /// <summary>The arrangement as it is kept, no finer than a pixel of the print.</summary>
    public static IReadOnlyList<WrapItemDto> Normalize(IEnumerable<WrapItemDto> items) => items.Select(item =>
        new WrapItemDto(Round(item.X), Round(item.Y), Round(item.Width), Round(item.Height), MockupRules.NormalizeRotation(item.Rotation),
            item.Pattern is null ? null : item.Pattern with { SpacingX = Round(item.Pattern.SpacingX), SpacingY = Round(item.Pattern.SpacingY) })).ToList();

    /// <summary>
    /// Whether the arrangement is printed as one picture of the whole print: a pattern has too many copies to be laid on
    /// a photo, or sent to Printify, one by one.
    /// </summary>
    public static bool NeedsSheet(IEnumerable<WrapItemDto> items) => items.Any(item => item.Pattern is not null);

    /// <summary>How many times as wide as high the print a photo shows a part of is; null when its photo does not tell.</summary>
    public static double? AspectOf(string? printAreaConfig) =>
        MockupRules.CurveOf(printAreaConfig) is { Aspect: > 0 } curve && MockupRules.PrintifyBoxOf(printAreaConfig) is { } part
            ? Math.Round(curve.Aspect * part.Height / part.Width, 2)
            : null;

    /// <summary>The picture of a design arranged on a print of this shape: its storage key names all it is made of.</summary>
    public static WrapSheet SheetOf(Guid designId, IReadOnlyList<WrapItemDto> items, double aspect)
    {
        var made = string.Join(';', items.Select(item => string.Join(',', new[] { item.X, item.Y, item.Width, item.Height, item.Rotation, item.Pattern?.SpacingX ?? -1, item.Pattern?.SpacingY ?? -1 }
            .Select(number => number.ToString("R", CultureInfo.InvariantCulture)).Append(item.Pattern?.Kind ?? "once"))));
        var height = (int)Math.Round(SheetWidthPx / aspect);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{SheetWidthPx}x{height}|{made}")))[..16].ToLowerInvariant();
        return new WrapSheet($"design-images/{designId:N}-wrap-{hash}", SheetWidthPx, height, items);
    }

    /// <summary>
    /// The copies of the design on a print of this size, in the order they are laid on it: where each one's middle is, how
    /// large the design is drawn and how far it is turned. Those of a pattern that reach past an edge are part of it.
    /// </summary>
    public static IEnumerable<WrapCopy> CopiesOf(IEnumerable<WrapItemDto> items, int designWidth, int designHeight, int printWidth, int printHeight)
    {
        foreach (var item in items)
        {
            var scale = Math.Min(item.Width * printWidth / designWidth, item.Height * printHeight / designHeight);
            var copy = new WrapCopy((item.X + item.Width / 2) * printWidth, (item.Y + item.Height / 2) * printHeight,
                designWidth * scale, designHeight * scale, item.Rotation);
            if (item.Pattern is not { } pattern)
            {
                yield return copy;
                continue;
            }

            var (stepX, stepY) = (copy.Width * (1 + pattern.SpacingX), copy.Height * (1 + pattern.SpacingY));
            // Far enough for a turned copy whose corner alone is on the print, and for a row moved by half a step.
            var reach = Math.Sqrt(copy.Width * copy.Width + copy.Height * copy.Height) / 2;
            var (columns, rows) = (Span(copy.X, stepX, printWidth), Span(copy.Y, stepY, printHeight));
            for (var row = rows.From; row <= rows.To; row++)
            {
                for (var column = columns.From; column <= columns.To; column++)
                {
                    var x = copy.X + column * stepX + (pattern.Kind == BrickHorizontal && row % 2 != 0 ? stepX / 2 : 0);
                    var y = copy.Y + row * stepY + (pattern.Kind == BrickVertical && column % 2 != 0 ? stepY / 2 : 0);
                    if (x > -reach && x < printWidth + reach && y > -reach && y < printHeight + reach)
                        yield return copy with { X = x, Y = y };
                }
            }

            (int From, int To) Span(double middle, double step, int length) =>
                ((int)Math.Floor((-reach - middle) / step) - 1, (int)Math.Ceiling((length + reach - middle) / step) + 1);
        }
    }

    private static double Round(double share) => Math.Round(share, 5);

    /// <summary>The design as large as fits each place printed unless the seller arranges it: both sides of the handle, or all places there are.</summary>
    public static IReadOnlyList<WrapItemDto> Default(IReadOnlyDictionary<string, MockupPrintBox> parts) =>
        Normalize(WrapPlaces.Default(parts.Keys.ToList()).Select(place => parts[place]).Select(part => new WrapItemDto(part.X, part.Y, part.Width, part.Height)));

    /// <summary>The part of the print each photo of a template shows, by place.</summary>
    public static IReadOnlyDictionary<string, MockupPrintBox> PartsOf(IEnumerable<MockupTemplate> photos)
    {
        var parts = new Dictionary<string, MockupPrintBox>();
        foreach (var photo in photos)
        {
            if (WrapPlaces.Of(photo.PrintAreaConfig) is { } place && MockupRules.PrintifyBoxOf(photo.PrintAreaConfig) is { } part)
                parts[place] = part;
        }
        return parts;
    }

    /// <summary>The places that get a mock-up: those a copy of the design is in the middle of.</summary>
    public static IReadOnlyList<string> PlacesOf(IReadOnlyList<WrapItemDto> items, IReadOnlyDictionary<string, MockupPrintBox> parts)
    {
        if (parts.Count == 0)
            return [];
        // A pattern covers the print.
        if (NeedsSheet(items))
            return WrapPlaces.All.Where(parts.ContainsKey).ToList();
        var shown = items.Select(item => parts.MinBy(part => Math.Abs(part.Value.X + part.Value.Width / 2 - item.X - item.Width / 2)).Key).ToHashSet();
        return WrapPlaces.All.Where(shown.Contains).ToList();
    }

    /// <summary>The job's arrangements, by template id. Entries that can't be read are skipped.</summary>
    public static IReadOnlyDictionary<Guid, IReadOnlyList<WrapItemDto>> Read(string? config) =>
        ReadByTemplate(Root(config)?[ConfigKey] as JsonObject);

    /// <summary>The arrangements of single designs, by design id and then template id.</summary>
    public static IReadOnlyDictionary<Guid, IReadOnlyDictionary<Guid, IReadOnlyList<WrapItemDto>>> ReadDesigns(string? config)
    {
        var result = new Dictionary<Guid, IReadOnlyDictionary<Guid, IReadOnlyList<WrapItemDto>>>();
        foreach (var (id, value) in Root(config)?[DesignsConfigKey] as JsonObject ?? [])
        {
            if (Guid.TryParse(id, out var designId) && ReadByTemplate(value as JsonObject) is { Count: > 0 } byTemplate)
                result[designId] = byTemplate;
        }
        return result;
    }

    /// <summary>The arrangement of a design on a template: its own, else the job's; null when neither is kept.</summary>
    public static IReadOnlyList<WrapItemDto>? Of(string? config, Guid designId, Guid mainTemplateId) =>
        ReadDesigns(config).GetValueOrDefault(designId)?.GetValueOrDefault(mainTemplateId) ?? Read(config).GetValueOrDefault(mainTemplateId);

    /// <summary>The job's config with these arrangements; none removes the entry.</summary>
    public static void Write(JsonObject root, IReadOnlyDictionary<Guid, IReadOnlyList<WrapItemDto>> byTemplate)
    {
        if (byTemplate.Count == 0)
            root.Remove(ConfigKey);
        else
            root[ConfigKey] = ToNode(byTemplate);
    }

    /// <summary>The job's config with a design's own arrangement on a template; null takes it off.</summary>
    public static string WithDesign(string config, Guid designId, Guid mainTemplateId, IReadOnlyList<WrapItemDto>? items)
    {
        var root = Root(config) ?? [];
        var designs = ReadDesigns(config).ToDictionary(entry => entry.Key, entry => new Dictionary<Guid, IReadOnlyList<WrapItemDto>>(entry.Value));
        var own = designs.GetValueOrDefault(designId) ?? [];
        own.Remove(mainTemplateId);
        if (items is not null)
            own[mainTemplateId] = items;
        designs[designId] = own;
        var node = new JsonObject();
        foreach (var (id, byTemplate) in designs.Where(entry => entry.Value.Count > 0))
            node[id.ToString()] = ToNode(byTemplate);
        root.Remove(DesignsConfigKey);
        if (node.Count > 0)
            root[DesignsConfigKey] = node;
        return root.ToJsonString();
    }

    private static JsonObject ToNode(IReadOnlyDictionary<Guid, IReadOnlyList<WrapItemDto>> byTemplate)
    {
        var node = new JsonObject();
        foreach (var (templateId, items) in byTemplate)
            node[templateId.ToString()] = JsonSerializer.SerializeToNode(items, Json);
        return node;
    }

    private static JsonObject? Root(string? config)
    {
        try
        {
            return string.IsNullOrWhiteSpace(config) ? null : JsonNode.Parse(config) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Dictionary<Guid, IReadOnlyList<WrapItemDto>> ReadByTemplate(JsonObject? node)
    {
        var result = new Dictionary<Guid, IReadOnlyList<WrapItemDto>>();
        foreach (var (id, value) in node ?? [])
        {
            if (Guid.TryParse(id, out var templateId) && ReadItems(value) is { } items && Problem(items) is null)
                result[templateId] = items;
        }
        return result;
    }

    private static List<WrapItemDto>? ReadItems(JsonNode? value)
    {
        try
        {
            return value is JsonArray ? value.Deserialize<List<WrapItemDto>>(Json) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>A picture of a whole print, made of copies of a design.</summary>
public sealed record WrapSheet(string StorageKey, int WidthPx, int HeightPx, IReadOnlyList<WrapItemDto> Items);

/// <summary>A copy of a design on a print, in the print's pixels: its middle, its size before it is turned, and the degrees it is turned.</summary>
public sealed record WrapCopy(double X, double Y, double Width, double Height, double Rotation);
