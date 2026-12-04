using APCS.Application.Abstractions.Commerce;
using APCS.Application.Abstractions.Storage;
using APCS.Infrastructure.Services;
using FluentAssertions;
using Moq;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;

namespace APCS.Infrastructure.UnitTests.Services;

[TestClass]
public sealed class PrintifyMockupCalibratorTests
{
    private static readonly Rgb24 Backdrop = new(210, 205, 200);
    private static readonly Rgb24 Shirt = new(245, 245, 245);
    private static readonly Rgb24 Magenta = new(250, 10, 245);

    private static PrintifyMockupCalibrator Calibrator() => new(new Mock<IHttpClientFactory>().Object);

    // A shirt-colored photo with a print area at (500, 400) 600 x 800; the sheet photo shows it magenta with a cross.
    private static byte[] Photo(int size = 1600, bool sheet = false, Rgb24? backdrop = null, Rgb24? fabric = null, Rgb24? print = null)
    {
        using var image = new Image<Rgb24>(size, size, backdrop ?? Backdrop);
        for (var y = 300; y < Math.Min(size, 1300); y++)
            for (var x = 400; x < Math.Min(size, 1200); x++)
                image[x, y] = fabric ?? Shirt;
        if (sheet)
        {
            for (var y = 400; y < 1200 && y < size; y++)
                for (var x = 500; x < 1100 && x < size; x++)
                    image[x, y] = Math.Abs(x - 800) < 5 || Math.Abs(y - 800) < 5 ? new Rgb24(0, 0, 0) : print ?? Magenta;
        }
        using var stream = new MemoryStream();
        image.Save(stream, new PngEncoder());
        return stream.ToArray();
    }

    [TestMethod]
    public void DetectPrintArea_FindsTheMagentaRectangle()
    {
        var result = Calibrator().DetectPrintArea(Photo(sheet: true), Photo());

        result.Found.Should().BeTrue(result.Problem);
        result.Area.Should().Be(new PrintAreaOnPhoto(500, 400, 600, 800));
        (result.Width, result.Height).Should().Be((1600, 1600));
    }

    [TestMethod]
    public void DetectPrintArea_OnNaturalCanvas_FindsTheSheetTintedByTheFabric()
    {
        var canvas = new Rgb24(218, 205, 180);

        var result = Calibrator().DetectPrintArea(Photo(sheet: true, fabric: canvas, print: new Rgb24(200, 8, 160)), Photo(fabric: canvas));

        result.Area.Should().Be(new PrintAreaOnPhoto(500, 400, 600, 800), result.Problem);
    }

    // ---- A round product: the sheet printed as a strip around it ----

    private static readonly MockupCurve Mug = new(500, 400, 600, 800, 110, 20, 30);

    // The strip bent around the mug, turned so many degrees to the right of the camera.
    private static byte[] MugPhoto(bool sheet, double turn = 0, MockupCurve? curve = null, int tilt = 0)
    {
        curve ??= Mug;
        using var image = new Image<Rgb24>(1600, 1600, Backdrop);
        for (var y = 300; y < 1300; y++)
            for (var x = 400; x < 1200; x++)
                image[x, y] = Shirt;
        if (sheet)
        {
            for (var y = 300; y < 1300; y++)
            {
                for (var x = 300; x < 1300; x++)
                {
                    var seen = (x + 0.5 - curve.X - curve.Width / 2.0) / curve.Radius;
                    if (Math.Abs(seen) >= 1) continue;
                    var across = (Math.Asin(seen) * 180 / Math.PI - turn) / curve.Angle + 0.5;
                    if (across is < 0 or >= 1) continue;
                    var down = (y + 0.5 - curve.ShiftY(x + 0.5, y + 0.5) - curve.Y - tilt * across) / curve.Height;
                    if (down is < 0 or >= 1) continue;
                    image[x, y] = Math.Abs(across - 0.5) < 0.006 || Math.Abs(down - 0.5) < 0.004 ? new Rgb24(0, 0, 0) : Magenta;
                }
            }
        }
        using var stream = new MemoryStream();
        image.Save(stream, new PngEncoder());
        return stream.ToArray();
    }

    [TestMethod]
    [DataRow(20, 30)]
    [DataRow(0, 0)]
    [DataRow(60, 80)]
    [DataRow(-15, -10, DisplayName = "Seen from a little below")]
    public void DetectCurvedArea_FindsTheStripAndHowItsEdgesBow(int topBow, int bottomBow)
    {
        var curve = Mug with { TopBow = topBow, BottomBow = bottomBow };

        var result = Calibrator().DetectCurvedArea(MugPhoto(sheet: true, curve: curve), MugPhoto(sheet: false), 110);

        result.Found.Should().BeTrue(result.Problem);
        (result.Area!.X, result.Area.Width).Should().Be((500, 600));
        result.Area.Y.Should().BeCloseTo(400, 2);
        result.Area.Height.Should().BeCloseTo(800, 4);
        result.TopBow.Should().BeApproximately(topBow, 2);
        result.BottomBow.Should().BeApproximately(bottomBow, 2);
        result.Turn.Should().BeApproximately(0, 1);
    }

    [TestMethod]
    [DataRow(15)]
    [DataRow(-25)]
    public void DetectCurvedArea_StripSeenFromTheSide_IsRefused_ButTellsHowFarItIsTurned(int turn)
    {
        var flat = Mug with { TopBow = 0, BottomBow = 0 };

        var result = Calibrator().DetectCurvedArea(MugPhoto(sheet: true, turn: turn, curve: flat), MugPhoto(sheet: false), 110);

        result.Problem.Should().Contain("faces away");
        result.Turn.Should().BeApproximately(turn, 2);
    }

    // A glossy mug under a studio light: a bright upright reflection and a shadow at its side, on the bare photo and the print.
    private static byte[] Glossy(byte[] photo, int reflectionAt, double strength)
    {
        using var image = Image.Load<Rgb24>(photo);
        for (var y = 300; y < 1300; y++)
        {
            for (var x = 400; x < 1200; x++)
            {
                var pixel = image[x, y];
                var gleam = Math.Max(0, 1 - Math.Abs(x - reflectionAt) / 45.0);
                var shade = x > 1000 ? 0.6 : 0.95;
                byte Lit(byte value) => (byte)Math.Clamp(value * shade + 255 * gleam * strength, 0, 255);
                image[x, y] = new Rgb24(Lit(pixel.R), Lit(pixel.G), Lit(pixel.B));
            }
        }
        using var stream = new MemoryStream();
        image.Save(stream, new PngEncoder());
        return stream.ToArray();
    }

    [TestMethod]
    [DataRow(650, 0.95)]
    [DataRow(800, 0.4, DisplayName = "Over the cross, which still shows through it")]
    [DataRow(960, 0.95)]
    public void DetectCurvedArea_GlossyMug_IsReadThroughItsReflection(int reflectionAt, double strength)
    {
        var result = Calibrator().DetectCurvedArea(Glossy(MugPhoto(sheet: true), reflectionAt, strength), Glossy(MugPhoto(sheet: false), reflectionAt, strength), 110);

        result.Found.Should().BeTrue(result.Problem);
        result.Area!.X.Should().BeCloseTo(500, 6);
        result.Area.Width.Should().BeCloseTo(600, 12);
        result.TopBow.Should().BeApproximately(20, 4);
        result.Turn.Should().BeApproximately(0, 2);
    }

    [TestMethod]
    public void DetectCurvedArea_SomethingPinkAlreadyOnThePhoto_IsNotThePrint()
    {
        PrintifyMockupCalibrator.IsTintedMagenta(new Rgb24(220, 90, 200), new Rgb24(222, 92, 201)).Should().BeFalse();
        PrintifyMockupCalibrator.IsTintedMagenta(new Rgb24(255, 170, 255), new Rgb24(255, 255, 255)).Should().BeTrue();
        PrintifyMockupCalibrator.IsTintedMagenta(new Rgb24(95, 4, 95), new Rgb24(100, 100, 100)).Should().BeTrue();
    }

    [TestMethod]
    public void DetectCurvedArea_TiltedMug_IsRefused() =>
        Calibrator().DetectCurvedArea(MugPhoto(sheet: true, tilt: 90), MugPhoto(sheet: false), 110).Problem.Should().Contain("tilted");

    [TestMethod]
    public void DetectCurvedArea_NoPrint_IsRefused() =>
        Calibrator().DetectCurvedArea(MugPhoto(sheet: false), MugPhoto(sheet: false), 110).Problem.Should().Contain("does not show");

    [TestMethod]
    public void DetectPrintArea_PhotosOfDifferentSizes_AreRefused() =>
        Calibrator().DetectPrintArea(Photo(sheet: true), Photo(size: 1700)).Problem.Should().Contain("not the same size");

    [TestMethod]
    public void DetectPrintArea_SmallPhoto_IsRefused() =>
        Calibrator().DetectPrintArea(Photo(size: 1200, sheet: true), Photo(size: 1200)).Problem.Should().Contain("at least 1500");

    [TestMethod]
    public void DetectPrintArea_NoMagenta_IsRefused() =>
        Calibrator().DetectPrintArea(Photo(), Photo()).Problem.Should().Contain("does not show");

    [TestMethod]
    public void DetectPrintArea_BarePhotoStillMagenta_IsRefused() =>
        Calibrator().DetectPrintArea(Photo(sheet: true), Photo(sheet: true)).Problem.Should().Contain("still shows");

    [TestMethod]
    public void DetectPrintArea_PhotosFramedDifferently_AreRefused() =>
        Calibrator().DetectPrintArea(Photo(sheet: true), Photo(backdrop: new Rgb24(120, 140, 160))).Problem.Should().Contain("framed differently");

    [TestMethod]
    public void MeasureFabric_GivesTheColorThatRecolorsTheWhitePhotoToPrintifys()
    {
        var area = new PrintAreaOnPhoto(500, 400, 600, 800);

        var result = Calibrator().MeasureFabric(Photo(fabric: new Rgb24(100, 50, 25)), Photo(fabric: new Rgb24(200, 200, 200)), area);

        result.Should().Be(new FabricMeasurement("#643219", "#804020"));
    }

    [TestMethod]
    public void PhotoUrl_IsWhereThePhotoIsDownloadedFrom_OnPrintifyOnly()
    {
        var calibrator = new PrintifyMockupCalibrator(new Mock<IHttpClientFactory>().Object);

        calibrator.PhotoUrl("https://images-api.printify.com/mockup/abc/123/456/x.jpg?camera_label=front&s=400")
            .Should().Be("https://images-api.printify.com/mockup/abc/123/456/x.jpg?camera_label=front&s=2048");
        calibrator.PhotoUrl("https://evil.example.com/mockup/abc/123/456/x.jpg").Should().BeNull();
    }

    [TestMethod]
    public void MockupUrl_OnlyPrintifyMockups_At2048()
    {
        PrintifyMockupCalibrator.MockupUrl("https://images.printify.com/mockup/abc/123/456/x.jpg?camera_label=front&s=400")!.ToString()
            .Should().Be("https://images.printify.com/mockup/abc/123/456/x.jpg?camera_label=front&s=2048");
        PrintifyMockupCalibrator.MockupUrl("https://images-api.printify.com/mockup/abc/123/456/x.jpg?camera_label=front")!.ToString()
            .Should().Be("https://images-api.printify.com/mockup/abc/123/456/x.jpg?camera_label=front&s=2048");
        PrintifyMockupCalibrator.MockupUrl("http://images.printify.com/mockup/abc/123/456/x.jpg").Should().BeNull();
        PrintifyMockupCalibrator.MockupUrl("https://images-api.printify.com.evil.example/mockup/x.jpg").Should().BeNull();
        PrintifyMockupCalibrator.MockupUrl("https://evil.example.com/mockup/abc/123/456/x.jpg").Should().BeNull();
        PrintifyMockupCalibrator.MockupUrl("https://images.printify.com/other/x.jpg").Should().BeNull();
        PrintifyMockupCalibrator.MockupUrl("https://images.printify.com:8443/mockup/x.jpg").Should().BeNull();
    }

    [TestMethod]
    public async Task DownloadMockupAsync_AnotherHost_IsNeverRequested()
    {
        var clients = new Mock<IHttpClientFactory>(MockBehavior.Strict);

        var act = () => new PrintifyMockupCalibrator(clients.Object).DownloadMockupAsync("https://169.254.169.254/latest", CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
        clients.VerifyNoOtherCalls();
    }

    [TestMethod]
    public void Sheets_AreTheEmbeddedCalibrationAndBlankFiles()
    {
        var (calibration, blank) = Calibrator().Sheets();

        Image.Identify(calibration).Size.Should().Be(new Size(1200, 3600));
        Image.Identify(blank).Size.Should().Be(new Size(1200, 1200));
    }
}
