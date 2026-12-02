using System.Net;
using APCS.Application.Abstractions.Storage;
using APCS.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Moq;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace APCS.Infrastructure.UnitTests.Services;

[TestClass]
public sealed class MockupMapServiceTests
{
    public TestContext TestContext { get; set; } = null!;

    private const string MaskUrl = "https://res.cloudinary.com/demo/image/upload/v1/mockup-templates/t-1-mask.png";
    private const string PhotoUrl = "https://res.cloudinary.com/demo/image/upload/v1/mockup-templates/t-1.avif";

    private static readonly GarmentSearch Plain = new(PlainBackdrop: true);
    private readonly Mock<IMockupMapGenerator> _generator = new(MockBehavior.Strict);
    private readonly Mock<IPublicImageService> _images = new();
    private readonly FakeHandler _http = new();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());

    private MockupMapService CreateService()
    {
        var clients = new Mock<IHttpClientFactory>();
        clients.Setup(x => x.CreateClient(MockupMapService.HttpClientName)).Returns(() => new HttpClient(_http, disposeHandler: false));
        return new MockupMapService(clients.Object, _generator.Object, _images.Object, _cache);
    }

    [TestCleanup]
    public void Cleanup() => _cache.Dispose();

    // A transparent picture with an opaque box for each garment, given as (left, top, right, bottom) in pixels.
    private static byte[] Mask(int width, int height, params (int Left, int Top, int Right, int Bottom)[] garments)
    {
        using var image = new Image<Rgba32>(width, height, new Rgba32(0, 0, 0, 0));
        foreach (var (left, top, right, bottom) in garments)
            for (var y = top; y < bottom; y++)
                for (var x = left; x < right; x++)
                    image[x, y] = new Rgba32(255, 255, 255, 255);
        return Png(image);
    }

    private static byte[] Photo(int width, int height, Rgba32 color)
    {
        using var image = new Image<Rgba32>(width, height, color);
        return Png(image);
    }

    private static byte[] Png(Image<Rgba32> image)
    {
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    private static GarmentMaskResult Garment(byte[] png) => new(png, 0.4, 0.8, 100, 120);

    [TestMethod]
    public void IsAvailable_IsTheGenerators()
    {
        _generator.SetupGet(x => x.IsAvailable).Returns(true);

        CreateService().IsAvailable.Should().BeTrue();
    }

    // ---- The edges of a round product, and its print ----

    private static readonly MockupCurve Mug = new(632, 627, 746, 935, 88, 28.09, 56.17, 0.8543);

    // A mug 998 pixels wide at the top of its print and 956 at the bottom, with a handle on the right.
    private static byte[] MugMask()
    {
        using var image = new Image<Rgba32>(2048, 2048, new Rgba32(0, 0, 0, 0));
        for (var y = 500; y < 1700; y++)
        {
            var reach = 499 - 21 * (y - 627) / 935.0;
            for (var x = (int)(1005 - reach); x < 1005 + reach + (y is > 900 and < 1300 ? 200 : 0); x++)
                image[x, y] = new Rgba32(255, 255, 255, 255);
        }
        return Png(image);
    }

    [TestMethod]
    public async Task MakeRimAsync_MeasuresTheOutlineOnTheSideWithoutTheHandle_AndStoresItsMap()
    {
        _http.Respond(MaskUrl, MugMask());
        byte[]? stored = null;
        _images.Setup(x => x.UploadImageAsync(It.IsAny<UploadFileDto>(), "t-1-rim", It.IsAny<CancellationToken>()))
            .Callback((UploadFileDto file, string _, CancellationToken _) =>
            {
                using var copy = new MemoryStream();
                file.Content.CopyTo(copy);
                stored = copy.ToArray();
            });

        var rim = await CreateService().MakeRimAsync(MaskUrl, Mug, "t-1-rim", TestContext.CancellationToken);

        rim!.Top.Should().BeApproximately(499, 2);
        rim.Bottom.Should().BeApproximately(478, 2);
        using var map = Image.Load<Rgb24>(stored!);
        (map.Width, map.Height).Should().Be((2048, 2048));
        // Nothing is shifted sideways where the reference area is, and both edges are mirror images.
        map[1005, 1000].R.Should().BeInRange(127, 128);
        (map[1005 + 450, 1000].R + map[1004 - 450, 1000].R).Should().BeInRange(254, 256);
        map[1005 + 450, 1000].R.Should().NotBe(128);
    }

    [TestMethod]
    [DataRow(false, DisplayName = "Nothing that could be a mug's outline")]
    [DataRow(true, DisplayName = "A curve that is not on the photo")]
    public async Task MakeRimAsync_WithoutAnOutline_StoresNothing(bool offPhoto)
    {
        _http.Respond(MaskUrl, Mask(2048, 2048, (100, 100, 2000, 2000)));

        (await CreateService().MakeRimAsync(MaskUrl, offPhoto ? Mug with { Y = 1500 } : Mug, "t-1-rim", TestContext.CancellationToken)).Should().BeNull();
        _images.VerifyNoOtherCalls();
    }

    [TestMethod]
    public void DrawSheet_LaysEachCopyWhereItIs()
    {
        var design = Photo(10, 10, new Rgba32(200, 0, 0, 255));

        using var sheet = Image.Load<Rgba32>(MockupMapService.DrawSheet(design, 100, 60, (_, _) =>
            [(20, 30, 20, 20, 0), (100, 30, 20, 20, 0), (60, 30, 20, 20, 45), (300, 300, 20, 20, 0)]));

        (sheet.Width, sheet.Height).Should().Be((100, 60));
        sheet[20, 30].Should().Be(new Rgba32(200, 0, 0, 255));
        sheet[40, 30].A.Should().Be(0);
        // Half of it is past the edge.
        sheet[95, 30].A.Should().Be(255);
        // Turned by 45 degrees it reaches farther sideways and not into its corners.
        sheet[72, 30].A.Should().BeGreaterThan(200);
        sheet[69, 39].A.Should().BeLessThan(50);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task EnsureWrapSheetAsync_MakesItOnce(bool stored)
    {
        const string design = "https://res.cloudinary.com/demo/image/upload/v1/design-images/d.png";
        const string sheet = "https://res.cloudinary.com/demo/image/upload/design-images/d-wrap-1.png";
        _http.Respond(design, Photo(10, 10, new Rgba32(200, 0, 0, 255)));
        if (stored)
            _http.Respond(sheet, [1], HttpMethod.Head);
        var service = CreateService();

        await service.EnsureWrapSheetAsync(design, sheet, "d-wrap-1", 100, 60, (_, _) => [(50, 30, 20, 20, 0)], TestContext.CancellationToken);
        await service.EnsureWrapSheetAsync(design, sheet, "d-wrap-1", 100, 60, (_, _) => [(50, 30, 20, 20, 0)], TestContext.CancellationToken);

        _images.Verify(x => x.UploadImageAsync(It.IsAny<UploadFileDto>(), "d-wrap-1", It.IsAny<CancellationToken>()), Times.Exactly(stored ? 0 : 1));
    }

    [TestMethod]
    public async Task PrepareAsync_FullSize_MakesTheMaskTheMapAndTheCutMask()
    {
        var photo = new byte[] { 1 };
        _generator.Setup(x => x.GenerateGarmentMask(photo, null, null, null)).Returns(Garment([2]));
        _generator.Setup(x => x.GenerateDisplacementMap(photo, null, null)).Returns([3]);
        _generator.Setup(x => x.GenerateCutMask(It.Is<byte[]>(m => m[0] == 2))).Returns([4]);

        var prepared = await CreateService().PrepareAsync(photo);

        prepared.MaskPng.Should().Equal(2);
        prepared.DisplacementPng.Should().Equal(3);
        prepared.CutMaskPng.Should().Equal(4);
        prepared.Stats.Should().Be(new GarmentMaskStats(0.4, 0.8));
        prepared.WidthPx.Should().Be(100);
    }

    [TestMethod]
    public async Task PrepareRoundAsync_MakesNoMapOfFolds()
    {
        var photo = new byte[] { 1 };
        _generator.Setup(x => x.GenerateGarmentMask(photo, null, null, null)).Returns(Garment([2]));
        _generator.Setup(x => x.GenerateCutMask(It.Is<byte[]>(m => m[0] == 2))).Returns([4]);

        var prepared = await CreateService().PrepareRoundAsync(photo, CancellationToken.None);

        prepared.DisplacementPng.Should().BeNull();
        prepared.Should().BeEquivalentTo(new { MaskPng = new byte[] { 2 }, CutMaskPng = new byte[] { 4 }, Stats = new GarmentMaskStats(0.4, 0.8), WidthPx = 100, HeightPx = 120 });
    }

    [TestMethod]
    public async Task PrepareAheadAsync_IsTakenWhenTheSamePhotoIsPrepared_TheSameWay()
    {
        _generator.Setup(x => x.GenerateGarmentMask(It.IsAny<byte[]>(), null, null, null)).Returns(Garment([2]));
        _generator.Setup(x => x.GenerateDisplacementMap(It.IsAny<byte[]>(), null, null)).Returns([3]);
        _generator.Setup(x => x.GenerateCutMask(It.IsAny<byte[]>())).Returns([4]);

        await CreateService().PrepareAheadAsync([1], round: true, CancellationToken.None);
        await CreateService().PrepareAheadAsync([1], round: true, CancellationToken.None);
        var round = await CreateService().PrepareRoundAsync([1], CancellationToken.None);
        _generator.Verify(x => x.GenerateGarmentMask(It.IsAny<byte[]>(), null, null, null), Times.Once);

        var flat = await CreateService().PrepareAsync([1], cancellationToken: CancellationToken.None);
        await CreateService().PrepareRoundAsync([9], CancellationToken.None);
        _generator.Verify(x => x.GenerateGarmentMask(It.IsAny<byte[]>(), null, null, null), Times.Exactly(3));
        (round.DisplacementPng, flat.DisplacementPng!.Single()).Should().Be((null, (byte)3));
    }

    [TestMethod]
    public async Task PrepareRoundAsync_PhotoStillBeingPreparedAhead_WaitsForIt()
    {
        using var go = new ManualResetEventSlim();
        _generator.Setup(x => x.GenerateGarmentMask(It.IsAny<byte[]>(), null, null, null)).Returns(() =>
        {
            go.Wait(TimeSpan.FromSeconds(10), CancellationToken.None);
            return Garment([2]);
        });
        _generator.Setup(x => x.GenerateCutMask(It.IsAny<byte[]>())).Returns([4]);

        var ahead = CreateService().PrepareAheadAsync([1], round: true, CancellationToken.None);
        var saving = CreateService().PrepareRoundAsync([1], CancellationToken.None);
        saving.IsCompleted.Should().BeFalse();
        go.Set();

        (await saving).MaskPng.Should().Equal(2);
        await ahead;
        _generator.Verify(x => x.GenerateGarmentMask(It.IsAny<byte[]>(), null, null, null), Times.Once);
    }

    [TestMethod]
    public async Task PrepareAheadAsync_ThatFails_IsNotKept()
    {
        _generator.SetupSequence(x => x.GenerateGarmentMask(It.IsAny<byte[]>(), null, null, null))
            .Throws(new InvalidOperationException("The model failed")).Returns(Garment([2]));
        _generator.Setup(x => x.GenerateCutMask(It.IsAny<byte[]>())).Returns([4]);

        var ahead = async () => await CreateService().PrepareAheadAsync([1], round: true, CancellationToken.None);

        await ahead.Should().ThrowAsync<InvalidOperationException>();
        (await CreateService().PrepareRoundAsync([1], CancellationToken.None)).MaskPng.Should().Equal(2);
    }

    [TestMethod]
    public async Task KeepPhoto_IsDownloadedFromMemory()
    {
        CreateService().KeepPhoto(PhotoUrl, [5, 6]);

        (await CreateService().DownloadAsync(PhotoUrl, CancellationToken.None)).Should().Equal(5, 6);
    }

    [TestMethod]
    public void CurveMap_HoldsTheShiftsOfEveryPixel()
    {
        var curve = new MockupCurve(60, 50, 90, 110, 88, 12.3, 20.7, 0.64);
        using var map = Image.Load<Rgb24>(CreateService().CurveMap(curve, 210, 220));

        static byte Level(double share) => (byte)Math.Clamp(Math.Round(127.5 + 127.5 * share), 0, 255);
        for (var y = 0; y < 220; y++)
            for (var x = 0; x < 210; x++)
                map[x, y].Should().Be(new Rgb24(Level(curve.ShiftX(x + 0.5) / curve.StrengthX), Level(-curve.ShiftY(x + 0.5, y + 0.5) / curve.StrengthY), 128));
    }

    [TestMethod]
    public async Task PrepareAsync_Preview_MakesOnlyASmallMask()
    {
        var photo = new byte[] { 1 };
        _generator.Setup(x => x.GenerateGarmentMask(photo, MockupMapService.PreviewMaxSide, null, null)).Returns(Garment([2]));

        var prepared = await CreateService().PrepareAsync(photo, preview: true);

        prepared.DisplacementPng.Should().BeNull();
        prepared.CutMaskPng.Should().BeNull();
    }

    [TestMethod]
    public async Task PrepareModelPhotoAsync_WithTheSellersSelection_UsesIt_AndMakesNoCutMask()
    {
        var photo = new byte[] { 1 };
        var selection = new byte[] { 9 };
        _generator.Setup(x => x.GenerateGarmentMask(photo, null, selection, null)).Returns(Garment([2]));
        _generator.Setup(x => x.GenerateDisplacementMap(photo, selection, null)).Returns([3]);

        var prepared = await CreateService().PrepareModelPhotoAsync(photo, selection);

        prepared!.MaskPng.Should().Equal(2);
        prepared.DisplacementPng.Should().Equal(3);
        prepared.CutMaskPng.Should().BeNull();
    }

    [TestMethod]
    public async Task PrepareModelPhotoAsync_OnAPlainBackdrop_AsksForTheQuickAnswerThroughout()
    {
        var photo = new byte[] { 1 };
        var worn = new byte[] { 9 };
        _generator.Setup(x => x.GenerateWornGarmentMask(photo, null, Plain)).Returns(worn);
        _generator.Setup(x => x.GenerateGarmentMask(photo, null, worn, Plain)).Returns(Garment([2]));
        _generator.Setup(x => x.GenerateDisplacementMap(photo, worn, Plain)).Returns([3]);

        var prepared = await CreateService().PrepareModelPhotoAsync(photo, null, Plain);

        prepared!.MaskPng.Should().Equal(2);
        prepared.DisplacementPng.Should().Equal(3);
    }

    [TestMethod]
    public async Task PrepareModelPhotoAsync_ForATote_LooksForTheBagThroughout()
    {
        var photo = new byte[] { 1 };
        var bag = new byte[] { 9 };
        var search = new GarmentSearch(WornGarment.Bag, PlainBackdrop: true);
        _generator.Setup(x => x.GenerateWornGarmentMask(photo, null, search)).Returns(bag);
        _generator.Setup(x => x.GenerateGarmentMask(photo, null, bag, search)).Returns(Garment([2]));
        _generator.Setup(x => x.GenerateDisplacementMap(photo, bag, search)).Returns([3]);

        (await CreateService().PrepareModelPhotoAsync(photo, null, search))!.MaskPng.Should().Equal(2);
    }

    [TestMethod]
    public async Task PrepareModelPhotoAsync_NoGarmentFound_IsNull()
    {
        var photo = new byte[] { 1 };
        _generator.Setup(x => x.GenerateWornGarmentMask(photo, null, null)).Returns((byte[]?)null);

        (await CreateService().PrepareModelPhotoAsync(photo, null)).Should().BeNull();
    }

    [TestMethod]
    public async Task PreviewModelPhotoAsync_CountsTheGarmentsFound()
    {
        var photo = new byte[] { 1 };
        var worn = Mask(200, 120, (20, 20, 70, 110), (130, 20, 180, 110));
        _generator.Setup(x => x.GenerateGarmentMask(photo, MockupMapService.ModelPreviewMaxSide, null, null)).Returns(Garment([2]));
        _generator.Setup(x => x.GenerateWornGarmentMask(photo, MockupMapService.ModelPreviewMaxSide, null)).Returns(worn);

        var prepared = await CreateService().PreviewModelPhotoAsync(photo);

        prepared.WornGarmentPng.Should().Equal(worn);
        prepared.GarmentCount.Should().Be(2);
    }

    [TestMethod]
    public async Task PreviewModelPhotoAsync_NoGarmentFound_HasNoCount()
    {
        var photo = new byte[] { 1 };
        _generator.Setup(x => x.GenerateGarmentMask(photo, MockupMapService.ModelPreviewMaxSide, null, null)).Returns(Garment([2]));
        _generator.Setup(x => x.GenerateWornGarmentMask(photo, MockupMapService.ModelPreviewMaxSide, null)).Returns((byte[]?)null);

        (await CreateService().PreviewModelPhotoAsync(photo)).GarmentCount.Should().BeNull();
    }

    [TestMethod]
    public async Task MeasureGarmentAsync_FetchesASmallMaskOnce_AndKeepsWhatItMeasured()
    {
        _http.Respond(MockupMapService.Limited(MaskUrl, MockupMapService.MeasureMaxSide), Mask(100, 120, (30, 20, 70, 110)));
        var service = CreateService();

        var first = await service.MeasureGarmentAsync(MaskUrl);
        var second = await service.MeasureGarmentAsync(MaskUrl);

        first.Should().NotBeNull();
        first!.CenterX.Should().BeApproximately(0.5, 0.02);
        second.Should().Be(first);
        _http.Requests.Should().ContainSingle();
    }

    [TestMethod]
    public async Task MeasureGarmentsAsync_MeasuresEachGarmentLeftToRight_Once()
    {
        _http.Respond(MockupMapService.Limited(MaskUrl, MockupMapService.MeasureMaxSide), Mask(200, 120, (20, 20, 70, 110), (130, 20, 180, 110)));
        var service = CreateService();

        var first = await service.MeasureGarmentsAsync(MaskUrl);
        var second = await service.MeasureGarmentsAsync(MaskUrl);

        first.Should().HaveCount(2);
        first[0].CenterX.Should().BeLessThan(first[1].CenterX);
        second.Should().BeSameAs(first);
        _http.Requests.Should().ContainSingle();
    }

    [TestMethod]
    public async Task MeasureGarmentColorAsync_ReadsTheGarmentsColorOnce_EvenWhenTheSizesDifferByAPixel()
    {
        _http.Respond(MockupMapService.Limited(MockupMapService.AsJpeg(PhotoUrl), MockupMapService.ColorMaxSide), Photo(100, 120, new Rgba32(200, 30, 40)));
        _http.Respond(MockupMapService.Limited(MaskUrl, MockupMapService.ColorMaxSide), Mask(101, 120, (20, 20, 80, 110)));
        var service = CreateService();

        var first = await service.MeasureGarmentColorAsync(PhotoUrl, MaskUrl);
        var second = await service.MeasureGarmentColorAsync(PhotoUrl, MaskUrl);

        first.Should().StartWith("#");
        second.Should().Be(first);
        _http.Requests.Should().HaveCount(2);
    }

    [TestMethod]
    public void Limited_AsksTheCdnForASmallerImage_OnlyForACdnUrl()
    {
        MockupMapService.Limited(MaskUrl, 400).Should().Contain("/upload/c_limit,w_400,h_400/v1/");
        MockupMapService.Limited("https://example.com/mask.png", 400).Should().Be("https://example.com/mask.png");
    }

    [TestMethod]
    public void AsJpeg_SwapsOrAddsTheExtension()
    {
        MockupMapService.AsJpeg(PhotoUrl).Should().EndWith("/t-1.jpg");
        MockupMapService.AsJpeg("https://res.cloudinary.com/demo/image/upload/v1/photo").Should().EndWith("/photo.jpg");
    }

    [TestMethod]
    public async Task DownloadAsync_FetchesTheJpegRendition()
    {
        _http.Respond(MockupMapService.AsJpeg(PhotoUrl), [7, 7]);

        (await CreateService().DownloadAsync(PhotoUrl)).Should().Equal(7, 7);
    }

    [TestMethod]
    public async Task ToJpegAsync_SavesTheImageAsAJpeg()
    {
        var jpeg = await CreateService().ToJpegAsync(Photo(20, 20, new Rgba32(10, 20, 30)));

        Image.DetectFormat(jpeg).Name.Should().Be("JPEG");
    }

    [TestMethod]
    public async Task StoreHelpersAsync_UploadsEachHelperImageItHas()
    {
        var stored = new List<string>();
        _images.Setup(x => x.UploadImageAsync(It.IsAny<UploadFileDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<UploadFileDto, string, CancellationToken>((_, key, _) => stored.Add(key))
            .ReturnsAsync("https://example.com/stored.png");
        var service = CreateService();

        await service.StoreHelpersAsync("mockup-templates/t-1-3", new PreparedBasePhoto([1], [2], new GarmentMaskStats(0.4, 0.8), CutMaskPng: [3]));
        await service.StoreHelpersAsync("mockup-templates/t-2-1", new PreparedBasePhoto([1], null, new GarmentMaskStats(0.4, 0.8)));

        stored.Should().HaveCount(4);
        stored.Should().OnlyContain(key => key.StartsWith("mockup-templates/"));
    }

    [TestMethod]
    public async Task EnsureCutMaskAsync_AlreadyStored_MakesNothing()
    {
        _http.Respond("https://example.com/cut.png", [], HttpMethod.Head);

        (await CreateService().EnsureCutMaskAsync("https://example.com/mask.png", "https://example.com/cut.png", "key")).Should().BeTrue();
        _images.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task EnsureCutMaskAsync_Missing_MakesAndStoresIt()
    {
        _http.Respond("https://example.com/mask.png", [5]);
        _generator.Setup(x => x.GenerateCutMask(It.Is<byte[]>(m => m[0] == 5))).Returns([6]);
        _images.Setup(x => x.UploadImageAsync(It.IsAny<UploadFileDto>(), "cut-key", It.IsAny<CancellationToken>())).ReturnsAsync("https://example.com/cut.png");

        (await CreateService().EnsureCutMaskAsync("https://example.com/mask.png", "https://example.com/cut.png", "cut-key")).Should().BeTrue();
        _images.Verify(x => x.UploadImageAsync(It.IsAny<UploadFileDto>(), "cut-key", It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task EnsureCutMaskAsync_CannotBeMade_IsFalse()
    {
        _http.Respond("https://example.com/mask.png", [5]);
        _generator.Setup(x => x.GenerateCutMask(It.IsAny<byte[]>())).Returns((byte[]?)null);

        (await CreateService().EnsureCutMaskAsync("https://example.com/mask.png", "https://example.com/cut.png", "cut-key")).Should().BeFalse();
    }

    // Answers known URLs with their bytes and anything else with 404, and records what was asked.
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Dictionary<(HttpMethod, string), byte[]> _responses = [];
        public List<string> Requests { get; } = [];

        public void Respond(string url, byte[] body, HttpMethod? method = null) => _responses[(method ?? HttpMethod.Get, url)] = body;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            Requests.Add(url);
            return Task.FromResult(_responses.TryGetValue((request.Method, url), out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
