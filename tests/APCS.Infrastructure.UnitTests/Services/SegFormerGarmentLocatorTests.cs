using APCS.Infrastructure.Services;
using FluentAssertions;
using SixLabors.ImageSharp.PixelFormats;

namespace APCS.Infrastructure.UnitTests.Services;

[TestClass]
public sealed class SegFormerGarmentLocatorTests
{
    [TestMethod]
    public void Box_GarmentBlock_ReturnsItsBoxAsShares()
    {
        var mask = Mask(100, 200, (20, 60, 80, 140));

        var box = SegFormerGarmentLocator.Box(mask, 100, 200);

        box.Should().NotBeNull();
        box!.X.Should().BeApproximately(0.2, 0.011);
        box.Y.Should().BeApproximately(0.3, 0.011);
        box.Width.Should().BeApproximately(0.6, 0.021);
        box.Height.Should().BeApproximately(0.4, 0.021);
    }

    [TestMethod]
    public void Box_StrayPatchFarFromGarment_DoesNotStretchBox()
    {
        var mask = Mask(100, 200, (20, 60, 80, 140));
        mask[2 * 100 + 98] = 255;

        var box = SegFormerGarmentLocator.Box(mask, 100, 200);

        box.Should().NotBeNull();
        (box!.X + box.Width).Should().BeLessThan(0.82);
        box.Y.Should().BeGreaterThan(0.29);
    }

    [TestMethod]
    public void Box_TooLittleGarment_ReturnsNull()
    {
        var mask = Mask(100, 200, (10, 10, 12, 12));

        SegFormerGarmentLocator.Box(mask, 100, 200).Should().BeNull();
    }

    [TestMethod]
    public void Box_NoMask_ReturnsNull()
    {
        SegFormerGarmentLocator.Box(null, 100, 200).Should().BeNull();
    }

    private static readonly Rgba32 Fabric = new(35, 36, 36);
    private static readonly Rgba32 Background = new(255, 255, 255);
    private static readonly Rgba32 Ink = new(240, 240, 240);

    [TestMethod]
    public void PrintBox_LightLogoOnDarkShirt_ReturnsTheLogoBox()
    {
        var (mask, colors) = Shirt(100, 100, (10, 5, 90, 98));
        Paint(colors, 100, (30, 45, 70, 65), Ink);

        var box = SegFormerGarmentLocator.PrintBox(mask, colors, 100, 100);

        box.Should().NotBeNull();
        box!.X.Should().BeApproximately(0.3, 0.011);
        box.Y.Should().BeApproximately(0.45, 0.011);
        box.Width.Should().BeApproximately(0.4, 0.021);
        box.Height.Should().BeApproximately(0.2, 0.021);
    }

    [TestMethod]
    public void PrintBox_WhiteBackgroundAroundTheShirt_IsNotPrint()
    {
        // The white studio around the garment is outside the mask, so only the logo counts, not the whole frame.
        var (mask, colors) = Shirt(100, 100, (20, 10, 80, 95));
        Paint(colors, 100, (40, 50, 60, 60), Ink);

        var box = SegFormerGarmentLocator.PrintBox(mask, colors, 100, 100);

        box.Should().NotBeNull();
        box!.X.Should().BeApproximately(0.4, 0.011);
        box.Width.Should().BeApproximately(0.2, 0.021);
    }

    [TestMethod]
    public void PrintBox_ScatteredHighlightsOnTheFabric_DoNotStretchTheBox()
    {
        var (mask, colors) = Shirt(100, 100, (10, 5, 90, 98));
        Paint(colors, 100, (30, 45, 70, 65), Ink);
        foreach (var (x, y) in new[] { (12, 8), (85, 90), (15, 92), (88, 10) })
            colors[y * 100 + x] = new Rgba32(140, 140, 140);

        var box = SegFormerGarmentLocator.PrintBox(mask, colors, 100, 100);

        box.Should().NotBeNull();
        box!.X.Should().BeGreaterThan(0.25);
        (box.X + box.Width).Should().BeLessThan(0.75);
        box.Y.Should().BeGreaterThan(0.4);
        (box.Y + box.Height).Should().BeLessThan(0.7);
    }

    [TestMethod]
    public void PrintBox_PlainShirt_ReturnsNull()
    {
        var (mask, colors) = Shirt(100, 100, (10, 5, 90, 98));

        SegFormerGarmentLocator.PrintBox(mask, colors, 100, 100).Should().BeNull();
    }

    [TestMethod]
    public void PrintBox_NoMask_ReturnsNull() =>
        SegFormerGarmentLocator.PrintBox(null, new Rgba32[100 * 100], 100, 100).Should().BeNull();

    private static (byte[] Mask, Rgba32[] Colors) Shirt(int width, int height, (int Left, int Top, int Right, int Bottom) garment)
    {
        var colors = Enumerable.Repeat(Background, width * height).ToArray();
        Paint(colors, width, garment, Fabric);
        return (Mask(width, height, garment), colors);
    }

    private static void Paint(Rgba32[] colors, int width, (int Left, int Top, int Right, int Bottom) area, Rgba32 color)
    {
        for (var y = area.Top; y < area.Bottom; y++)
            for (var x = area.Left; x < area.Right; x++)
                colors[y * width + x] = color;
    }

    private static byte[] Mask(int width, int height, (int Left, int Top, int Right, int Bottom) garment)
    {
        var mask = new byte[width * height];
        for (var y = garment.Top; y < garment.Bottom; y++)
            for (var x = garment.Left; x < garment.Right; x++)
                mask[y * width + x] = 230;
        return mask;
    }
}
