using APCS.Application.Abstractions.Storage;
using APCS.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace APCS.Infrastructure.Services;

/// <summary>
/// Builds a Cloudinary "on-the-fly" overlay transformation URL: splices a transformation component
/// into an existing delivery URL right after "/upload/", combining two already-uploaded public IDs
/// (the mock-up base photo and the design image) without any new upload/HTTP call.
/// </summary>
/// <remarks>
/// This is built as plain string formatting of Cloudinary's classical transformation syntax
/// (<c>l_&lt;overlay&gt;,g_north_west,x_..,y_..,w_..,h_..,c_fit,fl_layer_apply</c>) rather than through
/// the CloudinaryDotNet SDK's fluent <c>Transformation</c>/<c>Layer</c> builder, so the exact output is
/// deterministic and easy to unit test.
/// </remarks>
public sealed class CloudinaryMockupCompositor(IOptions<CloudinaryOptions> options) : IMockupCompositor
{
    private const string UploadMarker = "/upload/";

    /// <summary>
    /// Largest shift the displacement map can cause (map value 0 or 255; 128 is no shift), as a share
    /// of the design's shorter side so the bend looks the same on small and large photos. Fabric
    /// moves a print by very little; much more than this reads as a warped print, not a fold.
    /// </summary>
    internal const double DisplacementStrengthRatio = 0.02;

    /// <summary>
    /// The same limit as a share of the base photo's shorter side: about half the width of the
    /// relief in the displacement map. A fold is no wider under a large design than under a small
    /// one, so a shift that grew with the design would kink it there instead of bending it.
    /// </summary>
    internal const double DisplacementPhotoRatio = 0.006;

    // The shadow under a garment on a new background, as shares of the photo's shorter side: how far
    // it is lowered and how much it is blurred, so it looks the same on small and large photos.
    internal const double ShadowDropRatio = 0.012;
    internal const double ShadowBlurRatio = 0.9;
    internal const int ShadowOpacity = 38;

    private readonly CloudinaryOptions _options = options.Value;

    public string BuildCompositeUrl(string baseImageUrl, string overlayStorageKey, MockupPosition position, MockupLayers? layers = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseImageUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(overlayStorageKey);
        ArgumentNullException.ThrowIfNull(position);

        // The same design in every print area; only the first can be warped onto corners.
        var placements = new List<MockupPlacement>
        {
            new(overlayStorageKey, position, layers?.DesignWidthPx, layers?.DesignHeightPx,
                Corners: layers?.DesignCorners is { Count: 4 } given ? given : null),
        };
        placements.AddRange((layers?.MorePlacements ?? []).Select(more =>
            new MockupPlacement(overlayStorageKey, more, layers?.DesignWidthPx, layers?.DesignHeightPx)));
        return Build(baseImageUrl, placements, layers);
    }

    public string BuildCompositeUrl(string baseImageUrl, IReadOnlyList<MockupPlacement> placements, MockupLayers? layers = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseImageUrl);
        ArgumentNullException.ThrowIfNull(placements);
        if (placements.Count == 0)
            throw new ArgumentException("At least one design must be placed.", nameof(placements));
        foreach (var placement in placements)
            ArgumentException.ThrowIfNullOrWhiteSpace(placement.OverlayStorageKey);
        return Build(baseImageUrl, placements, layers);
    }

    private string Build(string baseImageUrl, IReadOnlyList<MockupPlacement> placements, MockupLayers? layers)
    {
        var markerIndex = baseImageUrl.IndexOf(UploadMarker, StringComparison.Ordinal);
        if (markerIndex < 0)
        {
            throw new InvalidOperationException(
                $"'{baseImageUrl}' does not look like a Cloudinary delivery URL (missing '{UploadMarker}').");
        }

        // The overlay's real Cloudinary public id includes the same root folder every upload goes
        // through (see CloudinaryPaths.BuildPublicId) — a bare storage key alone 404s. Cloudinary's
        // classical transformation syntax then requires "/" to be encoded as ":" once embedded inside
        // a transformation component (it would otherwise be read as another path segment).
        var components = new List<string>();

        // Recolor: the garment is first painted a flat color; its shading is multiplied back on
        // after the design, so garment and print share the same folds and texture.
        string? recolorMaskToken = null;
        if (layers is { GarmentMaskKey: { } maskKey, GarmentColor: { } color })
        {
            recolorMaskToken = LayerToken(maskKey);
            components.Add($"l_{recolorMaskToken}");
            components.Add($"e_colorize:100,co_rgb:{color.TrimStart('#').ToUpperInvariant()}");
            components.Add("fl_layer_apply,g_north_west,x_0,y_0");
        }

        foreach (var placement in placements)
        {
            if (placement.OnPrint is { } box && layers is { Wrap: { } wrap, Curve: { } round, DisplacementMapKey: { } roundKey })
                components.AddRange(Wrapped(placement, box, wrap, round, LayerToken(roundKey), layers));
            else
                AddDesign(placement);
        }

        void AddDesign(MockupPlacement placement)
        {
        var overlayToken = LayerToken(placement.OverlayStorageKey);
        // On a round product the design is fitted on the unrolled print, then bent in a layer with room for the bow.
        var curve = CurveFor(placement.Area, layers);
        // Fitted at its true height there, then drawn as low as the photo shows it.
        var position = curve?.Unroll(placement.Area) ?? placement.Area;
        var fit = FitDesign(position, placement.DesignWidthPx, placement.DesignHeightPx);
        // A turned design is warped onto its fitted rectangle's turned corners, the same way a design is laid on a
        // print area marked by its corners.
        var corners = placement.Corners is { Count: 4 } given ? given
            : fit is not null && placement.Rotation != 0 ? MockupGeometry.RotateCorners(fit, placement.Rotation)
            : null;
        if (curve is not null && curve.HeightScale is var low and not 1)
        {
            corners = corners?.Select(point => point with { Y = point.Y * low }).ToList();
            fit = fit is null ? null
                : fit with { Y = (int)Math.Round(fit.Y * low), Height = Math.Max(1, (int)Math.Round(fit.Height * low)) };
        }
        if ((corners is not null ? CornerBounds(corners) : fit) is { } fitted)
        {
            // Scaled to its exact fitted size so the displacement map, cropped to the same
            // rectangle, lines up with it pixel for pixel.
            components.Add($"l_{overlayToken}");
            components.Add($"c_scale,w_{fitted.Width},h_{fitted.Height}");
            if (corners is not null)
            {
                // Its corners are moved onto the print area's, measured from the box around them. The warp
                // can leave the layer larger than that box, so it is cut back to it.
                components.Add("e_distort:" + string.Join(':', corners.SelectMany(point => new[]
                {
                    (int)Math.Round(point.X - fitted.X),
                    (int)Math.Round(point.Y - fitted.Y),
                })));
                components.Add($"c_crop,g_north_west,x_0,y_0,w_{fitted.Width},h_{fitted.Height}");
            }
            if (curve is not null && layers?.DisplacementMapKey is { } curveKey)
            {
                fitted = curve.LayerOf(fitted);
                components.Add($"c_pad,w_{fitted.Width},h_{fitted.Height},b_transparent");
                components.Add($"l_{LayerToken(curveKey)}");
                components.Add($"c_crop,g_north_west,x_{fitted.X},y_{fitted.Y},w_{fitted.Width},h_{fitted.Height}");
                components.Add($"e_displace,fl_layer_apply,x_{curve.StrengthX},y_{curve.StrengthY}");
            }
            else if (layers?.DisplacementMapKey is { } displacementKey && layers.Curve is null)
            {
                components.Add($"l_{LayerToken(displacementKey)}");
                components.Add($"c_crop,g_north_west,x_{fitted.X},y_{fitted.Y},w_{fitted.Width},h_{fitted.Height}");
                var shift = Math.Min(fitted.Width, fitted.Height) * DisplacementStrengthRatio;
                if (layers.BasePhotoShortSidePx is > 0 and var photoSide)
                    shift = Math.Min(shift, photoSide * DisplacementPhotoRatio);
                var strength = Math.Max(2, (int)Math.Round(shift));
                components.Add($"e_displace,fl_layer_apply,x_{strength},y_{strength}");
            }

            // Cut to the garment after bending, so the print ends at the garment's edge instead of
            // carrying on over the background.
            if (layers?.GarmentMaskKey is { } cutKey)
            {
                components.Add($"l_{LayerToken(cutKey)}");
                components.Add($"c_crop,g_north_west,x_{fitted.X},y_{fitted.Y},w_{fitted.Width},h_{fitted.Height}");
                components.Add("fl_cutter,fl_layer_apply,g_north_west");
            }

            var blend = layers?.MultiplyDesign == true ? "e_multiply," : "";
            components.Add($"fl_layer_apply,{blend}g_north_west,x_{fitted.X},y_{fitted.Y}");
        }
        else
        {
            components.Add(string.Join(',',
            [
                $"l_{overlayToken}",
                "g_north_west",
                $"x_{placement.Area.X}",
                $"y_{placement.Area.Y}",
                $"w_{placement.Area.Width}",
                $"h_{placement.Area.Height}",
                "c_fit",
                "fl_layer_apply"
            ]));
        }
        }

        if (recolorMaskToken is not null)
        {
            components.Add($"l_{recolorMaskToken}");
            components.Add("fl_layer_apply,e_multiply,g_north_west,x_0,y_0");
        }

        // New background: the finished garment is cut out, a soft shadow of its own shape is laid under
        // it (the photo's shadow went with the photo's background), and what is left empty is filled.
        if (layers is { CutMaskKey: { } backgroundCutKey, BackgroundColor: { } background, BasePhotoWidthPx: > 0 and var photoWidth, BasePhotoHeightPx: > 0 and var photoHeight })
        {
            var cutToken = LayerToken(backgroundCutKey);
            var shortSide = Math.Min(photoWidth, photoHeight);
            components.Add($"l_{cutToken}");
            components.Add("fl_cutter,fl_layer_apply,g_north_west,x_0,y_0");
            components.Add($"u_{cutToken}");
            components.Add("e_colorize:100,co_rgb:000000");
            components.Add($"e_blur:{Math.Max(1, (int)Math.Round(shortSide * ShadowBlurRatio))}");
            components.Add($"o_{ShadowOpacity}");
            components.Add($"fl_layer_apply,g_north_west,x_0,y_{Math.Max(1, (int)Math.Round(shortSide * ShadowDropRatio))}");
            // The lowered shadow made the canvas taller; it is cut back to the photo's size.
            components.Add($"c_crop,g_north_west,w_{photoWidth},h_{photoHeight}");
            components.Add($"b_rgb:{background.TrimStart('#').ToUpperInvariant()}");
        }

        return baseImageUrl.Insert(markerIndex + UploadMarker.Length, string.Join('/', components) + "/");
    }

    // A design arranged on a round product's print, as far as the photo shows it: the part on the reference area, bent by
    // the photo's map, and what is seen beside it on either side, drawn narrowed and shifted by the rim's map.
    private List<string> Wrapped(MockupPlacement placement, MockupPrintBox box, MockupWrap wrap, MockupCurve curve, string curveToken, MockupLayers layers)
    {
        if (placement is not { DesignWidthPx: > 0 and var designWidth, DesignHeightPx: > 0 and var designHeight })
            return [];
        var center = curve.X + curve.Width / 2.0;
        var halfFlat = curve.Radius * curve.Angle / 2 * Math.PI / 180;
        // The whole print on the photo, unrolled around the part of it the reference area shows.
        var printWidth = 2 * halfFlat / wrap.Part.Width;
        var printHeight = curve.Height / curve.HeightScale / wrap.Part.Height;
        var middleX = center - halfFlat + (box.X + box.Width / 2 - wrap.Part.X) * printWidth;
        var middleY = curve.Y / curve.HeightScale + (box.Y + box.Height / 2 - wrap.Part.Y) * printHeight;
        var scale = Math.Min(box.Width * printWidth / designWidth, box.Height * printHeight / designHeight);
        // Drawn as low as the photo shows it.
        var corners = CornersAround(middleX, middleY, designWidth * scale, designHeight * scale, placement.Rotation)
            .Select(point => point with { Y = point.Y * curve.HeightScale }).ToList();
        var pieces = new WrapPieces(this, placement, layers, curve);

        var rims = new List<WrapPiece>();
        if (wrap is { Rim: { } rim, RimMapKey: { } rimKey })
        {
            var (start, end) = rim.Extent;
            foreach (var side in new[] { 1, -1 })
            {
                var narrowed = corners
                    .Select(point => point with { X = center + side * rim.LayerOffsetOf(side * (point.X - center) / curve.Radius) }).ToList();
                var (from, to) = side > 0 ? (center + start, center + end) : (center - end, center - start);
                if (pieces.Draw(narrowed, from, to, rim.LayerOf, LayerToken(rimKey), rim.StrengthX, rim.StrengthY) is { } seen)
                    rims.Add(seen);
            }
        }

        WrapPiece? Middle(int beyond) => pieces.Draw(corners, center - halfFlat - beyond, center + halfFlat + beyond, curve.LayerOf, curveToken,
            curve.StrengthX, curve.StrengthY);

        if (Middle(0) is not { } middle)
            return rims.SelectMany(pieces.Apply).ToList();
        // A design that goes on past the area is put together before it is laid on the photo: blended in on its own, each
        // piece's soft end would leave a line where they meet. The middle reaches a little under the pieces beside it.
        return rims.Count > 0 && pieces.Joined(Middle(JoinOverlap)!, rims) is { } joined
            ? joined
            : rims.Prepend(middle).SelectMany(pieces.Apply).ToList();
    }

    private const int JoinOverlap = 2;

    /// <summary>A piece of a design as its own layer of the photo, bent, and the steps that draw it.</summary>
    private sealed record WrapPiece(MockupPosition Layer, IReadOnlyList<string> Steps);

    /// <summary>Draws the pieces of one design on a round product: what of it lies between two lines of the photo.</summary>
    private sealed class WrapPieces(CloudinaryMockupCompositor compositor, MockupPlacement placement, MockupLayers layers, MockupCurve curve)
    {
        public WrapPiece? Draw(List<MockupPoint> corners, double from, double to, Func<MockupPosition, MockupPosition> layerOf,
            string mapToken, int strengthX, int strengthY)
        {
            var turned = placement.Rotation != 0;
            var bounds = CornerBounds(turned ? corners : corners.Select(point => new MockupPoint(Math.Round(point.X), Math.Round(point.Y))).ToList());
            // Past the print's edges nothing is printed.
            var (left, right) = ((int)Math.Round(from), (int)Math.Round(to));
            if (Intersection(bounds, new MockupPosition(left, curve.Y, right - left, curve.Height)) is not { } piece)
                return null;
            var layer = layerOf(piece);
            if (!IsOnPhoto(layer))
                return null;

            var steps = new List<string>
            {
                $"l_{compositor.LayerToken(placement.OverlayStorageKey)}",
                $"c_scale,w_{bounds.Width},h_{bounds.Height}",
            };
            if (turned)
            {
                steps.Add("e_distort:" + string.Join(':', corners.SelectMany(point => new[]
                {
                    (int)Math.Round(point.X - bounds.X),
                    (int)Math.Round(point.Y - bounds.Y),
                })));
                // The warp can leave the layer larger than the box around its corners.
                steps.Add($"c_crop,g_north_west,x_0,y_0,w_{bounds.Width},h_{bounds.Height}");
            }
            if (piece != bounds)
                steps.Add($"c_crop,g_north_west,x_{piece.X - bounds.X},y_{piece.Y - bounds.Y},w_{piece.Width},h_{piece.Height}");
            steps.Add(Room(layer));
            steps.Add($"l_{mapToken}");
            steps.Add(Crop(layer));
            steps.Add($"e_displace,fl_layer_apply,x_{strengthX},y_{strengthY}");
            return new WrapPiece(layer, steps);
        }

        /// <summary>The steps that draw a piece and lay it on the photo.</summary>
        public IEnumerable<string> Apply(WrapPiece piece) => [.. piece.Steps, .. Laid(piece.Layer)];

        /// <summary>The pieces put together on one layer, the first below the others, and laid on the photo. Null when that layer reaches past it.</summary>
        public List<string>? Joined(WrapPiece first, IReadOnlyList<WrapPiece> others)
        {
            // Room is added around the first one alike on all sides, so it stays in the middle.
            var (x, y, width, height) = first.Layer;
            var sideways = others.Max(other => Math.Max(x - other.Layer.X, other.Layer.X + other.Layer.Width - x - width));
            var upDown = others.Max(other => Math.Max(y - other.Layer.Y, other.Layer.Y + other.Layer.Height - y - height));
            var (addX, addY) = (Math.Max(0, sideways), Math.Max(0, upDown));
            var layer = new MockupPosition(x - addX, y - addY, width + 2 * addX, height + 2 * addY);
            if (!IsOnPhoto(layer))
                return null;

            return
            [
                .. first.Steps,
                Room(layer),
                .. others.SelectMany(other => other.Steps.Append($"fl_layer_apply,g_north_west,x_{other.Layer.X - layer.X},y_{other.Layer.Y - layer.Y}")),
                .. Laid(layer),
            ];
        }

        // Cut to the product and laid on the photo.
        private IEnumerable<string> Laid(MockupPosition layer)
        {
            if (layers.GarmentMaskKey is { } cutKey)
            {
                yield return $"l_{compositor.LayerToken(cutKey)}";
                yield return Crop(layer);
                yield return "fl_cutter,fl_layer_apply,g_north_west";
            }
            yield return $"fl_layer_apply,{(layers.MultiplyDesign ? "e_multiply," : "")}g_north_west,x_{layer.X},y_{layer.Y}";
        }

        // Not c_pad, which first enlarges what has room on all four sides to the size asked for.
        private static string Room(MockupPosition layer) => $"c_lpad,w_{layer.Width},h_{layer.Height},b_transparent";

        private static string Crop(MockupPosition layer) => $"c_crop,g_north_west,x_{layer.X},y_{layer.Y},w_{layer.Width},h_{layer.Height}";

        private bool IsOnPhoto(MockupPosition layer) =>
            MockupCurve.IsWithin(layer, layers.BasePhotoWidthPx ?? 0, layers.BasePhotoHeightPx ?? 0);
    }

    private static MockupPosition? Intersection(MockupPosition first, MockupPosition second)
    {
        var (left, top) = (Math.Max(first.X, second.X), Math.Max(first.Y, second.Y));
        var (right, bottom) = (Math.Min(first.X + first.Width, second.X + second.Width), Math.Min(first.Y + first.Height, second.Y + second.Height));
        return right > left && bottom > top ? new MockupPosition(left, top, right - left, bottom - top) : null;
    }

    // As MockupGeometry.RotateCorners, of a rectangle that is not in whole pixels.
    private static List<MockupPoint> CornersAround(double x, double y, double width, double height, double degrees)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return new (double X, double Y)[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }
            .Select(corner => (X: corner.X * width / 2, Y: corner.Y * height / 2))
            .Select(point => new MockupPoint(x + point.X * cos - point.Y * sin, y + point.X * sin + point.Y * cos))
            .ToList();
    }

    // The curve a design in this area is bent around, when its map is there and the bent design stays on the photo: the
    // map is cropped to the layer, and a crop reaching past the photo would not line up with it.
    private static MockupCurve? CurveFor(MockupPosition area, MockupLayers? layers) =>
        layers is { Curve: { } curve, DisplacementMapKey: not null, BasePhotoWidthPx: > 0 and var width, BasePhotoHeightPx: > 0 and var height }
            && curve.Fits(area, width, height)
                ? curve
                : null;

    /// <summary>The pixel box around a design's four corners, at least one pixel wide and high.</summary>
    internal static MockupPosition CornerBounds(IReadOnlyList<MockupPoint> corners)
    {
        var left = (int)Math.Floor(corners.Min(point => point.X));
        var top = (int)Math.Floor(corners.Min(point => point.Y));
        var right = (int)Math.Ceiling(corners.Max(point => point.X));
        var bottom = (int)Math.Ceiling(corners.Max(point => point.Y));
        return new MockupPosition(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
    }

    /// <summary>
    /// The design's rectangle after fitting it inside the print area and centering it, or
    /// <see langword="null"/> when its size is unknown.
    /// </summary>
    internal static MockupPosition? FitDesign(MockupPosition area, MockupLayers? layers) =>
        FitDesign(area, layers?.DesignWidthPx, layers?.DesignHeightPx);

    internal static MockupPosition? FitDesign(MockupPosition area, int? designWidthPx, int? designHeightPx)
    {
        if (designWidthPx is not > 0 || designHeightPx is not > 0)
            return null;
        var (designWidth, designHeight) = (designWidthPx.Value, designHeightPx.Value);

        var scale = Math.Min((double)area.Width / designWidth, (double)area.Height / designHeight);
        var width = Math.Clamp((int)Math.Round(designWidth * scale), 1, area.Width);
        var height = Math.Clamp((int)Math.Round(designHeight * scale), 1, area.Height);
        return new MockupPosition(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height);
    }

    public string BuildAssetUrl(string baseImageUrl, string storageKey)
    {
        var markerIndex = baseImageUrl.IndexOf(UploadMarker, StringComparison.Ordinal);
        if (markerIndex < 0)
            throw new InvalidOperationException($"'{baseImageUrl}' does not look like a Cloudinary delivery URL (missing '{UploadMarker}').");

        return baseImageUrl[..(markerIndex + UploadMarker.Length)] + CloudinaryPaths.BuildPublicId(_options.Folder, storageKey) + ".png";
    }

    private string LayerToken(string storageKey) =>
        CloudinaryPaths.BuildPublicId(_options.Folder, storageKey).Replace('/', ':');
}
