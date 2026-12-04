using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Commerce;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.BatchMockups;
using APCS.Application.Features.BatchMockups.Dtos.Request;
using APCS.Application.Features.BatchMockups.Dtos.Response;
using APCS.Application.Features.BatchMockups.Printify;
using APCS.Application.UnitTests.TestSupport;
using APCS.Common.Models;
using APCS.Domain.Entities;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using MockQueryable.Moq;
using Moq;

namespace APCS.Application.UnitTests.Features.BatchMockups;

[TestClass]
public sealed class PrintifyTemplateBuilderTests
{
    public TestContext TestContext { get; set; } = null!;

    private const long Blueprint = 1319;
    private const long Provider = 99;
    private const long Shop = 500;

    // Bella+Canvas 3001U by this provider prints the front and back only.
    private static readonly PrintifyCatalogVariant[] Variants =
    [
        new(1, "White / S", "White", "S", [new("front", 3600, 4500), new("back", 3600, 4500)]),
        new(2, "White / M", "White", "M", [new("front", 3600, 4500), new("back", 3600, 4500)]),
        new(3, "Black / M", "Black", "M", [new("front", 3600, 4500), new("back", 3600, 4500)]),
        new(4, "Navy / M", "Navy", "M", [new("front", 3600, 4500), new("back", 3600, 4500)]),
    ];

    private readonly Guid adminId = Guid.NewGuid();
    private readonly Mock<IPrintifyClient> printify = new();
    private readonly Mock<IPrintifyAdminToken> token = new();
    private readonly Mock<IPrintifyMockupCalibrator> calibrator = new();
    private readonly Mock<IPrintifyTemplateJobQueue> queue = new();
    private readonly TestMemoryCache cache = new();
    private readonly Mock<IPublicImageService> images = new();
    private readonly Mock<IMockupMapService> mapService = new();
    private readonly Mock<IMockupTemplateService> templateService = new();
    private readonly Mock<IRepository<MockupTemplatePrintifyLink>> links = new();
    private readonly Mock<IRepository<PrintifyColorMap>> colors = new();
    private readonly Mock<IUnitOfWork> unitOfWork = new();
    private readonly Mock<IUnitOfWorkTransaction> transaction = new();
    private readonly List<MockupTemplatePrintifyLink> addedLinks = [];
    private readonly List<PrintifyColorMap> addedColors = [];
    private readonly Dictionary<Guid, MockupTemplate> templatesById = [];
    private readonly NoWaiting clock = new();

    [TestInitialize]
    public void Setup()
    {
        token.SetupGet(x => x.Token).Returns("platform-token");
        printify.Setup(x => x.GetBlueprintsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new PrintifyBlueprint(Blueprint, "Unisex Heavy Tee", "Bella+Canvas", "3001U", "https://img/b.png")]);
        printify.Setup(x => x.GetBlueprintProvidersAsync(It.IsAny<string>(), Blueprint, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new PrintifyProvider(Provider, "Printify Choice", null, null)]);
        printify.Setup(x => x.GetProvidersAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new PrintifyProvider(Provider, "Printify Choice", "US", null)]);
        printify.Setup(x => x.GetVariantsAsync(It.IsAny<string>(), Blueprint, Provider, It.IsAny<CancellationToken>())).ReturnsAsync(Variants);
        printify.Setup(x => x.GetShopsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync([new PrintifyShop(Shop, "Store", "etsy")]);
        printify.Setup(x => x.UploadImageContentsAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string name, byte[] _, CancellationToken _) => new PrintifyUploadedImage(name.Contains("calibration") ? "sheet" : "blank", 1200, 1200));
        calibrator.Setup(x => x.Sheets()).Returns(([1], [2]));
        unitOfWork.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).ReturnsAsync(transaction.Object);
        links.Setup(x => x.AddAsync(It.IsAny<MockupTemplatePrintifyLink>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Callback<MockupTemplatePrintifyLink, bool, CancellationToken>((link, _, _) => addedLinks.Add(link));
        colors.Setup(x => x.Query()).Returns(() => addedColors.AsQueryable().BuildMock());
        colors.Setup(x => x.AddAsync(It.IsAny<PrintifyColorMap>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Callback<PrintifyColorMap, bool, CancellationToken>((row, _, _) => addedColors.Add(row));
    }

    private PrintifyTemplateBuilder Builder(params MockupTemplate[] templates)
    {
        var current = new Mock<ICurrentUser>();
        current.SetupGet(x => x.IsAuthenticated).Returns(true);
        current.SetupGet(x => x.UserId).Returns(adminId);
        var templateRepository = new Mock<IRepository<MockupTemplate>>();
        templateRepository.Setup(x => x.Query()).Returns(() => templates.AsQueryable().BuildMock());
        templateRepository.Setup(x => x.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => templatesById.GetValueOrDefault(id));
        var catalog = new PrintifyAdminCatalog(printify.Object, token.Object, cache, NullLogger<PrintifyAdminCatalog>.Instance);
        var colorMap = new PrintifyColorMapService(colors.Object, catalog, token.Object, unitOfWork.Object, TimeProvider.System);
        return new PrintifyTemplateBuilder(current.Object, printify.Object, token.Object, catalog, colorMap, calibrator.Object, queue.Object, cache,
            images.Object, mapService.Object, templateService.Object, templateRepository.Object, links.Object, unitOfWork.Object,
            clock, NullLogger<PrintifyTemplateBuilder>.Instance);
    }

    private static PrintifyProductImage Image(string product, long variant, string camera, params long[] variantIds) =>
        new($"https://images.printify.com/mockup/{product}/{variant}/9{camera.Length}/x.jpg?camera_label={camera}", variantIds, null, false);

    [TestMethod]
    public async Task StartAsync_WithoutTheServerToken_SaysToSetIt()
    {
        token.SetupGet(x => x.Token).Returns((string?)null);

        var result = await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front"]));

        result.Error.Message.Should().Contain("Printify__CatalogToken");
        queue.Verify(x => x.Enqueue(It.IsAny<Guid>()), Times.Never);
    }

    [TestMethod]
    public async Task StartAsync_SleeveTheProviderDoesNotPrint_IsRefused()
    {
        var result = await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front", "left"]));

        result.Error.Message.Should().Be("Printify Choice prints nothing on the left of this product.");
    }

    [TestMethod]
    public async Task StartAsync_WithoutTheFront_IsRefused()
    {
        var result = await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["back"]));

        result.Error.Message.Should().Contain("front");
    }

    [TestMethod]
    public async Task StartAsync_QueuesTheJobWithWhiteMeasuredFirst()
    {
        var result = await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front", "back"], ["black", "Navy"]));

        result.IsSuccess.Should().BeTrue();
        result.Value.Status.Should().Be("queued");
        result.Value.Colors.Should().Equal("White", "Black", "Navy");
        queue.Verify(x => x.Enqueue(result.Value.JobId), Times.Once);
    }

    [TestMethod]
    public async Task RunAsync_PrintifyFailingHalfway_StillDeletesTheTemporaryProduct()
    {
        var job = (await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front"]))).Value;
        printify.Setup(x => x.CreateProbeProductAsync(It.IsAny<string>(), Shop, It.Is<PrintifyProbeProduct>(probe => probe.ImageId == "sheet"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrintifyProduct("A", "probe", false, null, null, [], [], [Image("A", 2, "front", 2)]));
        printify.Setup(x => x.CreateProbeProductAsync(It.IsAny<string>(), Shop, It.Is<PrintifyProbeProduct>(probe => probe.ImageId == "blank"), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PrintifyApiException(PrintifyFailureKind.Unavailable, "down"));

        await Builder().RunAsync(job.JobId);

        var after = (await Builder().GetAsync(job.JobId)).Value;
        after.Status.Should().Be("failed");
        after.Error.Should().Contain("Printify");
        printify.Verify(x => x.DeleteProductAsync(It.IsAny<string>(), Shop, "A", It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task RunAsync_FindsThePrintAreaAndMeasuresTheColorsThenDeletesBothProducts()
    {
        var job = (await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front"], ["Black"]))).Value;
        printify.Setup(x => x.CreateProbeProductAsync(It.IsAny<string>(), Shop, It.Is<PrintifyProbeProduct>(probe => probe.ImageId == "sheet"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrintifyProduct("A", "probe", false, null, null, [], [], [Image("A", 2, "front", 2), Image("A", 2, "person-1", 2)]));
        // The bare product's photos name a sibling variant id; the listed variant tells the color.
        printify.Setup(x => x.CreateProbeProductAsync(It.IsAny<string>(), Shop, It.Is<PrintifyProbeProduct>(probe => probe.ImageId == "blank"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrintifyProduct("B", "probe", false, null, null, [], [], [Image("B", 77, "front", 2), Image("B", 78, "front", 3)]));
        calibrator.Setup(x => x.DownloadMockupAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string url, CancellationToken _) => System.Text.Encoding.UTF8.GetBytes(url));
        calibrator.Setup(x => x.DetectPrintArea(It.IsAny<byte[]>(), It.IsAny<byte[]>()))
            .Returns(new PrintAreaDetection(new PrintAreaOnPhoto(680, 600, 690, 862), 2048, 2048, null));
        calibrator.Setup(x => x.MeasureFabric(It.IsAny<byte[]>(), It.IsAny<byte[]>(), It.IsAny<PrintAreaOnPhoto>()))
            .Returns(new FabricMeasurement("#202020", "#232424"));
        images.Setup(x => x.UploadImageWithMetadataAsync(It.IsAny<UploadFileDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PublicImageUploadResult("https://cdn/probe-front.jpg", 2048, 2048));

        await Builder().RunAsync(job.JobId);

        var after = (await Builder().GetAsync(job.JobId)).Value;
        after.Status.Should().Be("done", after.Error);
        after.Sides.Should().ContainSingle().Which.Candidates.Should().ContainSingle()
            .Which.Should().Be(new PrintifyCameraCandidateDto("front", "https://cdn/probe-front.jpg", 2048, 2048, 680, 600, 690, 862));
        after.MeasuredColors.Should().Equal(new PrintifyMeasuredColorDto("White", "#202020", "#FFFFFF"), new PrintifyMeasuredColorDto("Black", "#202020", "#232424"));
        printify.Verify(x => x.DeleteProductAsync(It.IsAny<string>(), Shop, "A", It.IsAny<CancellationToken>()), Times.Once);
        printify.Verify(x => x.DeleteProductAsync(It.IsAny<string>(), Shop, "B", It.IsAny<CancellationToken>()), Times.Once);
    }

    // Liberty Bags OAD113 by Printify Choice: no White.
    private static readonly PrintifyCatalogVariant[] ToteVariants =
    [
        new(11, "Natural / 15x16", "Natural", "15\" x 16\"", [new("front", 3000, 3600), new("back", 3000, 3600)]),
        new(12, "Black / 15x16", "Black", "15\" x 16\"", [new("front", 3000, 3600), new("back", 3000, 3600)]),
    ];

    private void MakesTotes() =>
        printify.Setup(x => x.GetVariantsAsync(It.IsAny<string>(), Blueprint, Provider, It.IsAny<CancellationToken>())).ReturnsAsync(ToteVariants);

    [TestMethod]
    public async Task StartAsync_NoWhite_AsksForTheLightColorToPhotograph()
    {
        MakesTotes();

        var none = await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front"]), TestContext.CancellationToken);
        var unknown = await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front"], null, "Ivory"), TestContext.CancellationToken);
        var natural = await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front"], ["Black"], "natural"), TestContext.CancellationToken);

        none.Error.Message.Should().Contain("no White");
        unknown.Error.Message.Should().Contain("Ivory");
        natural.Value.BaseColor.Should().Be("Natural");
        natural.Value.Colors.Should().Equal("Natural", "Black");
    }

    [TestMethod]
    public async Task StartAsync_WhiteIsMade_IsPhotographedWhateverBaseColorIsAsked()
    {
        var result = await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front"], null, "Black"), TestContext.CancellationToken);

        result.Value.BaseColor.Should().Be("White");
        result.Value.Colors.Should().Equal("White");
    }

    [TestMethod]
    public async Task RunAsync_NoWhite_PhotographsTheBaseColorAndKeepsTheColorsAsPhotographed()
    {
        MakesTotes();
        var job = (await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front"], ["Black"], "Natural"), TestContext.CancellationToken)).Value;
        PrintifyProbeProduct? sheet = null;
        printify.Setup(x => x.CreateProbeProductAsync(It.IsAny<string>(), Shop, It.Is<PrintifyProbeProduct>(probe => probe.ImageId == "sheet"), It.IsAny<CancellationToken>()))
            .Callback((string _, long _, PrintifyProbeProduct probe, CancellationToken _) => sheet = probe)
            .ReturnsAsync(new PrintifyProduct("A", "probe", false, null, null, [], [], [Image("A", 11, "front", 11)]));
        printify.Setup(x => x.CreateProbeProductAsync(It.IsAny<string>(), Shop, It.Is<PrintifyProbeProduct>(probe => probe.ImageId == "blank"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrintifyProduct("B", "probe", false, null, null, [], [], [Image("B", 11, "front", 11), Image("B", 12, "front", 12)]));
        calibrator.Setup(x => x.DownloadMockupAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string url, CancellationToken _) => System.Text.Encoding.UTF8.GetBytes(url));
        calibrator.Setup(x => x.DetectPrintArea(It.IsAny<byte[]>(), It.IsAny<byte[]>()))
            .Returns(new PrintAreaDetection(new PrintAreaOnPhoto(680, 600, 700, 840), 2048, 2048, null));
        calibrator.Setup(x => x.MeasureFabric(It.IsAny<byte[]>(), It.IsAny<byte[]>(), It.IsAny<PrintAreaOnPhoto>()))
            .Returns((byte[] photo, byte[] _, PrintAreaOnPhoto _) => System.Text.Encoding.UTF8.GetString(photo).Contains("/11/", StringComparison.Ordinal)
                ? new FabricMeasurement("#EADFC8", "#FFFFFF")
                : new FabricMeasurement("#202020", "#222428"));
        images.Setup(x => x.UploadImageWithMetadataAsync(It.IsAny<UploadFileDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PublicImageUploadResult("https://cdn/probe-front.jpg", 2048, 2048));

        await Builder().RunAsync(job.JobId, TestContext.CancellationToken);

        var after = (await Builder().GetAsync(job.JobId, TestContext.CancellationToken)).Value;
        after.Status.Should().Be("done", after.Error);
        sheet!.VariantIds.Should().Equal(11);
        after.MeasuredColors.Should().Equal(new PrintifyMeasuredColorDto("Natural", "#EADFC8", "#EADFC8"), new PrintifyMeasuredColorDto("Black", "#202020", "#202020"));
    }

    [TestMethod]
    public async Task CreateAsync_MoreOfATemplateMadeInItsBaseColor_LeavesThatColorsHexAlone()
    {
        var job = await FinishedToteJobAsync(new("Natural", "#E9DEC7", "#E9DEC7"), new("Black", "#202020", "#202020"));
        var tote = new MockupTemplate { Id = Guid.NewGuid(), Name = "Cotton tote", ProductType = "tote_bag", IsActive = true, GarmentColor = "#EADFC8", BaseImageUrl = "u", PrintAreaConfig = "{}" };
        job = job with { TemplateId = tote.Id, Sides = [job.Sides[0] with { View = "back" }] };
        await cache.SetAsync(PrintifyTemplateBuilder.JobKey(job.JobId), job, cancellationToken: TestContext.CancellationToken);
        addedColors.Add(new PrintifyColorMap { Id = Guid.NewGuid(), BlueprintId = Blueprint, PrintifyName = "Natural", Hex = "#EADFC8" });
        links.Setup(x => x.Query()).Returns(() => new[]
        {
            new MockupTemplatePrintifyLink { MockupTemplateId = tote.Id, BlueprintId = Blueprint, BlueprintTitle = "Tote", DefaultSizes = [], MockupTemplate = tote },
        }.AsQueryable().BuildMock());
        templatesById[tote.Id] = tote;
        CreateMockupTemplateRequestDto? saved = null;
        mapService.Setup(x => x.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync([1, 2, 3]);
        templateService.Setup(x => x.CreateAsync(It.IsAny<CreateMockupTemplateRequestDto>(), true, It.IsAny<CancellationToken>()))
            .Callback<CreateMockupTemplateRequestDto, bool, CancellationToken>((request, _, _) => saved = request)
            .ReturnsAsync(Result.Success(Response(Guid.NewGuid())));
        templateService.Setup(x => x.ListSystemAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success<IReadOnlyList<MockupTemplateResponseDto>>([Response(tote.Id)]));

        var result = await Builder().CreateAsync(job.JobId, new CreatePrintifyTemplateRequestDto(
            new Dictionary<string, string> { ["back"] = "front" }, ["Natural", "Black"]), TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        saved!.GarmentColor.Should().Be("#EADFC8");
        addedColors.Select(row => (row.PrintifyName, row.Hex)).Should().Equal(("Natural", "#EADFC8"), ("Black", "#202020"));
    }

    private async Task<PrintifyTemplateJobDto> FinishedToteJobAsync(params PrintifyMeasuredColorDto[] measured)
    {
        var job = new PrintifyTemplateJobDto(Guid.NewGuid(), "done", null, null, Blueprint, "Cotton Canvas Tote Bag", null, Provider, "Printify Choice", null,
            ["front"], ["Natural", "Black"],
            [new PrintifySideResultDto("front", "front", [new PrintifyCameraCandidateDto("front", "https://cdn/front.jpg", 2048, 2048, 600, 500, 700, 840)], null)],
            measured, [], ["15\" x 16\""], DateTimeOffset.UtcNow, "Natural");
        await cache.SetAsync(PrintifyTemplateBuilder.JobKey(job.JobId), job, cancellationToken: TestContext.CancellationToken);
        return job;
    }

    private static readonly CreatePrintifyTemplateRequestDto NewTote = new(
        new Dictionary<string, string> { ["front"] = "front" }, ["Black"], "Cotton tote", "tote_bag", []);

    [TestMethod]
    public async Task CreateAsync_NoWhite_TheTemplateIsItsBaseColorWhichIsAlwaysKept()
    {
        var job = await FinishedToteJobAsync(new("Natural", "#EADFC8", "#EADFC8"), new("Black", "#202020", "#202020"));
        var mainId = Guid.NewGuid();
        CreateMockupTemplateRequestDto? saved = null;
        mapService.Setup(x => x.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync([1, 2, 3]);
        templateService.Setup(x => x.CreateAsync(It.IsAny<CreateMockupTemplateRequestDto>(), true, It.IsAny<CancellationToken>()))
            .Callback<CreateMockupTemplateRequestDto, bool, CancellationToken>((request, _, _) => saved = request)
            .ReturnsAsync(Result.Success(Response(mainId)));
        templateService.Setup(x => x.ListSystemAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success<IReadOnlyList<MockupTemplateResponseDto>>([Response(mainId)]));

        var result = await Builder().CreateAsync(job.JobId, NewTote, TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        saved!.GarmentColor.Should().Be("#EADFC8");
        saved.ProductType.Should().Be("tote_bag");
        addedColors.Select(row => (row.PrintifyName, row.Hex)).Should().Equal(("Natural", "#EADFC8"), ("Black", "#202020"));
        addedLinks.Should().ContainSingle().Which.DefaultSizes.Should().Equal("15\" x 16\"");
    }

    [TestMethod]
    public async Task CreateAsync_BaseColorThatWasNotMeasured_IsRefused()
    {
        var job = await FinishedToteJobAsync(new PrintifyMeasuredColorDto("Black", "#202020", "#202020"));

        var result = await Builder().CreateAsync(job.JobId, NewTote, TestContext.CancellationToken);

        result.Error.Message.Should().Contain("Natural was not measured");
        unitOfWork.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task ListAsync_JobsLeftBehindByAClosedWindow_NewestFirst_UntilDismissed()
    {
        var builder = Builder();
        var first = (await builder.StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front"]), TestContext.CancellationToken)).Value;
        var second = (await builder.StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front", "back"]), TestContext.CancellationToken)).Value;

        (await builder.ListAsync(TestContext.CancellationToken)).Value.Select(job => job.JobId).Should().Equal(second.JobId, first.JobId);

        // One at work is kept: it would only write itself back.
        (await builder.DismissAsync(first.JobId, TestContext.CancellationToken)).Error.Message.Should().Contain("still at work");
        await cache.SetAsync(PrintifyTemplateBuilder.JobKey(first.JobId), first with
        {
            Status = "done", Sides = [new PrintifySideResultDto("front", "front", [new PrintifyCameraCandidateDto("front", "https://cdn/f.jpg", 2048, 2048, 1, 1, 9, 9)], null)],
        }, cancellationToken: TestContext.CancellationToken);
        (await builder.DismissAsync(first.JobId, TestContext.CancellationToken)).IsSuccess.Should().BeTrue();

        (await builder.ListAsync(TestContext.CancellationToken)).Value.Select(job => job.JobId).Should().Equal(second.JobId);
        images.Verify(x => x.DeleteImageAsync(It.Is<string>(key => key.Contains(first.JobId.ToString("N"))), It.IsAny<CancellationToken>()), Times.Once);
        (await builder.DismissAsync(first.JobId, TestContext.CancellationToken)).IsSuccess.Should().BeTrue("a job already gone needs nothing");
    }

    [TestMethod]
    public async Task DismissAsync_JobStoppedWithItsServer_IsForgotten()
    {
        var builder = Builder();
        var job = (await builder.StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front"]), TestContext.CancellationToken)).Value;
        await cache.SetAsync(PrintifyTemplateBuilder.JobKey(job.JobId), job with { Status = "running", CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-20) },
            cancellationToken: TestContext.CancellationToken);

        (await builder.DismissAsync(job.JobId, TestContext.CancellationToken)).IsSuccess.Should().BeTrue();
        (await builder.ListAsync(TestContext.CancellationToken)).Value.Should().BeEmpty();
    }

    // ---- A round product ----

    // Ceramic Mug 478: no color to choose, one print area that wraps around it.
    private static readonly PrintifyCatalogVariant[] MugVariants =
    [
        new(31, "11oz", null, "11oz", [new("front", 2475, 1155)]),
        new(32, "15oz", null, "15oz", [new("front", 2475, 1275)]),
    ];

    private void MakesMugs() =>
        printify.Setup(x => x.GetVariantsAsync(It.IsAny<string>(), Blueprint, Provider, It.IsAny<CancellationToken>())).ReturnsAsync(MugVariants);

    [TestMethod]
    public void WrapSides_AreOppositeTheHandleAndAQuarterTurnToEachSide()
    {
        var sides = PrintifyTemplateBuilder.WrapSides(new PrintifyPlaceholder("front", 2475, 1155));

        sides.Select(side => side.Name).Should().Equal("center", "left", "right");
        sides.Should().OnlyContain(side => side.Box.IsValid && side.Angle > 87.9 && side.Angle < 88.1);
        (sides[0].Box.X + sides[0].Box.Width / 2).Should().BeApproximately(0.5, 0.001);
        (sides[1].Box.X + sides[1].Box.Width / 2).Should().BeApproximately((2475 / 2.0 - Math.PI / 2 * 480) / 2475, 0.001);
        (sides[2].Box.X + sides[2].Box.Width / 2).Should().BeApproximately((2475 / 2.0 + Math.PI / 2 * 480) / 2475, 0.001);
    }

    [TestMethod]
    public void WrapSides_PrintNarrowerThanASide_IsOneSide()
    {
        var side = PrintifyTemplateBuilder.WrapSides(new PrintifyPlaceholder("front", 480, 400)).Should().ContainSingle().Which;

        side.Box.Should().Be(new MockupPrintBox(0, 0, 1, 1));
        side.Angle.Should().BeApproximately(57.3, 0.1);
    }

    [TestMethod]
    public async Task StartAsync_RoundProduct_NeedsNoColor_ButAFlatOneDoes_AndHasItsFrontOnly()
    {
        MakesMugs();

        var round = await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front"], ["Black"], null, true), TestContext.CancellationToken);
        var flat = await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front"]), TestContext.CancellationToken);
        var back = await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front", "back"], null, null, true), TestContext.CancellationToken);

        round.Value.Should().Match<PrintifyTemplateJobDto>(job => job.Curved && job.BaseColor == "" && job.Colors.Count == 0);
        flat.Error.Message.Should().Contain("no White");
        back.Error.Message.Should().Contain("front only");
    }

    [TestMethod]
    public async Task RunAsync_RoundProduct_OffersTheSideThatFacesEachCamera_AndDeletesEveryTemporaryProduct()
    {
        MakesMugs();
        var job = (await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front"], null, null, true), TestContext.CancellationToken)).Value;
        var made = new List<PrintifyProbeProduct>();
        printify.Setup(x => x.CreateProbeProductAsync(It.IsAny<string>(), Shop, It.IsAny<PrintifyProbeProduct>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, long _, PrintifyProbeProduct probe, CancellationToken _) =>
            {
                made.Add(probe);
                var id = $"P{made.Count}";
                return new PrintifyProduct(id, "probe", false, null, null, [], [], [Image(id, 31, "front", 31), Image(id, 31, "right", 31)]);
            });
        calibrator.Setup(x => x.DownloadMockupAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string url, CancellationToken _) => System.Text.Encoding.UTF8.GetBytes(url));
        // Only the middle of the print (the second product) faces the front camera.
        calibrator.Setup(x => x.DetectCurvedArea(It.IsAny<byte[]>(), It.IsAny<byte[]>(), It.IsAny<double>()))
            .Returns((byte[] sheet, byte[] _, double _) => System.Text.Encoding.UTF8.GetString(sheet) is var url && url.Contains("/P2/") && url.EndsWith("front", StringComparison.Ordinal)
                ? new CurvedAreaDetection(new PrintAreaOnPhoto(650, 500, 740, 950), 12, 20, 2048, 2048, null)
                : new CurvedAreaDetection(null, 0, 0, 2048, 2048, "The print faces away on this photo."));
        images.Setup(x => x.UploadImageWithMetadataAsync(It.IsAny<UploadFileDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PublicImageUploadResult("https://cdn/mug.jpg", 2048, 2048));

        await Builder().RunAsync(job.JobId, TestContext.CancellationToken);

        var after = (await Builder().GetAsync(job.JobId, TestContext.CancellationToken)).Value;
        after.Status.Should().Be("done", after.Error);
        var found = after.Sides.Should().ContainSingle().Which.Candidates.Should().ContainSingle().Which;
        found.Camera.Should().Be("front (center)");
        found.Curve.Should().Be(new MockupCurve(650, 500, 740, 950, 88, 12, 20, 0.6383));
        found.Place.Should().Be("center");
        found.PrintBox!.X.Should().BeApproximately(0.3511, 0.001);
        // Bare, then the sheet on the middle, the left and the right, a strip of it each time.
        made.Select(probe => probe.ImageId).Should().Equal("blank", "sheet", "sheet", "sheet");
        made.Should().OnlyContain(probe => probe.VariantIds.SequenceEqual(new long[] { 31 }));
        made[1].X.Should().BeApproximately(0.5, 0.001);
        made[2].X.Should().BeLessThan(0.3);
        made[3].X.Should().BeGreaterThan(0.7);
        made[1].Scale.Should().BeApproximately(0.2979, 0.001);
        foreach (var id in new[] { "P1", "P2", "P3", "P4" })
            printify.Verify(x => x.DeleteProductAsync(It.IsAny<string>(), Shop, id, It.IsAny<CancellationToken>()), Times.Once);
    }

    private static PrintifyTemplateBuilder.CurvedView Seen(double center, double? turn, bool found = false)
    {
        var side = PrintifyTemplateBuilder.WrapSides(new PrintifyPlaceholder("front", 2400, 1150))[0];
        return new(side with { Box = side.Box with { X = center / 2400 - side.Box.Width / 2 } },
            new CurvedAreaDetection(found ? new PrintAreaOnPhoto(1, 1, 9, 9) : null, 0, 0, 2048, 2048, found ? null : "The print faces away on this photo.", turn));
    }

    [TestMethod]
    public void SidesFacing_PrintsTheStripAgainWhereTheCamerasLook_OnceForThoseThatLookAtTheSamePlace()
    {
        // Seen 20 degrees to the right of the camera, the place it looks at is 20 degrees to the left on the print.
        var sides = PrintifyTemplateBuilder.SidesFacing(new Dictionary<string, PrintifyTemplateBuilder.CurvedView>
        {
            ["context-1"] = Seen(1200, 20.5),
            ["left"] = Seen(1200, 20),
            ["front"] = Seen(1200, 1, found: true),
            ["person-1"] = Seen(1200, 75),
            ["person-2"] = Seen(1200, null),
            ["right"] = Seen(1200, -30),
        }, new PrintifyPlaceholder("front", 2400, 1150));

        sides.Should().HaveCount(2);
        sides[0].Cameras.Should().BeEquivalentTo("left", "context-1");
        ((sides[0].Side.Box.X + sides[0].Side.Box.Width / 2) * 2400).Should().BeApproximately(1200 - 20 * Math.PI / 180 * 480, 1);
        sides[1].Cameras.Should().BeEquivalentTo("right");
        ((sides[1].Side.Box.X + sides[1].Side.Box.Width / 2) * 2400).Should().BeApproximately(1200 + 30 * Math.PI / 180 * 480, 1);
    }

    [TestMethod]
    public void SidesFacing_NearTheEndOfThePrint_IsNarrowerToStayCentered_AndPastItIsNone()
    {
        var area = new PrintifyPlaceholder("front", 2400, 1150);

        var near = PrintifyTemplateBuilder.SidesFacing(new Dictionary<string, PrintifyTemplateBuilder.CurvedView> { ["left"] = Seen(600, 40) }, area);
        var past = PrintifyTemplateBuilder.SidesFacing(new Dictionary<string, PrintifyTemplateBuilder.CurvedView> { ["left"] = Seen(400, 40) }, area);

        var side = near.Should().ContainSingle().Which.Side;
        var center = 600 - 40 * Math.PI / 180 * 480;
        side.Box.X.Should().BeApproximately(0, 0.001);
        (side.Box.Width * 2400).Should().BeApproximately(2 * center, 1);
        side.Angle.Should().BeApproximately(2 * center / 480 * 180 / Math.PI, 0.1);
        past.Should().BeEmpty();
    }

    [TestMethod]
    public void WrapSides_StayInTheMiddleOfEachSide_AndApartFromEachOther()
    {
        // Printify's White Ceramic Mug 1244, whose editor marks its sides at 17.5, 50 and 82.5 percent of the print.
        var sides = PrintifyTemplateBuilder.WrapSides(new PrintifyPlaceholder("front", 2363, 863)).OrderBy(side => side.Box.X).ToList();

        sides.Select(side => side.Name).Should().Equal("left", "center", "right");
        sides.Select(side => side.Box.X + side.Box.Width / 2).Should().BeEquivalentTo([0.181, 0.5, 0.819], options => options
            .Using<double>(x => x.Subject.Should().BeApproximately(x.Expectation, 0.002)).WhenTypeIs<double>());
        sides[0].Box.X.Should().BeGreaterThanOrEqualTo(0);
        (sides[0].Box.X + sides[0].Box.Width).Should().BeLessThan(sides[1].Box.X);
        (sides[1].Box.X + sides[1].Box.Width).Should().BeLessThan(sides[2].Box.X);
    }

    [TestMethod]
    public async Task RunAsync_RoundProductWithItsHandleTurned_PrintsAgainWhereTheCamerasLook_ProductPhotosFirst_AndTellsWhyTheOthersAreOut()
    {
        MakesMugs();
        var job = (await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front"], null, null, true), TestContext.CancellationToken)).Value;
        var made = new List<PrintifyProbeProduct>();
        printify.Setup(x => x.CreateProbeProductAsync(It.IsAny<string>(), Shop, It.IsAny<PrintifyProbeProduct>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, long _, PrintifyProbeProduct probe, CancellationToken _) =>
            {
                made.Add(probe);
                var id = $"P{made.Count}";
                return new PrintifyProduct(id, "probe", false, null, null, [], [],
                    [Image(id, 31, "context-1", 31), Image(id, 31, "right", 31), Image(id, 31, "person-1", 31)]);
            });
        calibrator.Setup(x => x.DownloadMockupAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string url, CancellationToken _) => System.Text.Encoding.UTF8.GetBytes(url));
        // The right and the context camera both look at 0.72 of the print; nothing faces the person's.
        calibrator.Setup(x => x.DetectCurvedArea(It.IsAny<byte[]>(), It.IsAny<byte[]>(), It.IsAny<double>()))
            .Returns((byte[] sheet, byte[] _, double _) =>
            {
                var url = System.Text.Encoding.UTF8.GetString(sheet);
                if (url.EndsWith("person-1", StringComparison.Ordinal))
                    return new CurvedAreaDetection(null, 0, 0, 2048, 2048, "The print is partly hidden on this photo.");
                var product = int.Parse(url.Split("/P")[1].Split('/')[0], System.Globalization.CultureInfo.InvariantCulture);
                var turn = (made[product - 1].X - 0.72) * 2475 / 480 * 180 / Math.PI;
                return Math.Abs(turn) > 6
                    ? new CurvedAreaDetection(null, 0, 0, 2048, 2048, "The print faces away on this photo.", turn)
                    : new CurvedAreaDetection(new PrintAreaOnPhoto(650, 500, 740, 950), 12, 20, 2048, 2048, null, turn);
            });
        images.Setup(x => x.UploadImageWithMetadataAsync(It.IsAny<UploadFileDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PublicImageUploadResult("https://cdn/mug.jpg", 2048, 2048));

        var prepared = PreparesAhead();
        var madeByThen = 0;
        mapService.Setup(x => x.KeepPhoto(It.IsAny<string>(), It.IsAny<byte[]>()));
        mapService.Setup(x => x.PrepareAheadAsync(It.IsAny<byte[]>(), true, It.IsAny<CancellationToken>()))
            .Callback<byte[], bool, CancellationToken>((photo, round, _) =>
            {
                prepared.Add((System.Text.Encoding.UTF8.GetString(photo), round));
                madeByThen = made.Count;
            })
            .Returns(Task.CompletedTask);

        await Builder().RunAsync(job.JobId, TestContext.CancellationToken);

        // Started while the strip is printed again: the bare photo does not change.
        prepared.Should().Equal((Image("P1", 31, "right", 31).Src, true));
        madeByThen.Should().Be(4);

        var side = (await Builder().GetAsync(job.JobId, TestContext.CancellationToken)).Value.Sides.Should().ContainSingle().Which;
        // Bare, the middle, the left, the right, then once more for the two cameras that look at the same place.
        made.Should().HaveCount(5);
        made[4].X.Should().BeApproximately(0.72, 0.002);
        side.Candidates.Select(item => item.Camera).Should().Equal("right (right)", "context-1 (right)");
        side.Candidates[0].PrintBox!.X.Should().BeApproximately(0.72 - 0.2979 / 2, 0.002);
        side.Rejected.Should().Equal(new PrintifyRejectedCameraDto("person-1", "The print is partly hidden on this photo."));
        printify.Verify(x => x.DeleteProductAsync(It.IsAny<string>(), Shop, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(5));
    }

    [TestMethod]
    public async Task CreateAsync_RoundProduct_SavesItsCurveAndTheSideOfThePrintItShows_AndIsNotRecolored()
    {
        var curve = new MockupCurve(650, 500, 740, 950, 110, 12, 20);
        var box = new MockupPrintBox(0.3138, 0, 0.3723, 1);
        var job = new PrintifyTemplateJobDto(Guid.NewGuid(), "done", null, null, Blueprint, "Ceramic Mug", null, Provider, "Printify Choice", null, ["front"], [],
            [new PrintifySideResultDto("front", "front", [new PrintifyCameraCandidateDto("front (center)", "https://cdn/mug.jpg", 2048, 2048, 650, 500, 740, 950, curve, box, "center")], null)],
            [], [], ["11oz", "15oz"], DateTimeOffset.UtcNow, "", true);
        await cache.SetAsync(PrintifyTemplateBuilder.JobKey(job.JobId), job, cancellationToken: TestContext.CancellationToken);
        CreateMockupTemplateRequestDto? saved = null;
        var mainId = Guid.NewGuid();
        mapService.Setup(x => x.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync([1, 2, 3]);
        templateService.Setup(x => x.CreateAsync(It.IsAny<CreateMockupTemplateRequestDto>(), true, It.IsAny<CancellationToken>()))
            .Callback<CreateMockupTemplateRequestDto, bool, CancellationToken>((request, _, _) => saved = request)
            .ReturnsAsync(Result.Success(Response(mainId)));
        templateService.Setup(x => x.ListSystemAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success<IReadOnlyList<MockupTemplateResponseDto>>([Response(mainId)]));

        var result = await Builder().CreateAsync(job.JobId, new CreatePrintifyTemplateRequestDto(
            new Dictionary<string, string> { ["center"] = "front (center)" }, [], "Ceramic mug", "mug", ["11oz"]), TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        saved.Should().Match<CreateMockupTemplateRequestDto>(request => !request.AllowRecolor && request.GarmentColor == null);
        (saved!.Curve, saved.PrintifyBox, saved.Place).Should().Be((curve, box, "center"));
        addedLinks.Should().ContainSingle().Which.DefaultSizes.Should().Equal("11oz");
    }

    private async Task<PrintifyTemplateJobDto> MugOfEveryPlaceAsync()
    {
        PrintifyCameraCandidateDto Photo(string place) => new($"{place} ({place})", $"https://cdn/{place}.jpg", 2048, 2048, 650, 500, 740, 950,
            new MockupCurve(650, 500, 740, 950, 88, 12, 20, 0.64), new MockupPrintBox(0.1, 0, 0.29, 1), place);
        var job = new PrintifyTemplateJobDto(Guid.NewGuid(), "done", null, null, Blueprint, "Ceramic Mug", null, Provider, "Printify Choice", null, ["front"], [],
            [new PrintifySideResultDto("front", "front", [Photo("center"), Photo("left"), Photo("right")], null)], [], [], ["11oz"], DateTimeOffset.UtcNow, "", true);
        await cache.SetAsync(PrintifyTemplateBuilder.JobKey(job.JobId), job, cancellationToken: TestContext.CancellationToken);
        return job;
    }

    [TestMethod]
    public async Task CreateAsync_RoundProduct_IsOneTemplateOfThePlacesChosen()
    {
        var job = await MugOfEveryPlaceAsync();
        var mainId = Guid.NewGuid();
        var requests = new List<CreateMockupTemplateRequestDto>();
        mapService.Setup(x => x.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync([1, 2, 3]);
        templateService.Setup(x => x.CreateAsync(It.IsAny<CreateMockupTemplateRequestDto>(), true, It.IsAny<CancellationToken>()))
            .Callback<CreateMockupTemplateRequestDto, bool, CancellationToken>((request, _, _) => requests.Add(request))
            .ReturnsAsync((CreateMockupTemplateRequestDto request, bool _, CancellationToken _) =>
                Result.Success(Response(request.MainTemplateId is null ? mainId : Guid.NewGuid())));
        templateService.Setup(x => x.ListSystemAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success<IReadOnlyList<MockupTemplateResponseDto>>([Response(mainId)]));

        var result = await Builder().CreateAsync(job.JobId, new CreatePrintifyTemplateRequestDto(new Dictionary<string, string>
        {
            ["right"] = "right (right)", ["left"] = "left (left)", ["center"] = "center (center)",
        }, [], "Ceramic mug", "mug"), TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        requests.Select(request => (request.Place, request.View, request.Name, request.MainTemplateId)).Should().Equal(
            ("center", "front", "Ceramic mug", null), ("left", "left", "Ceramic mug - Left", mainId), ("right", "right", "Ceramic mug - Right", mainId));
        addedLinks.Should().ContainSingle();
    }

    [TestMethod]
    public async Task CreateAsync_RoundProduct_WithoutAPlace_OrWithAPhotoOfAnotherPlace_IsRefused()
    {
        var job = await MugOfEveryPlaceAsync();

        var none = await Builder().CreateAsync(job.JobId, new CreatePrintifyTemplateRequestDto(new Dictionary<string, string>(), [], "Mug", "mug"), TestContext.CancellationToken);
        var wrong = await Builder().CreateAsync(job.JobId, new CreatePrintifyTemplateRequestDto(
            new Dictionary<string, string> { ["left"] = "right (right)" }, [], "Mug", "mug"), TestContext.CancellationToken);

        none.Error.Message.Should().Contain("at least one place");
        wrong.Error.Message.Should().Contain("left");
    }

    // ---- Its products are made side by side ----

    // Does not wait, and keeps what it was asked to wait.
    private sealed class NoWaiting : TimeProvider
    {
        public System.Collections.Concurrent.ConcurrentQueue<double> Waits { get; } = new();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Waits.Enqueue(dueTime.TotalSeconds);
            return base.CreateTimer(callback, state, TimeSpan.Zero, period);
        }
    }

    private static PrintifyProduct Product(string id, params PrintifyProductImage[] productImages) =>
        new(id, "probe", false, null, null, [], [], productImages);

    private Moq.Language.Flow.ISetup<IPrintifyClient, Task<PrintifyProduct>> WhenMaking(string sheet) =>
        printify.Setup(x => x.CreateProbeProductAsync(It.IsAny<string>(), Shop, It.Is<PrintifyProbeProduct>(probe => probe.ImageId == sheet), It.IsAny<CancellationToken>()));

    private void ReadsEveryPhoto()
    {
        calibrator.Setup(x => x.DownloadMockupAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string url, CancellationToken _) => System.Text.Encoding.UTF8.GetBytes(url));
        calibrator.Setup(x => x.DetectPrintArea(It.IsAny<byte[]>(), It.IsAny<byte[]>()))
            .Returns(new PrintAreaDetection(new PrintAreaOnPhoto(680, 600, 690, 862), 2048, 2048, null));
        calibrator.Setup(x => x.MeasureFabric(It.IsAny<byte[]>(), It.IsAny<byte[]>(), It.IsAny<PrintAreaOnPhoto>()))
            .Returns(new FabricMeasurement("#F0F0F0", "#FFFFFF"));
        images.Setup(x => x.UploadImageWithMetadataAsync(It.IsAny<UploadFileDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PublicImageUploadResult("https://cdn/uploaded.jpg", 2048, 2048));
    }

    private async Task<PrintifyTemplateJobDto> QueuedShirtAsync() =>
        (await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front"]), TestContext.CancellationToken)).Value;

    private async Task<PrintifyTemplateJobDto> RunShirtAsync(PrintifyTemplateJobDto job)
    {
        await Builder().RunAsync(job.JobId, TestContext.CancellationToken);
        return (await Builder().GetAsync(job.JobId, TestContext.CancellationToken)).Value;
    }

    [TestMethod]
    public async Task RunAsync_MakesItsProductsTogether_AndIsDoneBeforeTheyAreDeleted()
    {
        var job = await QueuedShirtAsync();
        ReadsEveryPhoto();
        // The sheet's product is only answered once the bare one is asked for.
        var bareAsked = new TaskCompletionSource();
        WhenMaking("sheet").Returns(async () =>
        {
            await bareAsked.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);
            return Product("A", Image("A", 2, "front", 2));
        });
        WhenMaking("blank").Callback(() => bareAsked.SetResult()).ReturnsAsync(Product("B", Image("B", 2, "front", 2)));
        var statuses = new System.Collections.Concurrent.ConcurrentBag<string>();
        printify.Setup(x => x.DeleteProductAsync(It.IsAny<string>(), Shop, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(async () => statuses.Add((await cache.GetAsync<PrintifyTemplateJobDto>(PrintifyTemplateBuilder.JobKey(job.JobId), TestContext.CancellationToken))!.Status));

        var after = await RunShirtAsync(job);

        after.Status.Should().Be("done", after.Error);
        statuses.Should().Equal("done", "done");
    }

    [TestMethod]
    public async Task RunAsync_OneProductFailingWhileAnotherIsMade_DeletesTheOther()
    {
        var job = await QueuedShirtAsync();
        var failed = new TaskCompletionSource();
        WhenMaking("sheet").Returns(async () =>
        {
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);
            await Task.Yield();
            return Product("A", Image("A", 2, "front", 2));
        });
        WhenMaking("blank").Callback(() => failed.SetResult()).ThrowsAsync(new PrintifyApiException(PrintifyFailureKind.Unavailable, "down"));

        var after = await RunShirtAsync(job);

        after.Status.Should().Be("failed");
        printify.Verify(x => x.DeleteProductAsync(It.IsAny<string>(), Shop, "A", It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task RunAsync_SheetsGoneFromTheAccount_AreUploadedAgainOnceForAllProducts()
    {
        var job = await QueuedShirtAsync();
        ReadsEveryPhoto();
        var uploads = 0;
        printify.Setup(x => x.UploadImageContentsAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string name, byte[] _, CancellationToken _) =>
                new PrintifyUploadedImage((uploads++ < 2 ? "old-" : "new-") + (name.Contains("calibration") ? "sheet" : "blank"), 1200, 1200));
        var gone = new PrintifyApiException(PrintifyFailureKind.Rejected, "Printify returned 400.", "Image not found");
        WhenMaking("old-sheet").ThrowsAsync(gone);
        WhenMaking("old-blank").ThrowsAsync(gone);
        WhenMaking("new-sheet").ReturnsAsync(Product("A", Image("A", 2, "front", 2)));
        WhenMaking("new-blank").ReturnsAsync(Product("B", Image("B", 2, "front", 2)));

        var after = await RunShirtAsync(job);

        after.Status.Should().Be("done", after.Error);
        uploads.Should().Be(4);
    }

    [TestMethod]
    public async Task RunAsync_TooManyRequests_AsksForTheProductAgainAfterAPause()
    {
        var job = await QueuedShirtAsync();
        ReadsEveryPhoto();
        var asked = 0;
        WhenMaking("sheet").ReturnsAsync(() => asked++ == 0
            ? throw new PrintifyApiException(PrintifyFailureKind.RateLimited, "Printify returned 429.")
            : Product("A", Image("A", 2, "front", 2)));
        WhenMaking("blank").ReturnsAsync(Product("B", Image("B", 2, "front", 2)));

        var after = await RunShirtAsync(job);

        after.Status.Should().Be("done", after.Error);
        clock.Waits.Should().Equal(5);
    }

    [TestMethod]
    public async Task RunAsync_MockupsNotReadyYet_AreAskedForSoonAndThenLessOften()
    {
        var job = await QueuedShirtAsync();
        ReadsEveryPhoto();
        WhenMaking("sheet").ReturnsAsync(Product("A"));
        WhenMaking("blank").ReturnsAsync(Product("B", Image("B", 2, "front", 2)));
        var asked = 0;
        printify.Setup(x => x.GetProductAsync(It.IsAny<string>(), Shop, "A", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => ++asked < 3 ? Product("A") : Product("A", Image("A", 2, "front", 2)));

        var after = await RunShirtAsync(job);

        after.Status.Should().Be("done", after.Error);
        clock.Waits.Should().Equal(1, 1.5, 2);
    }

    [TestMethod]
    public async Task RunAsync_MockupsNeverReady_FailsAfterAboutHalfAMinute()
    {
        var job = await QueuedShirtAsync();
        WhenMaking("sheet").ReturnsAsync(Product("A"));
        WhenMaking("blank").ReturnsAsync(Product("B", Image("B", 2, "front", 2)));
        printify.Setup(x => x.GetProductAsync(It.IsAny<string>(), Shop, "A", It.IsAny<CancellationToken>())).ReturnsAsync(Product("A"));

        var after = await RunShirtAsync(job);

        after.Error.Should().Contain("made no mock-ups");
        clock.Waits.Sum().Should().BeInRange(30, 40);
        printify.Verify(x => x.DeleteProductAsync(It.IsAny<string>(), Shop, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [TestMethod]
    [DataRow(2, "done")]
    [DataRow(3, "failed")]
    public async Task RunAsync_PhotoThatMisses_IsAskedForAgainAFewTimes(int misses, string status)
    {
        var job = await QueuedShirtAsync();
        ReadsEveryPhoto();
        WhenMaking("sheet").ReturnsAsync(Product("A", Image("A", 2, "front", 2)));
        WhenMaking("blank").ReturnsAsync(Product("B", Image("B", 2, "front", 2)));
        var asked = 0;
        calibrator.Setup(x => x.DownloadMockupAsync(It.Is<string>(url => url.Contains("/A/")), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => asked++ < misses ? throw new HttpRequestException("Printify returned 503 for a mock-up photo.") : [1]);

        var after = await RunShirtAsync(job);

        after.Status.Should().Be(status);
        if (status == "failed")
            after.Error.Should().Contain("reading the mock-ups");
        clock.Waits.Should().Equal(1, 2);
    }

    [TestMethod]
    [DataRow(2048, false, "https://cdn/linked.jpg")]
    [DataRow(1200, false, "https://cdn/uploaded.jpg")]
    [DataRow(2048, true, "https://cdn/uploaded.jpg")]
    public async Task RunAsync_PhotoIsStoredFromPrintifysLink_UnlessThatFailsOrIsNotThePhotoMeasured(int width, bool fails, string expected)
    {
        var job = await QueuedShirtAsync();
        ReadsEveryPhoto();
        WhenMaking("sheet").ReturnsAsync(Product("A", Image("A", 2, "front", 2)));
        WhenMaking("blank").ReturnsAsync(Product("B", Image("B", 2, "front", 2)));
        calibrator.Setup(x => x.PhotoUrl(It.IsAny<string>())).Returns((string url) => url + "&s=2048");
        images.Setup(x => x.UploadImageFromUrlAsync(It.Is<string>(url => url.Contains("/B/") && url.EndsWith("&s=2048")), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => fails ? throw new InvalidOperationException("Cloudinary could not store the image") : new PublicImageUploadResult("https://cdn/linked.jpg", width, 2048));

        var after = await RunShirtAsync(job);

        after.Status.Should().Be("done", after.Error);
        after.Sides[0].Candidates.Should().ContainSingle().Which.PhotoUrl.Should().Be(expected);
        images.Verify(x => x.UploadImageWithMetadataAsync(It.IsAny<UploadFileDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            expected.Contains("linked") ? Times.Never() : Times.Once());
    }

    [TestMethod]
    public async Task CreateAsync_PhotoThatCannotBeReadBack_SavesNothing()
    {
        var job = await FinishedJobAsync("front", "back");
        mapService.Setup(x => x.DownloadAsync("https://cdn/front.jpg", It.IsAny<CancellationToken>())).ReturnsAsync([1, 2, 3]);
        mapService.Setup(x => x.DownloadAsync("https://cdn/back.jpg", It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("gone"));

        var result = await Builder().CreateAsync(job.JobId, new CreatePrintifyTemplateRequestDto(
            new Dictionary<string, string> { ["front"] = "front", ["back"] = "back" }, ["White"], "Bella Heavy", "tshirt"), TestContext.CancellationToken);

        result.IsFailure.Should().BeTrue();
        unitOfWork.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---- The photos are prepared for saving while the job goes on and the admin looks at them ----

    private List<(string Photo, bool Round)> PreparesAhead()
    {
        var prepared = new List<(string, bool)>();
        mapService.SetupGet(x => x.IsAvailable).Returns(true);
        mapService.Setup(x => x.PrepareAheadAsync(It.IsAny<byte[]>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Callback<byte[], bool, CancellationToken>((photo, round, _) => prepared.Add((System.Text.Encoding.UTF8.GetString(photo), round)))
            .Returns(Task.CompletedTask);
        return prepared;
    }

    private async Task<PrintifyTemplateJobDto> QueuedShirtOfTwoSidesAsync()
    {
        var job = (await Builder().StartAsync(new StartPrintifyTemplateJobRequestDto(Blueprint, Provider, ["front", "back"]), TestContext.CancellationToken)).Value;
        ReadsEveryPhoto();
        WhenMaking("sheet").ReturnsAsync(Product("A", Image("A", 2, "front", 2), Image("A", 2, "front-2", 2), Image("A", 2, "back", 2)));
        WhenMaking("blank").ReturnsAsync(Product("B", Image("B", 2, "front", 2), Image("B", 2, "front-2", 2), Image("B", 2, "back", 2)));
        return job;
    }

    [TestMethod]
    public async Task RunAsync_PreparesThePhotosTheDialogHasChosen_AndKeepsThePhotosStored()
    {
        var job = await QueuedShirtOfTwoSidesAsync();
        var prepared = PreparesAhead();
        var bare = Image("B", 2, "front", 2).Src;

        var after = await RunShirtAsync(job);

        after.Status.Should().Be("done", after.Error);
        prepared.Should().Equal((bare, false), (Image("B", 2, "back", 2).Src, false));
        mapService.Verify(x => x.KeepPhoto("https://cdn/uploaded.jpg", It.Is<byte[]>(photo => System.Text.Encoding.UTF8.GetString(photo) == bare)), Times.Once);
    }

    [TestMethod]
    public async Task RunAsync_PhotoThatCannotBePreparedAhead_GoesOnWithTheOthers()
    {
        var job = await QueuedShirtOfTwoSidesAsync();
        var prepared = PreparesAhead();
        mapService.Setup(x => x.PrepareAheadAsync(It.Is<byte[]>(photo => System.Text.Encoding.UTF8.GetString(photo).EndsWith("=front")), false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("The model failed"));

        var after = await RunShirtAsync(job);

        after.Status.Should().Be("done", after.Error);
        prepared.Should().ContainSingle();
    }

    [TestMethod]
    public async Task RunAsync_JobSavedOrDismissedMeanwhile_PreparesNoMorePhotos()
    {
        var job = await QueuedShirtOfTwoSidesAsync();
        mapService.SetupGet(x => x.IsAvailable).Returns(true);
        mapService.Setup(x => x.PrepareAheadAsync(It.IsAny<byte[]>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                var key = PrintifyTemplateBuilder.JobKey(job.JobId);
                while ((await cache.GetAsync<PrintifyTemplateJobDto>(key, TestContext.CancellationToken))!.Status != "done")
                    await Task.Delay(5, TestContext.CancellationToken);
                await cache.RemoveAsync(key, TestContext.CancellationToken);
            });

        await Builder().RunAsync(job.JobId, TestContext.CancellationToken);

        mapService.Verify(x => x.PrepareAheadAsync(It.IsAny<byte[]>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task RunAsync_WithoutTheModel_PreparesNothing()
    {
        var job = await QueuedShirtOfTwoSidesAsync();
        var prepared = PreparesAhead();
        mapService.SetupGet(x => x.IsAvailable).Returns(false);

        (await RunShirtAsync(job)).Status.Should().Be("done");

        prepared.Should().BeEmpty();
    }

    [TestMethod]
    public void SuggestedCameras_AreTheFirstOfEachPlace_TheTemplatesOwnFirst()
    {
        PrintifyTemplateBuilder.SuggestedCameras([("left", "left"), ("context-1", "left"), ("right", "right"), ("front", "center"), ("context-2", "center")])
            .Should().Equal("front", "left", "right");
        PrintifyTemplateBuilder.SuggestedCameras([("front", "right")]).Should().Equal("front");
    }

    private async Task<PrintifyTemplateJobDto> FinishedJobAsync(params string[] views)
    {
        var job = new PrintifyTemplateJobDto(Guid.NewGuid(), "done", null, null, Blueprint, "Unisex Heavy Tee", null, Provider, "Printify Choice", null,
            views, ["White", "Black"],
            views.Select(view => new PrintifySideResultDto(view, view, [new PrintifyCameraCandidateDto(view, $"https://cdn/{view}.jpg", 2048, 2048, 600, 500, 700, 860)], null)).ToList(),
            [new PrintifyMeasuredColorDto("White", "#F0F0F0", "#FFFFFF"), new PrintifyMeasuredColorDto("Black", "#202020", "#232424")],
            [], ["S", "M", "L", "XL"], DateTimeOffset.UtcNow);
        await cache.SetAsync(PrintifyTemplateBuilder.JobKey(job.JobId), job);
        return job;
    }

    private static MockupTemplateResponseDto Response(Guid id) =>
        new(id, "Bella Heavy", "tshirt", "https://cdn/x.jpg", null, "{}", 2048, 2048, 0, true, false, true, true, null, null);

    [TestMethod]
    public async Task CreateAsync_SavesTheTemplateItsSidesLinkAndColorsInOneTransaction()
    {
        var job = await FinishedJobAsync("front", "back");
        var mainId = Guid.NewGuid();
        var requests = new List<CreateMockupTemplateRequestDto>();
        mapService.Setup(x => x.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync([1, 2, 3]);
        templateService.Setup(x => x.CreateAsync(It.IsAny<CreateMockupTemplateRequestDto>(), true, It.IsAny<CancellationToken>()))
            .Callback<CreateMockupTemplateRequestDto, bool, CancellationToken>((request, _, _) => requests.Add(request))
            .ReturnsAsync((CreateMockupTemplateRequestDto request, bool _, CancellationToken _) =>
                Result.Success(Response(request.MainTemplateId is null ? mainId : Guid.NewGuid())));
        templateService.Setup(x => x.ListSystemAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success<IReadOnlyList<MockupTemplateResponseDto>>([Response(mainId)]));

        var result = await Builder().CreateAsync(job.JobId, new CreatePrintifyTemplateRequestDto(
            new Dictionary<string, string> { ["front"] = "front", ["back"] = "back" }, ["White", "Black"], "Bella Heavy", "tshirt", ["M", "L", "4XL"]));

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        requests.Should().HaveCount(2);
        requests[0].Should().Match<CreateMockupTemplateRequestDto>(request => request.MainTemplateId == null && request.X == 600 && request.Width == 700 && request.AllowRecolor);
        requests[1].Should().Match<CreateMockupTemplateRequestDto>(request => request.MainTemplateId == mainId && request.View == "back" && request.FromPrintify);
        addedLinks.Should().ContainSingle().Which.Should().Match<MockupTemplatePrintifyLink>(link =>
            link.MockupTemplateId == mainId && link.BlueprintId == Blueprint && link.PrintProviderId == Provider && link.UpdatedBy == adminId
            && link.DefaultSizes.SequenceEqual(new[] { "M", "L" }));
        addedColors.Select(row => (row.PrintifyName, row.Hex)).Should().Equal(("White", "#FFFFFF"), ("Black", "#232424"));
        transaction.Verify(x => x.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task CreateAsync_ASideFailing_RollsBackAndLinksNothing()
    {
        var job = await FinishedJobAsync("front", "back");
        mapService.Setup(x => x.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync([1, 2, 3]);
        templateService.Setup(x => x.CreateAsync(It.IsAny<CreateMockupTemplateRequestDto>(), true, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CreateMockupTemplateRequestDto request, bool _, CancellationToken _) => request.MainTemplateId is null
                ? Result.Success(Response(Guid.NewGuid()))
                : Result.Failure<MockupTemplateResponseDto>(Error.Validation("too dark")));

        var result = await Builder().CreateAsync(job.JobId, new CreatePrintifyTemplateRequestDto(
            new Dictionary<string, string> { ["front"] = "front", ["back"] = "back" }, ["Black"], "Bella Heavy", "tshirt"));

        result.IsFailure.Should().BeTrue();
        transaction.Verify(x => x.RollbackAsync(It.IsAny<CancellationToken>()), Times.Once);
        transaction.Verify(x => x.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
        addedLinks.Should().BeEmpty();
    }

    [TestMethod]
    public async Task CreateAsync_CameraThatWasNotMeasured_IsRefused()
    {
        var job = await FinishedJobAsync("front");

        var result = await Builder().CreateAsync(job.JobId, new CreatePrintifyTemplateRequestDto(
            new Dictionary<string, string> { ["front"] = "front-2" }, [], "Bella Heavy", "tshirt"));

        result.Error.Message.Should().Contain("front");
        unitOfWork.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public void CameraOf_ReadsTheCameraLabel()
    {
        PrintifyTemplateBuilder.CameraOf("https://images.printify.com/mockup/p/12/345/x.jpg?camera_label=Front-2&s=400").Should().Be("front-2");
        PrintifyTemplateBuilder.CameraOf("https://images.printify.com/mockup/p/12/345/x.jpg").Should().Be("345");
        PrintifyTemplateBuilder.VariantIdOf("https://images.printify.com/mockup/p/12/345/x.jpg").Should().Be(12);
        PrintifyTemplateBuilder.ViewOfCamera("back-2", null).Should().Be("back");
        PrintifyTemplateBuilder.ViewOfCamera("person-1", "front").Should().Be("front");
        PrintifyTemplateBuilder.ViewOfCamera("folded", null).Should().BeNull();
        PrintifyTemplateBuilder.ViewOfCamera("person-1", "left_sleeve_dtf").Should().Be("left");
    }

    [TestMethod]
    public void PositionIn_FindsTheAreaWithOrWithoutHowItIsPrinted()
    {
        string[] dtf = ["front_dtf", "back_dtf", "left_sleeve_dtf", "right_sleeve_dtf"];
        PrintifyTemplateBuilder.PositionIn("front", dtf).Should().Be("front_dtf");
        PrintifyTemplateBuilder.PositionIn("left", dtf).Should().Be("left_sleeve_dtf");
        PrintifyTemplateBuilder.PositionIn("front", ["front_dtf", "front"]).Should().Be("front");
        PrintifyTemplateBuilder.PositionIn("back", ["front", "neck"]).Should().BeNull();
        PrintifyTemplateBuilder.PositionIn("front", ["front_left_chest"]).Should().BeNull();
        PrintifyTemplateBuilder.PositionIn("front", ["front_side_dtf", "neck_outer"]).Should().Be("front_side_dtf");
        PrintifyTemplateBuilder.PositionIn("back", ["back_side"]).Should().Be("back_side");
        PrintifyTemplateBuilder.PositionIn("back", ["back_neck", "front"]).Should().BeNull();
        PrintifyTemplateBuilder.PositionIn("right", ["right_sleeve_embroidery"]).Should().Be("right_sleeve_embroidery");
    }

    [TestMethod]
    public void OnePerHex_TwoToneCapsWithAWhiteFront_KeepWhiteOnly_AndSaySo()
    {
        // Foam Trucker Hat: the front of every two-tone color is the same white foam.
        PrintifyMeasuredColorDto[] measured =
        [
            new("Black/White", "#FFFFFF", "#FFFFFF"), new("White", "#FFFFFF", "#ffffff"), new("Black", "#2C2C2C", "#2C2C2C"),
            new("Light Pink/White", "#FFFFFF", "#FFFFFF"), new("Red", "#DE1C4B", "#DE1C4B"),
        ];

        PrintifyTemplateBuilder.OnePerHex(measured, "White").Select(color => color.Name).Should().Equal("White", "Black", "Red");
        PrintifyTemplateBuilder.SameHexWarnings(measured, "White").Should().ContainSingle()
            .Which.Should().Be("Black/White, Light Pink/White look the same as White where the design is printed (#FFFFFF), so only White is kept as a color of this blueprint.");
    }

    [TestMethod]
    public void OnePerHex_NoWhite_KeepsTheColorOfOneTone()
    {
        PrintifyMeasuredColorDto[] measured = [new("Navy/White", "#1F2A44", "#1F2A44"), new("Navy", "#1F2A44", "#1F2A44")];

        PrintifyTemplateBuilder.OnePerHex(measured, "Natural").Should().ContainSingle().Which.Name.Should().Be("Navy");
        PrintifyTemplateBuilder.SameHexWarnings([measured[1]], "Natural").Should().BeEmpty();
    }

    [TestMethod]
    public void FrontDecorations_SayWhetherTheProviderPrintsAndEmbroidersTheFront()
    {
        PrintifyCatalogVariant[] trucker = [new(1, "White", "White", "One size", [new("front", 1890, 765, "embroidery"), new("front_dtf", 1650, 750, "dtf")])];
        PrintifyCatalogVariant[] snapback = [new(1, "White", "White", "One size", [new("front", 1200, 675, "embroidery"), new("back_hat_embroidery", 600, 300, "embroidery")])];
        PrintifyCatalogVariant[] shirt = [new(1, "M", "White", "M", [new("front", 3600, 4500, "dtg"), new("back", 3600, 4500, "dtg")])];

        PrintifyTemplateBuilder.FrontDecorations(trucker).Should().Be((true, true));
        PrintifyTemplateBuilder.FrontDecorations(snapback).Should().Be((false, true));
        PrintifyTemplateBuilder.FrontDecorations(shirt).Should().Be((true, false));
    }

    [TestMethod]
    public void EmbroideredOf_AsAskedWhenTheProviderDoesIt_ElseOnlyWhenItCannotPrint()
    {
        var both = Job() with { CanPrint = true, CanEmbroider = true };
        var printOnly = Job() with { CanPrint = true, CanEmbroider = false };
        var embroideryOnly = Job() with { CanPrint = false, CanEmbroider = true };

        PrintifyTemplateBuilder.EmbroideredOf(both, asked: true, kept: null).Value.Should().BeTrue();
        PrintifyTemplateBuilder.EmbroideredOf(both, asked: null, kept: null).Value.Should().BeFalse("printing is the default");
        PrintifyTemplateBuilder.EmbroideredOf(both, asked: null, kept: true).Value.Should().BeTrue("a template measured again keeps its own");
        PrintifyTemplateBuilder.EmbroideredOf(embroideryOnly, asked: null, kept: null).Value.Should().BeTrue();
        PrintifyTemplateBuilder.EmbroideredOf(printOnly, asked: true, kept: null).Error.Message.Should().Contain("does not embroider");
        PrintifyTemplateBuilder.EmbroideredOf(embroideryOnly, asked: false, kept: null).Error.Message.Should().Contain("only embroiders");
    }

    private static PrintifyTemplateJobDto Job() => new(Guid.NewGuid(), "done", null, null, 1735, "Foam Trucker Hat", null, 99, "Printify Choice",
        null, ["front"], ["White"], [], [], [], ["One size"], DateTimeOffset.UnixEpoch);

    [TestMethod]
    public void MeasuredPositionIn_ACapPrintedAndEmbroidered_IsMeasuredWhereItIsPrinted_WhateverTheNames()
    {
        // Foam Trucker Hat on Printify Choice: "front" is embroidered, "front_dtf" printed.
        PrintifyPlaceholder[] trucker = [new("front", 1890, 765, "embroidery"), new("front_dtf", 1650, 750, "dtf")];
        PrintifyTemplateBuilder.MeasuredPositionIn("front", trucker).Should().Be("front_dtf");
        // Low Profile Baseball Cap on Printify Choice: the other way round.
        PrintifyPlaceholder[] lowProfile = [new("front_embroidery", 1650, 600, "embroidery"), new("front", 1500, 600, "dtf")];
        PrintifyTemplateBuilder.MeasuredPositionIn("front", lowProfile).Should().Be("front");
        // Only embroidered: still tried, and the job then says why nothing was found.
        PrintifyTemplateBuilder.MeasuredPositionIn("front", [new("front", 1890, 765, "embroidery")]).Should().Be("front");
        // A placeholder cached before decoration methods were read is told apart by its name.
        new PrintifyPlaceholder("back_hat_embroidery", 600, 300).IsEmbroidery.Should().BeTrue();
        new PrintifyPlaceholder("front", 600, 300).IsEmbroidery.Should().BeFalse();
    }

    [TestMethod]
    public void AspectWarning_OnlyWhenTheShapeIsOff()
    {
        PrintifyTemplateBuilder.AspectWarning("front", "front", new PrintAreaOnPhoto(0, 0, 690, 862), new PrintifyPlaceholder("front", 3600, 4500)).Should().BeNull();
        PrintifyTemplateBuilder.AspectWarning("front", "front", new PrintAreaOnPhoto(0, 0, 800, 800), new PrintifyPlaceholder("front", 3600, 4500)).Should().Contain("Check the provider");
    }
}
