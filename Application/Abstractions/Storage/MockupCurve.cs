namespace APCS.Application.Abstractions.Storage;

/// <summary>
/// A round product (a mug) on a mock-up photo: an upright cylinder a design wraps around. The reference area is where a
/// flat print of <see cref="Angle"/> degrees around the cylinder is seen; what is printed elsewhere on the photo bends as
/// the same cylinder does there.
/// </summary>
/// <remarks>
/// Seen from a little above, a horizontal line on the cylinder hangs lower in the middle than at its ends: by
/// <see cref="TopBow"/> pixels at the top of the area and <see cref="BottomBow"/> at its bottom (below 0 from a little
/// under it). The area's top and bottom are halfway down those bows, so the print is centered on it.
/// </remarks>
/// <param name="X">Left edge of the reference area, in the photo's pixels.</param>
/// <param name="Y">Top of the reference area.</param>
/// <param name="Width">Width of the reference area as it is seen.</param>
/// <param name="Height">Height of the reference area.</param>
/// <param name="Angle">Degrees around the cylinder the reference area covers.</param>
/// <param name="TopBow">How many pixels lower the middle of the top edge is than its ends.</param>
/// <param name="BottomBow">How many pixels lower the middle of the bottom edge is than its ends.</param>
/// <param name="Aspect">
/// The width of what is printed on the reference area over its height, as it is before it is bent: a photo taken from a
/// little above shows it lower than that. 0 when it is not known, and the photo is taken at its word.
/// </param>
public sealed record MockupCurve(int X, int Y, int Width, int Height, double Angle, double TopBow, double BottomBow, double Aspect = 0)
{
    public const double MinimumAngle = 10;

    /// <summary>More than this and the sides of the print are seen so steeply that they smear.</summary>
    public const double MaximumAngle = 150;

    /// <summary>The most a line may hang, as a share of the area's height.</summary>
    public const double MaximumBowShare = 0.35;

    // A little past the reference area, for a design at its very edge. Farther out nothing is bent any more.
    private const double MarginDegrees = 4;

    private double HalfAngle => Angle / 2 * Math.PI / 180;

    private double LimitAngle => Math.Min(HalfAngle + MarginDegrees * Math.PI / 180, 80 * Math.PI / 180);

    private double CenterX => X + Width / 2.0;

    /// <summary>The cylinder's radius in the photo's pixels.</summary>
    public double Radius => Width / 2.0 / Math.Sin(HalfAngle);

    /// <summary>How many pixels high a pixel's width of the unrolled print is seen: below 1 from a little above.</summary>
    public double HeightScale =>
        Aspect > 0 ? Math.Clamp(Aspect * Height / (2 * Radius * HalfAngle), 0.5, 2) : 1;

    /// <summary>Whether the numbers describe a cylinder a design can be bent around.</summary>
    public bool IsValid =>
        Width > 0 && Height > 0 && double.IsFinite(Angle) && double.IsFinite(Aspect) && Aspect >= 0 && Angle is >= MinimumAngle and <= MaximumAngle
        && double.IsFinite(TopBow) && double.IsFinite(BottomBow)
        && Math.Abs(TopBow) <= Height * MaximumBowShare && Math.Abs(BottomBow) <= Height * MaximumBowShare;

    /// <summary>
    /// Where a point of the photo is on the unrolled print, at the scale the cylinder has where it faces the camera.
    /// </summary>
    public double FlatX(double x)
    {
        var limit = Math.Sin(LimitAngle);
        var offset = Math.Clamp((x - CenterX) / Radius, -limit, limit);
        // Past the limit the print goes on straight, so nothing folds back over itself.
        return CenterX + Radius * Math.Asin(offset) + (x - CenterX - Radius * offset);
    }

    /// <summary>The rectangle an area of the photo is on the unrolled print: wider than it is seen.</summary>
    public MockupPosition Flatten(MockupPosition area)
    {
        var left = (int)Math.Round(FlatX(area.X));
        var right = (int)Math.Round(FlatX(area.X + area.Width));
        return new MockupPosition(left, area.Y, Math.Max(1, right - left), area.Height);
    }

    /// <summary>
    /// An area of the photo on the unrolled print, with the height it has there: as wide as <see cref="Flatten"/> makes
    /// it, and higher than it is seen by <see cref="HeightScale"/>.
    /// </summary>
    public MockupPosition Unroll(MockupPosition area)
    {
        var flat = Flatten(area);
        return flat with { Y = (int)Math.Round(flat.Y / HeightScale), Height = Math.Max(1, (int)Math.Round(flat.Height / HeightScale)) };
    }

    /// <summary>How far right of a photo pixel the print it shows lies before it is bent.</summary>
    public double ShiftX(double x) => FlatX(x) - x;

    /// <summary>How far down the bend moves what is printed at a photo pixel (up when below 0).</summary>
    public double ShiftY(double x, double y) => LineBowAt(y) * BowAt(x);

    /// <summary>How many pixels lower the middle of the line at this height is than its ends.</summary>
    public double LineBowAt(double y) => TopBow + (BottomBow - TopBow) * Math.Clamp((y - Y) / Height, 0, 1);

    /// <summary>The share of its bow a line has at this point: 0.5 in the middle of the area, -0.5 at its two ends.</summary>
    public double BowAt(double x)
    {
        var limit = LimitAngle;
        var offset = Math.Clamp((x - CenterX) / Radius, -Math.Sin(limit), Math.Sin(limit));
        var edge = Math.Cos(HalfAngle);
        return (Math.Sqrt(1 - offset * offset) - edge) / (1 - edge) - 0.5;
    }

    /// <summary>The largest sideways shift of the displacement map, in pixels: what its extreme values stand for.</summary>
    public int StrengthX => Math.Max(1, (int)Math.Ceiling(Radius * (LimitAngle - Math.Sin(LimitAngle))));

    /// <summary>The largest vertical shift of the displacement map, in pixels.</summary>
    public int StrengthY
    {
        get
        {
            var edge = Math.Abs(BowAt(CenterX + Radius * Math.Sin(LimitAngle)));
            return Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(TopBow), Math.Abs(BottomBow)) * Math.Max(0.5, edge)));
        }
    }

    /// <summary>
    /// The layer a design fitted into <paramref name="design"/> (on the unrolled print) is bent in: it needs room above
    /// and below for the bow.
    /// </summary>
    public MockupPosition LayerOf(MockupPosition design) =>
        new(design.X, design.Y - StrengthY, design.Width, design.Height + 2 * StrengthY);

    /// <summary>Whether a design filling <paramref name="area"/> can be bent on a photo of this size.</summary>
    public bool Fits(MockupPosition area, int photoWidth, int photoHeight) => IsWithin(LayerOf(Flatten(area)), photoWidth, photoHeight);

    /// <summary>Whether a layer lies on a photo of this size, as a map cropped to it has to.</summary>
    public static bool IsWithin(MockupPosition layer, int photoWidth, int photoHeight) =>
        layer.X >= 0 && layer.Y >= 0 && layer.X + layer.Width <= photoWidth && layer.Y + layer.Height <= photoHeight;

    /// <summary>The same roundness around another area: its bows keep their share of the width.</summary>
    public MockupCurve Around(MockupPosition area)
    {
        var scale = (double)area.Width / Width;
        return this with { X = area.X, Y = area.Y, Width = area.Width, Height = area.Height, TopBow = TopBow * scale, BottomBow = BottomBow * scale, Aspect = Aspect * scale * Height / area.Height };
    }
}

/// <summary>
/// The part of a product's print area a template shows, as shares of its width and height: a mug's photo shows one side
/// of a print that wraps around it.
/// </summary>
public sealed record MockupPrintBox(double X, double Y, double Width, double Height)
{
    public bool IsValid =>
        X >= 0 && Y >= 0 && Width > 0 && Height > 0 && X + Width <= 1.0001 && Y + Height <= 1.0001;
}

/// <summary>How round the product on an uploaded photo is, set by whoever adds the photo.</summary>
/// <param name="Angle">Degrees around the product the print area covers; 0 for a flat product.</param>
/// <param name="Bow">How much lower the middle of a line around the product is than its ends, as a share of the print area's width.</param>
public sealed record MockupRoundness(double Angle, double Bow)
{
    /// <summary>The curve around a print area, or null for a flat product.</summary>
    public MockupCurve? Around(MockupPosition area) =>
        Angle <= 0 ? null : new MockupCurve(area.X, area.Y, area.Width, area.Height, Angle, Bow * area.Width, Bow * area.Width);
}
