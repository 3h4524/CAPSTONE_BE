using System.Globalization;
using APCS.Application.Abstractions.Storage;
using APCS.Domain.Entities;

namespace APCS.Application.Features.Workflows;

/// <summary>
/// The opening crop of a Product On Model scene whose template looks at the product up close: Fabric Detail Close-Up
/// always, Brand Focus only when the product is small in the photo. It is cut from the approved image itself, so the
/// print keeps its approved pixels, around the garment the clothes model finds, and in the video's own aspect ratio,
/// so cutting the frame to that ratio afterwards never removes part of it. Whenever no good crop exists the scene
/// opens on the whole image, as before.
/// </summary>
public static class AiOpeningCrop
{
    public const string FabricDetail = "fabric_detail";
    public const string BrandFocus = "brand_focus";

    /// <summary>The shortest side, in source pixels, worth sending: anything smaller looks soft at 768P.</summary>
    public const int MinimumSidePx = 512;

    /// <summary>
    /// The shortest side, in source pixels, a garment detail or glide crop is enlarged to when the image allows: the
    /// video's own resolution (768P). The first frame is sent at its source pixels, so a smaller crop left MiniMax to
    /// upscale it and the clip came out soft; <see cref="MinimumSidePx"/> remains the floor for a small image.
    /// </summary>
    public const int SharpSidePx = 768;

    /// <summary>Brand Focus is cropped only when the garment covers less than this share of the photo.</summary>
    public const double BrandFocusMaximumGarmentShare = 0.3;

    /// <summary>A crop covering more than this share of the photo is barely closer, so the photo is sent whole.</summary>
    private const double MaximumCropShare = 0.85;

    private const string ProductOnModel = "lifestyle_in_use";
    private const string MacroDetail = "macro_detail_reveal";
    private const string FabricGlide = AiVideoPromptCompiler.FabricGlideCode;

    /// <summary>Whether a Product On Model subtemplate opens on a crop.</summary>
    public static bool Applies(string? subtemplateCode) => subtemplateCode is FabricDetail or BrandFocus;

    /// <summary>The garment to look for on a product type, or null for a product a person neither wears nor carries.</summary>
    public static WornGarment? GarmentOf(string? productType) => productType?.Trim().ToLowerInvariant() switch
    {
        "tshirt" or "t-shirt" or "t_shirt" or "hoodie" => WornGarment.UpperBody,
        "tote_bag" => WornGarment.Bag,
        "cap" => WornGarment.Hat,
        _ => null
    };

    /// <summary>
    /// The crop (shares of the image) a scene of <paramref name="subtemplateCode"/> opens on, around
    /// <paramref name="garment"/> and in <paramref name="aspectRatio"/>; null when the subtemplate is not cropped,
    /// the product is already large enough (Brand Focus), or the crop would be too small to stay sharp.
    /// </summary>
    public static Region? For(string? subtemplateCode, Region garment, int imageWidth, int imageHeight, string aspectRatio)
    {
        if (!Applies(subtemplateCode) || imageWidth <= 0 || imageHeight <= 0 || !IsBox(garment)) return null;
        if (Ratio(aspectRatio) is not { } ratio) return null;

        double garmentX = garment.X * imageWidth, garmentY = garment.Y * imageHeight;
        double garmentWidth = garment.Width * imageWidth, garmentHeight = garment.Height * imageHeight;
        double width, height, centreY;
        if (subtemplateCode == FabricDetail)
        {
            // The upper chest, where the collar and a front print sit: about one and a half times the print.
            width = garmentWidth * 0.7;
            height = garmentHeight * 0.5;
            centreY = garmentY + garmentHeight * 0.3;
        }
        else
        {
            if (garment.Width * garment.Height >= BrandFocusMaximumGarmentShare) return null;
            // The whole garment with the shoulders and neck above it: a medium-close shot with the design in the middle.
            width = garmentWidth * 1.35;
            height = garmentHeight * 1.25;
            centreY = garmentY + garmentHeight * 0.42;
        }

        // Widened, never narrowed, to the video's ratio.
        if (width / height < ratio) width = height * ratio;
        else height = width / ratio;
        var fit = Math.Min(1d, Math.Min(imageWidth / width, imageHeight / height));
        width *= fit;
        height *= fit;
        if (Math.Min(width, height) < MinimumSidePx || width * height > MaximumCropShare * imageWidth * imageHeight) return null;

        var x = Math.Clamp(garmentX + garmentWidth / 2 - width / 2, 0, Math.Max(0, imageWidth - width));
        var y = Math.Clamp(centreY - height / 2, 0, Math.Max(0, imageHeight - height));
        // Rounded down, so the same garment always gives the same crop (it is part of the scene's fingerprint) and the
        // crop never reaches past the image.
        return new Region(Floor(x / imageWidth), Floor(y / imageHeight), Floor(width / imageWidth), Floor(height / imageHeight));
    }

    /// <summary>
    /// How close a garment detail shot opens on a whole mock-up or product photo: the crop is this many times narrower and
    /// shorter than the image, so it covers a quarter of it. A crop sized to the print instead barely zooms in, because a
    /// shirt's print fills half a mock-up and a tall video's ratio then stretches the crop to the image's full height.
    /// </summary>
    public const double DetailZoom = 2.0;

    /// <summary>How close the shot opens on an image that is already a close-up of the artwork, with no marked region.</summary>
    public const double CloseUpZoom = 1.4;

    /// <summary>How much wider and taller than the logo the crop is at least, so the whole logo shows with fabric around it.</summary>
    public const double ArtworkMargin = 1.2;

    /// <summary>Where on the garment its front print usually sits: this far down the garment box, centred across it.</summary>
    private const double ChestPrintDepth = 0.35;

    /// <summary>
    /// The opening crop (shares of the image) of a Macro Detail Reveal on a garment: a box in
    /// <paramref name="aspectRatio"/> covering 1/zoom² of the image, centred on (<paramref name="centreX"/>,
    /// <paramref name="centreY"/>) and kept inside the image, so the shot opens close on the logo and fabric. A box below
    /// <see cref="SharpSidePx"/> is enlarged to it rather than sent soft (down to <see cref="MinimumSidePx"/> on a small
    /// image), and one too small for
    /// <paramref name="keepWhole"/> (the logo) with <see cref="ArtworkMargin"/> around it is enlarged to hold it. Null when
    /// even that does not fit the image or would be barely closer than the whole of it.
    /// </summary>
    public static Region? ForDetail(double centreX, double centreY, int imageWidth, int imageHeight, string aspectRatio,
        double zoom = DetailZoom, Region? keepWhole = null)
    {
        if (imageWidth <= 0 || imageHeight <= 0 || zoom < 1 || !double.IsFinite(centreX + centreY)) return null;
        if (Ratio(aspectRatio) is not { } ratio) return null;

        var area = (double)imageWidth * imageHeight / (zoom * zoom);
        var width = Math.Sqrt(area * ratio);
        var height = width / ratio;
        if (keepWhole is not null && IsBox(keepWhole))
        {
            // Wide enough for the whole logo with a little fabric around it, in the video's ratio.
            var keepWidth = keepWhole.Width * imageWidth * ArtworkMargin;
            var keepHeight = keepWhole.Height * imageHeight * ArtworkMargin;
            if (keepWidth / keepHeight < ratio) keepWidth = keepHeight * ratio;
            else keepHeight = keepWidth / ratio;
            if (keepWidth > width)
            {
                width = keepWidth;
                height = keepHeight;
            }
        }
        if (Math.Min(width, height) < SharpSidePx)
        {
            var grow = SharpSidePx / Math.Min(width, height);
            width *= grow;
            height *= grow;
        }
        var fit = Math.Min(1d, Math.Min(imageWidth / width, imageHeight / height));
        width *= fit;
        height *= fit;
        if (Math.Min(width, height) < MinimumSidePx - 0.5 || width * height > MaximumCropShare * imageWidth * imageHeight) return null;

        var x = Math.Clamp(Math.Clamp(centreX, 0, 1) * imageWidth - width / 2, 0, Math.Max(0, imageWidth - width));
        var y = Math.Clamp(Math.Clamp(centreY, 0, 1) * imageHeight - height / 2, 0, Math.Max(0, imageHeight - height));
        return new Region(Floor(x / imageWidth), Floor(y / imageHeight), Floor(width / imageWidth), Floor(height / imageHeight));
    }

    /// <summary>A garment covering more of the image than this is already a close-up of it.</summary>
    private const double CloseUpGarmentShare = 0.7;

    /// <summary>
    /// The opening crop of a garment detail shot on <paramref name="source"/>, with the logo as its centre whenever it is
    /// known:
    /// <list type="bullet">
    /// <item>centred on its marked logo or detail, or else on the print the clothes model found on the garment
    /// (<paramref name="artwork"/>), <see cref="DetailZoom"/> closer but always holding the whole logo; a logo too large
    /// to hold in a close crop is still the centre;</item>
    /// <item>else, when the clothes model found the whole garment, on its chest, where the front print usually sits;</item>
    /// <item>else, for an image already close on the garment (an approved artwork close-up, or a garment filling the
    /// image), only <see cref="CloseUpZoom"/> closer around its focal point;</item>
    /// <item>else on its focal point or the usual print position.</item>
    /// </list>
    /// </summary>
    internal static Region? ForDetailShot(MockupImage source, MockupRegions regions, Region? garment, Region? artwork,
        string aspectRatio)
    {
        var marked = regions.Detail ?? regions.Artwork;
        var logo = marked is not null && IsBox(marked) ? marked : artwork is not null && IsBox(artwork) ? artwork : null;
        if (logo is not null)
        {
            var (centreX, centreY) = (logo.X + logo.Width / 2, logo.Y + logo.Height / 2);
            return ForDetail(centreX, centreY, source.MockupWidthPx, source.MockupHeightPx, aspectRatio, keepWhole: logo)
                ?? ForDetail(centreX, centreY, source.MockupWidthPx, source.MockupHeightPx, aspectRatio);
        }

        var located = garment is not null && IsBox(garment) ? garment : null;
        if (located is not null && located.Width * located.Height < CloseUpGarmentShare)
            return ForDetail(located.X + located.Width / 2, located.Y + located.Height * ChestPrintDepth,
                source.MockupWidthPx, source.MockupHeightPx, aspectRatio);

        var closeUp = located is not null || source.Role == "ArtworkDetail";
        var focal = regions.FocalPoint ?? new Point(0.5, closeUp ? 0.5 : 0.42);
        return ForDetail(focal.X, focal.Y, source.MockupWidthPx, source.MockupHeightPx, aspectRatio,
            closeUp ? CloseUpZoom : DetailZoom);
    }

    /// <summary>How tall a fabric glide's crop is, as a share of the garment's height: the collar and the shoulder seam.</summary>
    public const double CollarCropHeight = 0.32;

    /// <summary>How much of the background above the garment the crop keeps, as a share of the garment's height.</summary>
    private const double CollarTopMargin = 0.04;

    /// <summary>Where the centre of the neckline sits across the crop, from its left edge: the shoulder fills the rest.</summary>
    public const double NecklineInset = 0.2;

    /// <summary>How far into a known logo (a share of its height) the crop may reach, so the collar shot stays off the print.</summary>
    private const double CollarLogoOverlap = 0.15;

    /// <summary>Where a garment sits in a product mock-up when the clothes model could not find it.</summary>
    private static readonly Region AssumedMockupGarment = new(0.08, 0.05, 0.84, 0.9);

    /// <summary>
    /// The opening crop of a garment fabric glide on <paramref name="source"/>: the collar and one shoulder, close up. Its
    /// top sits just above the garment, its height is <see cref="CollarCropHeight"/> of the garment's (shorter when a known
    /// logo would otherwise enter it), and the neckline's centre sits <see cref="NecklineInset"/> across from the left, so
    /// the shoulder fills the rest and the arc to the right travels over the collar and shoulder fabric. The garment box
    /// comes from the clothes model; a mock-up it could not read is assumed to hold the garment in its usual place. A crop
    /// below <see cref="SharpSidePx"/> is enlarged to it rather than sent soft (down to <see cref="MinimumSidePx"/> on a
    /// small image).
    /// </summary>
    internal static Region? ForGlideShot(MockupImage source, MockupRegions regions, Region? garment, Region? artwork,
        string aspectRatio)
    {
        int imageWidth = source.MockupWidthPx, imageHeight = source.MockupHeightPx;
        if (imageWidth <= 0 || imageHeight <= 0 || Ratio(aspectRatio) is not { } ratio) return null;

        var box = garment is not null && IsBox(garment) ? garment : AssumedMockupGarment;
        double garmentX = box.X * imageWidth, garmentY = box.Y * imageHeight;
        double garmentWidth = box.Width * imageWidth, garmentHeight = box.Height * imageHeight;
        var top = Math.Max(0, garmentY - garmentHeight * CollarTopMargin);
        var height = garmentHeight * CollarCropHeight;

        var marked = regions.Artwork ?? regions.Detail;
        var logo = marked is not null && IsBox(marked) ? marked : artwork is not null && IsBox(artwork) ? artwork : null;
        if (logo is not null)
        {
            var room = (logo.Y + logo.Height * CollarLogoOverlap) * imageHeight - top;
            if (room > 0) height = Math.Min(height, room);
        }

        var width = height * ratio;
        if (Math.Min(width, height) < SharpSidePx)
        {
            var grow = SharpSidePx / Math.Min(width, height);
            (width, height) = (width * grow, height * grow);
        }
        var fit = Math.Min(1d, Math.Min(imageWidth / width, imageHeight / height));
        (width, height) = (width * fit, height * fit);
        if (Math.Min(width, height) < MinimumSidePx - 0.5 || width * height > MaximumCropShare * imageWidth * imageHeight) return null;

        var x = Math.Clamp(garmentX + garmentWidth / 2 - width * NecklineInset, 0, Math.Max(0, imageWidth - width));
        var y = Math.Clamp(top, 0, Math.Max(0, imageHeight - height));
        return new Region(Floor(x / imageWidth), Floor(y / imageHeight), Floor(width / imageWidth), Floor(height / imageHeight));
    }

    /// <summary>
    /// Whether a scene opens on <see cref="ForGlideShot"/>: a Fabric Glide Detail of a worn top whose prompt is the
    /// template's own, which was written for that collar crop.
    /// </summary>
    internal static bool GlideShotApplies(AiVideoTemplateDefinition definition, AiVideoSceneOptions settings, string productType) =>
        definition.Code == FabricGlide && GarmentOf(productType) == WornGarment.UpperBody &&
        string.IsNullOrWhiteSpace(settings.CustomPrompt);

    /// <summary>
    /// Whether a scene opens on <see cref="ForDetail"/>: a Macro Detail Reveal of a worn top whose prompt is the template's
    /// own, which was written for that crop.
    /// </summary>
    internal static bool DetailShotApplies(AiVideoTemplateDefinition definition, AiVideoSceneOptions settings, string productType) =>
        definition.Code == MacroDetail && GarmentOf(productType) == WornGarment.UpperBody &&
        string.IsNullOrWhiteSpace(settings.CustomPrompt);

    /// <summary>
    /// The garment boxes the planner needs: one for each image an AI scene of Fabric Detail, Brand Focus or a garment
    /// Macro Detail Reveal or Fabric Glide Detail opens on directly. Null when nothing needs one, so planning does not wait for the clothes model.
    /// </summary>
    public static async Task<IReadOnlyDictionary<Guid, Region>?> LocateGarmentsAsync(IGarmentLocator? locator, Product product,
        GenerateVideoConfig config, IReadOnlyList<MockupImage> sources, CancellationToken cancellationToken)
    {
        if (locator is null || GarmentOf(product.ProductType) is not { } garment || config.AiScenes is not { Count: > 0 } scenes)
            return null;
        var ids = scenes
            .Where(scene => (scene.TemplateCode == ProductOnModel && Applies(scene.SubtemplateCode) && scene.StartFrameMode != "studio"
                    || scene.TemplateCode is MacroDetail or FabricGlide && garment == WornGarment.UpperBody)
                && string.IsNullOrWhiteSpace(scene.CustomPrompt) && scene.MockupId is not null)
            .Select(scene => scene.MockupId!.Value)
            .ToHashSet();
        if (ids.Count == 0) return null;

        var boxes = new Dictionary<Guid, Region>();
        foreach (var image in sources.Where(source => ids.Contains(source.Id)).DistinctBy(source => source.Id))
        {
            if (await locator.LocateAsync(image, garment, cancellationToken) is { } box) boxes[image.Id] = box;
        }
        return boxes;
    }

    /// <summary>
    /// The print boxes the planner needs: one for each image a garment Macro Detail Reveal or Fabric Glide Detail opens
    /// on directly without a marked logo or detail, so its crop is placed by the logo. Null when nothing needs one.
    /// </summary>
    public static async Task<IReadOnlyDictionary<Guid, Region>?> LocateArtworksAsync(IGarmentLocator? locator, Product product,
        GenerateVideoConfig config, IReadOnlyList<MockupImage> sources, CancellationToken cancellationToken)
    {
        if (locator is null || GarmentOf(product.ProductType) != WornGarment.UpperBody || config.AiScenes is not { Count: > 0 } scenes)
            return null;
        var ids = scenes
            .Where(scene => scene.TemplateCode is MacroDetail or FabricGlide && string.IsNullOrWhiteSpace(scene.CustomPrompt) && scene.MockupId is not null)
            .Select(scene => scene.MockupId!.Value)
            .ToHashSet();
        if (ids.Count == 0) return null;

        var boxes = new Dictionary<Guid, Region>();
        foreach (var image in sources.Where(source => ids.Contains(source.Id)).DistinctBy(source => source.Id))
        {
            var regions = WorkflowJson.Read<MockupRegions>(image.Regions);
            if (regions?.Detail is not null || regions?.Artwork is not null) continue;
            if (await locator.LocateArtworkAsync(image, WornGarment.UpperBody, cancellationToken) is { } box) boxes[image.Id] = box;
        }
        return boxes;
    }

    /// <summary>Whether the planner may crop this scene's opening image: the template prompts were written for it.</summary>
    internal static bool PlannerApplies(AiVideoTemplateDefinition definition, AiVideoSceneOptions settings, bool studioFrame) =>
        !studioFrame && definition.Code == ProductOnModel && Applies(settings.SubtemplateCode) && string.IsNullOrWhiteSpace(settings.CustomPrompt);

    private static bool IsBox(Region region) =>
        double.IsFinite(region.X + region.Y + region.Width + region.Height) &&
        region is { X: >= 0, Y: >= 0, Width: > 0, Height: > 0 } && region.X + region.Width <= 1.0001 && region.Y + region.Height <= 1.0001;

    private static double? Ratio(string aspectRatio)
    {
        var parts = aspectRatio.Split(':');
        return parts.Length == 2 &&
            double.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var width) &&
            double.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var height) &&
            width > 0 && height > 0
                ? width / height
                : null;
    }

    private static double Floor(double value) => Math.Floor(value * 10_000) / 10_000;
}
