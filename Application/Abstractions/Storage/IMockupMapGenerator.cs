namespace APCS.Application.Abstractions.Storage;

/// <summary>
/// Precomputes the helper images a mock-up template needs for realistic compositing. They are
/// derived once from the template's base photo and stored next to it, so each composite stays a
/// plain delivery URL.
/// </summary>
public interface IMockupMapGenerator
{
    /// <summary>Whether the model that finds the garment is installed; without it no photo can be processed.</summary>
    bool IsAvailable { get; }

    /// <summary>
    /// How the garment's folds shift a print, at the photo's own size: R holds the sideways shift
    /// and G the vertical one, 128 is none. Neutral off the garment.
    /// </summary>
    /// <param name="baseImage">The photo.</param>
    /// <param name="garmentSelection">For a photo of a person, the part that is the garment (see <see cref="GenerateGarmentMask"/>).</param>
    /// <param name="search">What the garment is and what the photo is like; null is a top on any backdrop.</param>
    byte[] GenerateDisplacementMap(byte[] baseImage, byte[]? garmentSelection = null, GarmentSearch? search = null);

    /// <summary>
    /// Separates the garment from a plain background. The PNG's alpha is the garment and its gray
    /// RGB the fabric's shading (white where the garment is brightest). When no garment could be
    /// told apart, the whole photo is the garment.
    /// </summary>
    /// <param name="baseImage">The photo.</param>
    /// <param name="maxOutputSide">Scales the result down to this longest side, for a quick preview.</param>
    /// <param name="garmentSelection">
    /// For a photo of a person: an image the size of the photo (or a scaled copy of it) whose alpha
    /// is the part the seller selected as the garment. The garment is then only that part of the
    /// person, so skin, hair and other clothes are never recolored or printed on.
    /// </param>
    /// <param name="search">What the garment is and what the photo is like; null is a top on any backdrop.</param>
    GarmentMaskResult GenerateGarmentMask(byte[] baseImage, int? maxOutputSide = null, byte[]? garmentSelection = null, GarmentSearch? search = null);

    /// <summary>
    /// The garment a person wears on their upper body (or the bag they carry), found without a click: a PNG whose alpha is the garment,
    /// usable as the garment selection of <see cref="GenerateGarmentMask"/>. <see langword="null"/> when the
    /// clothes model is not installed, or found no such garment.
    /// </summary>
    /// <param name="photo">The photo of a person.</param>
    /// <param name="maxOutputSide">Scales the result down to this longest side.</param>
    /// <param name="search">What the garment is and what the photo is like; null is a top on any backdrop.</param>
    byte[]? GenerateWornGarmentMask(byte[] photo, int? maxOutputSide = null, GarmentSearch? search = null);

    /// <summary>
    /// The garment mask with its edge pulled in by a pixel, for lifting the garment onto another
    /// background: the edge of the plain mask is half garment, half the photo's own background, which
    /// shows as a light line on a dark one. <see langword="null"/> when the mask separated no garment.
    /// </summary>
    /// <param name="garmentMaskPng">A mask made by <see cref="GenerateGarmentMask"/>.</param>
    byte[]? GenerateCutMask(byte[] garmentMaskPng);
}

/// <summary>
/// The garment mask plus what is needed to judge whether recoloring will look right.
/// </summary>
/// <param name="MaskPng">PNG bytes of the mask.</param>
/// <param name="GarmentCoverage">Share of the photo covered by the garment, 0..1.</param>
/// <param name="GarmentLuminance">Average brightness of the garment, 0..1.</param>
/// <param name="WidthPx">Width of the photo as the mask describes it.</param>
/// <param name="HeightPx">Height of the photo as the mask describes it.</param>
public sealed record GarmentMaskResult(
    byte[] MaskPng, double GarmentCoverage, double GarmentLuminance, int WidthPx = 0, int HeightPx = 0);

/// <summary>What a design is printed on in a photo of a person.</summary>
public enum WornGarment
{
    /// <summary>A top worn on the upper body: a t-shirt, a hoodie.</summary>
    UpperBody,

    /// <summary>A bag the person carries, with its face to the camera: a tote bag.</summary>
    Bag,

    /// <summary>A hat on the person's head, its front to the camera: a cap.</summary>
    Hat
}

/// <summary>How the garment on a photo of a person is found.</summary>
/// <param name="Garment">What the garment is.</param>
/// <param name="PlainBackdrop">
/// The photo is on a plain backdrop (as one made with AI in a studio is): the person is found on a smaller copy, which
/// is several times quicker and as good against such a backdrop.
/// </param>
public sealed record GarmentSearch(WornGarment Garment = WornGarment.UpperBody, bool PlainBackdrop = false)
{
    /// <summary>A top, on any backdrop.</summary>
    public static readonly GarmentSearch Default = new();
}

/// <summary>Removes the plain backdrop around generated artwork.</summary>
public interface IDesignBackgroundRemover
{
    /// <summary>
    /// A PNG with the backdrop transparent, or <see langword="null"/> when no clear backdrop was
    /// found (the image should then be used as is).
    /// </summary>
    byte[]? RemoveBackground(byte[] image);
}
