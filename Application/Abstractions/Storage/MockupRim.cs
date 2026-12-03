namespace APCS.Application.Abstractions.Storage;

/// <summary>
/// The part of a round product between its reference area and its outline on the photo, where what is printed beside the
/// area is seen at a slant. The area alone is drawn as a distant camera sees it; so near the outline the camera's distance
/// shows, and the outline measured on the photo tells it.
/// </summary>
/// <remarks>
/// A print is drawn here in a layer of its own: narrowed as much as the photo narrows it on average, then shifted by
/// what is left, which is little enough for a map of 256 levels to shift it smoothly. Both sides are mirror images.
/// </remarks>
public sealed class MockupRim
{
    // This close to the outline a degree is less than a pixel wide.
    private const double OutlineDegrees = 3;

    private const double FarthestCamera = 200;

    // The map's extreme values, and half a print's last pixel, stay inside the layer.
    private const int LayerMargin = 3;

    private readonly double half;
    private readonly double start;
    private readonly double end;
    private readonly double distance;
    private readonly double scale;
    private readonly double middle;
    private readonly double outer;

    /// <param name="curve">The round product on the photo.</param>
    /// <param name="top">How far its outline is from its middle at the top of the reference area, in the photo's pixels.</param>
    /// <param name="bottom">The same at the bottom of the area.</param>
    public MockupRim(MockupCurve curve, double top, double bottom)
    {
        Curve = curve;
        Top = top;
        Bottom = bottom;
        half = curve.Width / 2.0;
        start = curve.Angle / 2 * Math.PI / 180;
        middle = (top + bottom) / 2;
        distance = CameraDistance(middle / half, start);
        scale = half * (distance - Math.Cos(start)) / Math.Sin(start);
        end = Math.Acos(1 / distance) - OutlineDegrees * Math.PI / 180;
        outer = OffsetOf(end);
        Narrowing = (outer - half) / (end - start);
        var bows = new[] { start, end }.SelectMany(angle => new[] { curve.TopBow, curve.BottomBow }.Select(bow => bow * BowAt(angle))).ToList();
        ShiftDown = (int)Math.Round((bows.Min() + bows.Max()) / 2);
        StrengthY = Math.Max(1, (int)Math.Ceiling((bows.Max() - bows.Min()) / 2) + 1);
        StrengthX = Math.Max(1, (int)Math.Ceiling(LargestShift()));
    }

    public MockupCurve Curve { get; }

    public double Top { get; }

    public double Bottom { get; }

    /// <summary>How many pixels of the layer a radian of the print is wide.</summary>
    public double Narrowing { get; }

    /// <summary>How far down the layer is drawn, the middle of what its rows hang by.</summary>
    public int ShiftDown { get; }

    /// <summary>The largest sideways shift of the map, in pixels.</summary>
    public int StrengthX { get; }

    /// <summary>The largest vertical shift of the map, in pixels.</summary>
    public int StrengthY { get; }

    /// <summary>How far from the middle the layer's print starts and ends, in the photo's pixels.</summary>
    public (double Start, double End) Extent => (half, outer);

    /// <summary>Whether the outline can be that of this cylinder, with room beside the area for something to be seen.</summary>
    public bool IsValid =>
        Curve.IsValid && double.IsFinite(Top) && double.IsFinite(Bottom) && Math.Min(Top, Bottom) >= half * 1.03
        && middle <= half / Math.Sin(start) * 1.1 && end > start + 0.05 && outer > half + 4;

    /// <summary>How far from the middle the layer has a print this many radians around the product, before it is shifted.</summary>
    public double LayerOffsetOf(double angle) => half + (angle - start) * Narrowing;

    /// <summary>The layer a piece of print is shifted in: it needs room around it.</summary>
    public MockupPosition LayerOf(MockupPosition piece) =>
        new(piece.X - StrengthX - LayerMargin, piece.Y + ShiftDown - StrengthY, piece.Width + 2 * (StrengthX + LayerMargin), piece.Height + 2 * StrengthY);

    /// <summary>
    /// Where the layer is read for a pixel of the photo, as shares of the map's strengths from -1 to 1: how far right and
    /// how far down of the pixel.
    /// </summary>
    public (double X, double Y) ReadAt(double x, double y)
    {
        var side = x < Center ? -1 : 1;
        var offset = Math.Abs(x - Center);
        var down = Math.Clamp((y - Curve.Y) / Curve.Height, 0, 1);
        // The outline is wider where the product is nearer to the camera; every row reaches its own.
        var outline = Top + (Bottom - Top) * down;
        var seen = half + (offset - half) / (outline - half) * (middle - half);
        // Beside the area nothing is read, and past the outline nothing is left to read.
        var angle = seen <= half ? start : seen >= outer ? end : AngleAt(seen);
        var read = seen <= half ? offset : seen >= outer ? outer + Math.Max(offset - outline, 0) + 1 : LayerOffsetOf(angle);
        var hangs = (Curve.TopBow + (Curve.BottomBow - Curve.TopBow) * down) * BowAt(angle);
        return (Math.Clamp(side * (read - offset) / StrengthX, -1, 1), Math.Clamp((ShiftDown - hangs) / StrengthY, -1, 1));
    }

    private double Center => Curve.X + Curve.Width / 2.0;

    private double OffsetOf(double angle) => scale * Math.Sin(angle) / (distance - Math.Cos(angle));

    private double AngleAt(double offset)
    {
        var slope = offset / scale;
        return Math.Asin(Math.Min(1, slope * distance / Math.Sqrt(1 + slope * slope))) - Math.Atan(slope);
    }

    private double BowAt(double angle)
    {
        var edge = Math.Cos(start);
        return (Math.Cos(angle) - edge) / (1 - edge) - 0.5;
    }

    private double LargestShift()
    {
        var largest = 1.0;
        foreach (var outline in new[] { Top, Bottom })
        {
            for (var offset = half; offset <= outline; offset++)
            {
                var seen = Math.Min(outer, half + (offset - half) / (outline - half) * (middle - half));
                largest = Math.Max(largest, Math.Abs(LayerOffsetOf(AngleAt(seen)) - offset));
            }
        }
        return largest;
    }

    // How many radii away the camera is for the outline to be this many times as far from the middle as the area's side:
    // the farther, the more of the product is seen beside the area.
    private static double CameraDistance(double outlineShare, double start)
    {
        // Nearer than this the camera would not see all of the area.
        double near = 1 / Math.Cos(start), far = FarthestCamera;
        for (var step = 0; step < 60; step++)
        {
            var tried = (near + far) / 2;
            if ((tried - Math.Cos(start)) / (Math.Sin(start) * Math.Sqrt(tried * tried - 1)) > outlineShare)
                far = tried;
            else
                near = tried;
        }
        return near;
    }
}

/// <summary>A print that wraps around a round product, as one photo of it shows it.</summary>
/// <param name="Part">The part of the print that is on the reference area of the photo's curve.</param>
/// <param name="Rim">What is seen of the rest of the print beside it; null when that could not be measured.</param>
/// <param name="RimMapKey">Storage key of the rim's map.</param>
public sealed record MockupWrap(MockupPrintBox Part, MockupRim? Rim, string? RimMapKey);
