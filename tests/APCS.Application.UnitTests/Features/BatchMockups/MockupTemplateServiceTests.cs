using System.Text.Json;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.UnitTests.TestSupport;
using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.BatchMockups;
using APCS.Application.Features.BatchMockups.Common;
using APCS.Application.Features.BatchMockups.Dtos.Request;
using APCS.Application.Features.BatchMockups.Dtos.Response;
using APCS.Application.Features.BatchMockups.Validators;
using APCS.Domain.Entities;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using MockQueryable.Moq;
using Moq;

namespace APCS.Application.UnitTests.Features.BatchMockups;

[TestClass]
public sealed class MockupTemplateServiceTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task ListAsync_WhenProductTypeGiven_ReturnsOnlyMatchingActive()
    {
        var repository = TemplateRepository(
            new MockupTemplate { Id = Guid.NewGuid(), Name = "Tee A", ProductType = "tshirt", BaseImageUrl = "https://x/a.jpg", PrintAreaConfig = "{}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true, UsageCount = 1 },
            new MockupTemplate { Id = Guid.NewGuid(), Name = "Mug A", ProductType = "mug", BaseImageUrl = "https://x/b.jpg", PrintAreaConfig = "{}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true, UsageCount = 9 },
            new MockupTemplate { Id = Guid.NewGuid(), Name = "Tee Off", ProductType = "tshirt", BaseImageUrl = "https://x/c.jpg", PrintAreaConfig = "{}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = false, UsageCount = 99 });

        var result = await CreateService(Guid.NewGuid(), templates: repository).ListAsync("TSHIRT");

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().ContainSingle().Which.Name.Should().Be("Tee A");
    }

    [TestMethod]
    public async Task ListAsync_LeavesModelPhotosOut()
    {
        var repository = TemplateRepository(
            new MockupTemplate { Id = Guid.NewGuid(), Name = "Tee A", ProductType = "tshirt", BaseImageUrl = "https://x/a.jpg", PrintAreaConfig = "{}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true, Kind = MockupRules.GarmentKind },
            new MockupTemplate { Id = Guid.NewGuid(), Name = "Model A", ProductType = "tshirt", BaseImageUrl = "https://x/m.jpg", PrintAreaConfig = "{}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true, Kind = MockupRules.ModelKind });

        var result = await CreateService(Guid.NewGuid(), templates: repository).ListAsync("tshirt");

        result.Value.Should().ContainSingle().Which.Name.Should().Be("Tee A");
    }

    [TestMethod]
    public async Task ApplyAsync_ModelPhoto_IsNotATemplateABatchCanSelect()
    {
        var userId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var batches = MockBatches(new BatchJob { Id = batchId, UserId = userId, Name = "B", Status = "Draft", Config = "{}" });
        var templates = TemplateRepository(new MockupTemplate
        {
            Id = templateId, Name = "Model", ProductType = "tshirt", BaseImageUrl = "https://x/m.jpg", PrintAreaConfig = "{}",
            OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true, Kind = MockupRules.ModelKind
        });

        var result = await CreateService(userId, templates, batches, MockRows(), MockProducts())
            .ApplyAsync(batchId, new ApplyMockupTemplatesRequestDto([templateId]));

        result.IsFailure.Should().BeTrue();
        result.Error.Type.Should().Be(APCS.Common.Models.ErrorType.NotFound);
    }

    [TestMethod]
    public async Task UpdateAsync_ModelPhoto_IsChangedOnlyThroughItsOwnEndpoints()
    {
        var userId = Guid.NewGuid();
        var id = Guid.NewGuid();
        var templates = TemplateRepository(new MockupTemplate
        {
            Id = id, UserId = userId, Name = "Model", ProductType = "tshirt", BaseImageUrl = "https://x/m.jpg", PrintAreaConfig = "{}",
            OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true, Kind = MockupRules.ModelKind
        });
        SetupGetById(templates, id);

        var result = await CreateService(userId, templates)
            .UpdateAsync(id, new UpdateMockupTemplateRequestDto("Model", "tshirt", 10, 10, 100, 100, null));

        result.IsFailure.Should().BeTrue();
        result.Error.Type.Should().Be(APCS.Common.Models.ErrorType.NotFound);
    }

    [TestMethod]
    public async Task ApplyAsync_WhenValid_StoresIdsInBatchConfig()
    {
        var userId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var batch = new BatchJob { Id = batchId, UserId = userId, Name = "B", Status = "Draft", Config = "{\"other\":\"keep\"}" };
        var batches = MockBatches(batch);
        var templates = TemplateRepository(
            new MockupTemplate { Id = templateId, Name = "Tee A", ProductType = "tshirt", BaseImageUrl = "https://x/a.jpg", PrintAreaConfig = "{}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true });
        var rows = MockRows(new BatchJobProduct { Id = Guid.NewGuid(), BatchJobId = batchId, ProductId = productId, Status = "Pending" });
        var products = MockProducts(new Product { Id = productId, UserId = userId, Name = "P", ProductType = "TSHIRT", InputDescription = "d", ProcessingStatus = "pending" });

        var result = await CreateService(userId, templates, batches, rows, products)
            .ApplyAsync(batchId, new ApplyMockupTemplatesRequestDto([templateId]));

        result.IsSuccess.Should().BeTrue();
        result.Value.TemplateIds.Should().ContainSingle().Which.Should().Be(templateId);
        batch.Config.Should().Contain("mockupTemplateIds").And.Contain("other");
    }

    [TestMethod]
    public async Task ApplyAsync_WhenBatchOfAnotherSeller_ReturnsNotFound()
    {
        var batches = MockBatches(new BatchJob { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), Name = "B", Status = "Draft", Config = "{}" });

        var result = await CreateService(Guid.NewGuid(), batches: batches)
            .ApplyAsync(Guid.NewGuid(), new ApplyMockupTemplatesRequestDto([Guid.NewGuid()]));

        result.IsSuccess.Should().BeFalse();
        result.Error.Type.Should().Be(APCS.Common.Models.ErrorType.NotFound);
    }

    [TestMethod]
    public async Task ApplyAsync_WhileJobIsGenerating_ReturnsConflict()
    {
        var userId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var batches = MockBatches(new BatchJob { Id = batchId, UserId = userId, Name = "B", Status = "Queued", Config = "{}" });

        var result = await CreateService(userId, batches: batches)
            .ApplyAsync(batchId, new ApplyMockupTemplatesRequestDto([Guid.NewGuid()]));

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("BatchMockups.JobGenerating");
    }

    [TestMethod]
    public async Task ApplyAsync_AfterJobCompleted_StoresSelection()
    {
        var userId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var batch = new BatchJob { Id = batchId, UserId = userId, Name = "B", Status = "completed", Config = "{}" };
        var templates = TemplateRepository(new MockupTemplate
        {
            Id = templateId, Name = "Tee", ProductType = "tshirt", BaseImageUrl = "https://x/a.jpg",
            PrintAreaConfig = "{}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true
        });

        var result = await CreateService(userId, templates: templates, batches: MockBatches(batch), rows: MockRows(), products: MockProducts())
            .ApplyAsync(batchId, new ApplyMockupTemplatesRequestDto([templateId]));

        result.IsSuccess.Should().BeTrue();
        batch.Config.Should().Contain(templateId.ToString());
    }

    [TestMethod]
    public async Task ApplyAsync_WhenEmptySelection_ReturnsFailure()
    {
        var result = await CreateService(Guid.NewGuid())
            .ApplyAsync(Guid.NewGuid(), new ApplyMockupTemplatesRequestDto([]));

        result.IsSuccess.Should().BeFalse();
    }

    [TestMethod]
    public async Task GetSelectionAsync_WhenOwnedBatch_ReturnsStoredIds()
    {
        var batchId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var batches = MockBatches(new BatchJob
        {
            Id = batchId,
            UserId = userId,
            Name = "B",
            Status = "draft",
            Config = $"{{\"mockupTemplateIds\":[\"{templateId:D}\"]}}"
        });

        var result = await CreateService(userId, batches: batches).GetSelectionAsync(batchId);

        result.IsSuccess.Should().BeTrue();
        result.Value.TemplateIds.Should().ContainSingle().Which.Should().Be(templateId);
    }

    [TestMethod]
    public async Task GetSelectionAsync_WhenUnauthenticated_ReturnsFailure()
    {
        var result = await CreateService(null).GetSelectionAsync(Guid.NewGuid());

        result.IsSuccess.Should().BeFalse();
    }

    [TestMethod]
    public async Task ApplyAsync_WhenTemplateInactive_ReturnsNotFound()
    {
        var userId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var batches = MockBatches(new BatchJob { Id = batchId, UserId = userId, Name = "B", Status = "draft", Config = "{}" });
        var templates = TemplateRepository(
            new MockupTemplate { Id = templateId, Name = "Old", ProductType = "mug", BaseImageUrl = "https://x/o.jpg", PrintAreaConfig = "{}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = false });

        var result = await CreateService(userId, templates: templates, batches: batches)
            .ApplyAsync(batchId, new ApplyMockupTemplatesRequestDto([templateId]));

        result.IsSuccess.Should().BeFalse();
        result.Error.Type.Should().Be(APCS.Common.Models.ErrorType.NotFound);
    }

    [TestMethod]
    public async Task ApplyAsync_WhenTooManyIds_ReturnsFailure()
    {
        var ids = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToList();

        var result = await CreateService(Guid.NewGuid())
            .ApplyAsync(Guid.NewGuid(), new ApplyMockupTemplatesRequestDto(ids));

        result.IsSuccess.Should().BeFalse();
    }

    [TestMethod]
    public async Task ApplyAsync_WhenIncompatibleType_ReturnsConflict()
    {
        var userId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var batches = MockBatches(new BatchJob { Id = batchId, UserId = userId, Name = "B", Status = "draft", Config = "{}" });
        var templates = TemplateRepository(
            new MockupTemplate { Id = templateId, Name = "Mug A", ProductType = "mug", BaseImageUrl = "https://x/m.jpg", PrintAreaConfig = "{}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true });
        var rows = MockRows(new BatchJobProduct { Id = Guid.NewGuid(), BatchJobId = batchId, ProductId = productId, Status = "pending" });
        var products = MockProducts(new Product { Id = productId, UserId = userId, Name = "Tee", ProductType = "tshirt", InputDescription = "d", ProcessingStatus = "pending" });

        var result = await CreateService(userId, templates: templates, batches: batches, rows: rows, products: products)
            .ApplyAsync(batchId, new ApplyMockupTemplatesRequestDto([templateId]));

        result.IsSuccess.Should().BeFalse();
        result.Error.Type.Should().Be(APCS.Common.Models.ErrorType.Conflict);
    }

    // ---- CreateAsync ----

    [TestMethod]
    public async Task CreateAsync_WhenValid_UploadsPhotoAndSavesTemplate()
    {
        var userId = Guid.NewGuid();
        var templates = TemplateRepository();
        var added = CaptureAdded(templates);
        var images = MockImages(uploadResult: new PublicImageUploadResult("https://cdn/x.jpg", 2000, 2000));

        var result = await CreateService(userId, templates: templates, images: images)
            .CreateAsync(new CreateMockupTemplateRequestDto("Classic Tee", "tshirt", 100, 100, 500, 500, SampleFile()));

        result.IsSuccess.Should().BeTrue();
        result.Value.BaseImageUrl.Should().Be("https://cdn/x.jpg");
        result.Value.IsMine.Should().BeTrue();
        added.Should().ContainSingle().Which.UserId.Should().Be(userId);
    }

    [TestMethod]
    public async Task CreateAsync_WhenNameTaken_ReturnsConflictAndDoesNotUpload()
    {
        var userId = Guid.NewGuid();
        var templates = TemplateRepository(
            new MockupTemplate { Id = Guid.NewGuid(), Name = "Classic Tee", ProductType = "tshirt", BaseImageUrl = "https://x/a.jpg", PrintAreaConfig = "{}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true });
        var images = MockImages();

        var result = await CreateService(userId, templates: templates, images: images)
            .CreateAsync(new CreateMockupTemplateRequestDto("classic tee", "tshirt", 0, 0, 100, 100, SampleFile()));

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("BatchMockups.DuplicateName");
        images.Verify(x => x.UploadImageWithMetadataAsync(It.IsAny<UploadFileDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task CreateAsync_WhenPositionOutsideUploadedImage_DeletesUploadAndReturnsValidationError()
    {
        var userId = Guid.NewGuid();
        var templates = TemplateRepository();
        var images = MockImages(uploadResult: new PublicImageUploadResult("https://cdn/x.jpg", 1000, 1000));

        var result = await CreateService(userId, templates: templates, images: images)
            .CreateAsync(new CreateMockupTemplateRequestDto("Big Print", "poster", 900, 900, 500, 500, SampleFile()));

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be(APCS.Common.Constants.ErrorCodes.Validation);
        images.Verify(x => x.DeleteImageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task CreateAsync_NameOfADeletedTemplate_IsFree_AndTheDeletedOneIsRenamed()
    {
        var deleted = MakeTemplate(Guid.NewGuid(), "mug");
        deleted.Name = "Ceramic Mug";
        deleted.IsActive = false;
        var templates = TemplateRepository(deleted);
        var added = CaptureAdded(templates);

        var result = await CreateService(Guid.NewGuid(), templates: templates, images: MockImages(uploadResult: new PublicImageUploadResult("https://cdn/x.jpg", 2000, 2000)))
            .CreateAsync(new CreateMockupTemplateRequestDto("ceramic mug", "mug", 100, 100, 500, 500, SampleFile()), cancellationToken: TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        added.Should().ContainSingle().Which.Name.Should().Be("ceramic mug");
        deleted.Name.Should().Be($"Ceramic Mug (deleted {deleted.Id.ToString("N")[..8]})");
        deleted.IsActive.Should().BeFalse();
        // Saved before the new one, as the database allows one template of a name.
        templates.Verify(x => x.UpdateAsync(deleted, true, It.IsAny<CancellationToken>()), Times.Once);
        TemplateNames.Given(deleted.Name).Should().Be("Ceramic Mug");
    }

    [TestMethod]
    public void DeletedName_FitsTheLongestNameThereCanBe() =>
        TemplateNames.Deleted(new string('x', MockupRules.MaximumNameLength), Guid.NewGuid()).Should().HaveLength(MockupRules.MaximumNameLength)
            .And.EndWith(")");

    // ---- The places of a round product ----

    // A mug with a photo of its center (the template), left and right, an approved design, and the job to make it in.
    private static (BatchJob Job, BatchJobProduct Row, Product Product, DesignImage Image, MockupTemplate[] Photos) MugOfThreePlaces(Guid userId)
    {
        var jobId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, jobId, "mug");
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        MockupTemplate Photo(int index, string place, string view)
        {
            var photo = MakeTemplate(ids[index], "mug");
            photo.Name = place;
            photo.PrintMapsVersion = 7;
            photo.PrintMapsSourceUrl = photo.BaseImageUrl;
            (photo.OutputWidthPx, photo.OutputHeightPx) = (2000, 2000);
            var config = WrapPlaces.With(MockupRules.WithCurve(MockupRules.WithView("""{"x":632,"y":627,"width":746,"height":935,"unit":"px"}""", view),
                new MockupCurve(632, 627, 746, 935, 88, 28, 56, 0.8543), new MockupPrintBox(index == 0 ? 0.344 : index == 1 ? 0.032 : 0.655, 0, 0.312, 1)), place);
            photo.PrintAreaConfig = MockupRules.WithViewLinks(config,
                index == 0 ? new Dictionary<string, Guid> { ["left"] = ids[1], ["right"] = ids[2] } : null, index == 0 ? null : ids[0]);
            return photo;
        }
        var job = new BatchJob { Id = jobId, UserId = userId, Name = "B", Status = "completed", Config = "{}" };
        return (job, row, product, image, [Photo(0, "center", "front"), Photo(1, "left", "left"), Photo(2, "right", "right")]);
    }

    private static WrapItemDto CopyAt(double center) => new(Math.Round(center - 0.1, 5), 0.1, 0.2, 0.8);

    [TestMethod]
    [DataRow(null, "left,right", DisplayName = "Both sides of the handle, unless arranged")]
    [DataRow("0.5", "center")]
    [DataRow("0.2,0.5,0.8", "center,left,right")]
    [DataRow("0.15,0.22", "left", DisplayName = "Two copies on one place")]
    public async Task GenerateAllAsync_RoundProduct_MakesAMockupOfEachPhotoACopyIsOn_OneOfThemLeading(string? copies, string expected)
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, photos) = MugOfThreePlaces(userId);
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);
        var (compositor, calls) = RecordingCompositor();
        var service = CreateService(userId, templates: TemplateRepository(photos), batches: MockBatches(job), rows: MockRows(row),
            products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: compositor);
        var wraps = copies is null ? null
            : new Dictionary<Guid, IReadOnlyList<WrapItemDto>> { [photos[0].Id] = copies.Split(',').Select(center => CopyAt(double.Parse(center, System.Globalization.CultureInfo.InvariantCulture))).ToList() };

        var applied = await service.ApplyAsync(job.Id, new ApplyMockupTemplatesRequestDto([photos[0].Id], TemplateWraps: wraps), TestContext.CancellationToken);
        var result = await service.GenerateAllAsync(job.Id, TestContext.CancellationToken);

        applied.IsSuccess.Should().BeTrue(applied.IsFailure ? applied.Error.Message : null);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        added.Select(mockup => photos.Single(photo => photo.Id == mockup.MockupTemplateId).Name).Should().BeEquivalentTo(expected.Split(','));
        var lead = expected.Contains("right") ? photos[2] : expected.Contains("left") ? photos[1] : photos[0];
        added.Where(mockup => mockup.Role == MockupSources.DefaultRole).Select(mockup => mockup.MockupTemplateId).Should().Equal(lead.Id);
        // Every photo is made from all the copies: those beside it are seen at its edges. Both are kept for Printify.
        var kept = WrapLayouts.Read(job.Config)[photos[0].Id];
        calls.Should().OnlyContain(placements => placements.Count == kept.Count && placements.All(placement => placement.OnPrint != null));
        result.Value.TemplateWraps![photos[0].Id].Should().Equal(kept);
    }

    [TestMethod]
    public async Task GenerateAllAsync_RoundProduct_MeasuresTheEdgesOfEachPhotoOnce()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, photos) = MugOfThreePlaces(userId);
        var maps = MockMapService();
        maps.Setup(x => x.MakeRimAsync(It.IsAny<string>(), It.IsAny<MockupCurve>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, MockupCurve curve, string _, CancellationToken _) => new MockupRim(curve, 499, 478));
        // One that can't be measured is made without its edges.
        maps.Setup(x => x.MakeRimAsync(It.IsAny<string>(), It.IsAny<MockupCurve>(), It.Is<string>(key => key.Contains(photos[2].Id.ToString("N"))), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("gone"));
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);
        var service = CreateService(userId, templates: TemplateRepository(photos), batches: MockBatches(job), rows: MockRows(row),
            products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: RecordingCompositor().Compositor, mapService: maps);

        await service.ApplyAsync(job.Id, new ApplyMockupTemplatesRequestDto([photos[0].Id]), TestContext.CancellationToken);
        await service.GenerateAllAsync(job.Id, TestContext.CancellationToken);
        await service.GenerateAllAsync(job.Id, TestContext.CancellationToken);

        added.Should().NotBeEmpty();
        MockupRules.RimOf(photos[0])!.Top.Should().Be(499);
        MockupRules.Layers(photos[1], image, null).Wrap!.RimMapKey.Should().EndWith("-7-rim");
        MockupRules.Layers(photos[2], image, null).Wrap!.Rim.Should().BeNull();
        maps.Verify(x => x.MakeRimAsync(It.IsAny<string>(), It.IsAny<MockupCurve>(), It.Is<string>(key => key.Contains(photos[0].Id.ToString("N"))), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    [DataRow("left")]
    [DataRow(null, DisplayName = "A round product with no places")]
    public async Task CreateAsync_RoundProductWithPlaces_HasItsEdgesMeasuredAtOnce(string? place)
    {
        var templates = TemplateRepository();
        var added = CaptureAdded(templates);
        var maps = MugMaps();
        maps.Setup(x => x.MakeRimAsync(It.IsAny<string>(), It.IsAny<MockupCurve>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, MockupCurve curve, string _, CancellationToken _) => new MockupRim(curve, 390, 380));

        var result = await CreateService(Guid.NewGuid(), templates: templates, images: MockImages(new PublicImageUploadResult("https://cdn/mug.jpg", 2000, 2000)), mapService: maps)
            .CreateAsync(new CreateMockupTemplateRequestDto("Mug", "mug", 700, 700, 600, 600, SampleFile(), Curve: new MockupCurve(700, 700, 600, 600, 88, 20, 30, 1),
                PrintifyBox: new MockupPrintBox(0.3, 0, 0.3, 1), Place: place), system: true, TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        (MockupRules.RimOf(added.Single())?.Top).Should().Be(place is null ? null : 390);
    }

    [TestMethod]
    [DataRow(700, true)]
    [DataRow(720, false, DisplayName = "Moved, what was measured no longer holds")]
    public async Task UpdateAsync_RoundProduct_KeepsWhatWasMeasuredOfItsEdges(int x, bool kept)
    {
        var template = MugTemplate(Guid.NewGuid(), new MockupCurve(700, 700, 600, 600, 88, 20, 30, 1));
        (template.UserId, template.IsSystemTemplate) = (null, true);
        template.PrintAreaConfig = MockupRules.WithRim(WrapPlaces.With(template.PrintAreaConfig, "center"),
            new MockupRim(MockupRules.CurveOf(template.PrintAreaConfig)!, 390, 380), template.PrintMapsVersion!.Value);

        var templates = TemplateRepository(template);
        SetupGetById(templates, template.Id, template);

        var result = await CreateService(Guid.NewGuid(), templates: templates, mapService: MugMaps())
            .UpdateAsync(template.Id, new UpdateMockupTemplateRequestDto("Mug", "mug", x, 700, 600, 600, null), system: true, TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        // Moved on its photo, the product is bent where it is now: its edges are measured again with the next mock-up.
        (MockupRules.RimOf(template) is not null).Should().Be(kept);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task GenerateAllAsync_APattern_IsLaidOnEveryPhotoAsOnePicture(bool made)
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, photos) = MugOfThreePlaces(userId);
        var maps = MockMapService();
        var copies = 0;
        var setup = maps.Setup(x => x.EnsureWrapSheetAsync(image.ImageUrl, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(),
            It.IsAny<Func<int, int, IEnumerable<(double X, double Y, double Width, double Height, double Rotation)>>>(), It.IsAny<CancellationToken>()));
        if (made)
            setup.Callback((string _, string _, string _, int _, int _, Func<int, int, IEnumerable<(double X, double Y, double Width, double Height, double Rotation)>> of, CancellationToken _) =>
                copies = of(100, 100).Count()).Returns(Task.CompletedTask);
        else
            setup.ThrowsAsync(new HttpRequestException("gone"));
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);
        var (compositor, calls) = RecordingCompositor();
        var service = CreateService(userId, templates: TemplateRepository(photos), batches: MockBatches(job), rows: MockRows(row),
            products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: compositor, mapService: maps);
        IReadOnlyList<WrapItemDto> items = [CopyAt(0.5) with { Height = 0.4, Pattern = new WrapPatternDto(WrapLayouts.Grid) }];

        await service.ApplyAsync(job.Id, new ApplyMockupTemplatesRequestDto([photos[0].Id],
            TemplateWraps: new Dictionary<Guid, IReadOnlyList<WrapItemDto>> { [photos[0].Id] = items }), TestContext.CancellationToken);
        var result = await service.GenerateAllAsync(job.Id, TestContext.CancellationToken);

        added.Should().HaveCount(made ? 3 : 0);
        result.Value.Errors.Should().HaveCount(made ? 0 : 1);
        if (!made)
            return;
        copies.Should().BeGreaterThan(8);
        calls.Should().OnlyContain(placements => placements.Count == 1 && placements[0].OverlayStorageKey.StartsWith($"design-images/{image.Id:N}-wrap-")
            && placements[0].OnPrint == new MockupPrintBox(0, 0, 1, 1) && placements[0].DesignWidthPx == WrapLayouts.SheetWidthPx);
    }

    [TestMethod]
    public async Task ApplyAsync_AnArrangementOffThePrint_IsRefused()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, _, photos) = MugOfThreePlaces(userId);

        var result = await CreateService(userId, templates: TemplateRepository(photos), batches: MockBatches(job), rows: MockRows(row), products: MockProducts(product))
            .ApplyAsync(job.Id, new ApplyMockupTemplatesRequestDto([photos[0].Id],
                TemplateWraps: new Dictionary<Guid, IReadOnlyList<WrapItemDto>> { [photos[0].Id] = [CopyAt(1.4)] }), TestContext.CancellationToken);

        result.Error.Code.Should().Be(APCS.Common.Constants.ErrorCodes.Validation);
        job.Config.Should().Be("{}");
    }

    [TestMethod]
    public async Task SaveDesignWrapAsync_ArrangesThatDesignAlone_AndTakesItBack()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, photos) = MugOfThreePlaces(userId);
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);
        var service = CreateService(userId, templates: TemplateRepository(photos), batches: MockBatches(job), rows: MockRows(row),
            products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: RecordingCompositor().Compositor);
        await service.ApplyAsync(job.Id, new ApplyMockupTemplatesRequestDto([photos[0].Id]), TestContext.CancellationToken);

        var saved = await service.SaveDesignWrapAsync(job.Id, new SaveDesignWrapRequestDto(image.Id, photos[0].Id, [CopyAt(0.5)]), TestContext.CancellationToken);

        saved.IsSuccess.Should().BeTrue(saved.IsFailure ? saved.Error.Message : null);
        added.Should().ContainSingle().Which.MockupTemplateId.Should().Be(photos[0].Id);
        saved.Value.DesignWraps![image.Id][photos[0].Id].Should().Equal(CopyAt(0.5));
        added.Clear();

        var back = await service.SaveDesignWrapAsync(job.Id, new SaveDesignWrapRequestDto(image.Id, photos[0].Id, null), TestContext.CancellationToken);
        back.Value.DesignWraps.Should().BeEmpty();
        added.Select(mockup => mockup.MockupTemplateId).Should().BeEquivalentTo(new Guid?[] { photos[1].Id, photos[2].Id });
    }

    [TestMethod]
    [DataRow("items")]
    [DataRow("side")]
    [DataRow("design")]
    [DataRow("user")]
    public async Task SaveDesignWrapAsync_WhatCannotBeArranged_IsRefused(string wrong)
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, photos) = MugOfThreePlaces(userId);
        job.Config = "{\"mockupTemplateIds\":[\"" + photos[0].Id + "\"]}";
        var service = CreateService(wrong == "user" ? null : userId, templates: TemplateRepository(photos), batches: MockBatches(job), rows: MockRows(row),
            products: MockProducts(product), designImages: MockDesignImages(image));
        var before = job.Config;

        var result = await service.SaveDesignWrapAsync(job.Id, new SaveDesignWrapRequestDto(wrong == "design" ? Guid.NewGuid() : image.Id,
            wrong == "side" ? photos[1].Id : photos[0].Id, wrong == "items" ? [] : [CopyAt(0.5)]), TestContext.CancellationToken);

        result.IsFailure.Should().BeTrue();
        job.Config.Should().Be(before);
    }

    // ---- A round product ----

    private static readonly MockupRoundness MugRoundness = new(110, 0.03);

    private static Mock<IMockupMapService> MugMaps()
    {
        var maps = MockMapService(width: 2000, height: 2000);
        maps.Setup(x => x.CurveMap(It.IsAny<MockupCurve>(), 2000, 2000)).Returns([7, 7]);
        maps.Setup(x => x.PrepareRoundAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PreparedBasePhoto([1], null, new GarmentMaskStats(0.5, 0.9), 2000, 2000));
        return maps;
    }

    private static MockupTemplate MugTemplate(Guid userId, MockupCurve? curve) => new()
    {
        Id = Guid.NewGuid(), UserId = userId, Name = "Mug", ProductType = "mug", BaseImageUrl = "https://cdn/mug.jpg", IsActive = true, Kind = "garment",
        PrintAreaConfig = MockupRules.WithCurve("""{"x":700,"y":700,"width":600,"height":600,"unit":"px"}""", curve, null),
        OutputWidthPx = 2000, OutputHeightPx = 2000, PrintMapsVersion = 7, PrintMapsSourceUrl = "https://cdn/mug.jpg", GarmentIsLight = true
    };

    [TestMethod]
    public async Task CreateAsync_RoundProduct_KeepsItsCurveAndStoresTheCurvesMapInsteadOfTheFabrics()
    {
        var templates = TemplateRepository();
        var added = CaptureAdded(templates);
        var maps = MugMaps();

        var result = await CreateService(Guid.NewGuid(), templates: templates, images: MockImages(uploadResult: new PublicImageUploadResult("https://cdn/mug.jpg", 2000, 2000)), mapService: maps)
            .CreateAsync(new CreateMockupTemplateRequestDto("Mug", "mug", 700, 700, 600, 600, SampleFile(), Roundness: MugRoundness), cancellationToken: TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        MockupRules.CurveOf(added.Single().PrintAreaConfig).Should().Be(new MockupCurve(700, 700, 600, 600, 110, 18, 18));
        maps.Verify(x => x.StoreHelpersAsync(It.IsAny<string>(), It.Is<PreparedBasePhoto>(photo => photo.DisplacementPng!.SequenceEqual(new byte[] { 7, 7 })), It.IsAny<CancellationToken>()), Times.Once);
        maps.Verify(x => x.PrepareAsync(It.IsAny<byte[]>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        MockupRules.Layers(added.Single(), new DesignImage { StorageKey = "d", ImageWidthPx = 10, ImageHeightPx = 10 }, null).Curve.Should().NotBeNull();
    }

    [TestMethod]
    [DataRow(1300, 110.0, 0.03, DisplayName = "No room beside it for the unrolled print")]
    [DataRow(700, 170.0, 0.03, DisplayName = "More of the mug than can be seen")]
    [DataRow(700, 110.0, 0.5, DisplayName = "More bow than a photo has")]
    public async Task CreateAsync_RoundProductThatCannotBeBent_IsRefusedAndNothingIsSaved(int x, double angle, double bow)
    {
        var templates = TemplateRepository();
        var added = CaptureAdded(templates);

        var result = await CreateService(Guid.NewGuid(), templates: templates, images: MockImages(uploadResult: new PublicImageUploadResult("https://cdn/mug.jpg", 2000, 2000)), mapService: MugMaps())
            .CreateAsync(new CreateMockupTemplateRequestDto("Mug", "mug", x, 700, 680, 600, SampleFile(), Roundness: new(angle, bow)), cancellationToken: TestContext.CancellationToken);

        result.IsFailure.Should().BeTrue();
        added.Should().BeEmpty();
    }

    [TestMethod]
    public async Task UpdateAsync_RoundProductBentAnotherWay_MakesItsMapAgain_AndKeptAsItIsDoesNot()
    {
        var userId = Guid.NewGuid();
        var template = MugTemplate(userId, new MockupCurve(700, 700, 600, 600, 110, 10, 26));
        var maps = MugMaps();
        maps.Setup(x => x.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
        var templates = TemplateRepository(template);
        SetupGetById(templates, template.Id, template);
        var service = CreateService(userId, templates: templates, mapService: maps);

        // The form shows 110 degrees and the mean of the two bows: saved unchanged, the finer measured curve stays.
        (await service.UpdateAsync(template.Id, new UpdateMockupTemplateRequestDto("Mug", "mug", 700, 700, 600, 600, null, Roundness: MugRoundness), cancellationToken: TestContext.CancellationToken)).IsSuccess.Should().BeTrue();
        MockupRules.CurveOf(template.PrintAreaConfig)!.BottomBow.Should().Be(26);
        maps.Verify(x => x.StoreHelpersAsync(It.IsAny<string>(), It.IsAny<PreparedBasePhoto>(), It.IsAny<CancellationToken>()), Times.Never);

        (await service.UpdateAsync(template.Id, new UpdateMockupTemplateRequestDto("Mug", "mug", 700, 700, 600, 600, null, Roundness: new(90, 0.05)), cancellationToken: TestContext.CancellationToken)).IsSuccess.Should().BeTrue();
        MockupRules.CurveOf(template.PrintAreaConfig).Should().Be(new MockupCurve(700, 700, 600, 600, 90, 30, 30));
        maps.Verify(x => x.StoreHelpersAsync(It.IsAny<string>(), It.IsAny<PreparedBasePhoto>(), It.IsAny<CancellationToken>()), Times.Once);

        (await service.UpdateAsync(template.Id, new UpdateMockupTemplateRequestDto("Mug", "mug", 700, 700, 600, 600, null, Roundness: new(0, 0)), cancellationToken: TestContext.CancellationToken)).IsSuccess.Should().BeTrue();
        MockupRules.CurveOf(template.PrintAreaConfig).Should().BeNull();
    }

    [TestMethod]
    public async Task UpdateAsync_RoundProductWhosePhotoCannotBeRead_IsRefused_RatherThanBentAsItWas()
    {
        var userId = Guid.NewGuid();
        var template = MugTemplate(userId, null);
        var maps = MugMaps();
        maps.Setup(x => x.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("gone"));

        var templates = TemplateRepository(template);
        SetupGetById(templates, template.Id, template);

        var result = await CreateService(userId, templates: templates, mapService: maps)
            .UpdateAsync(template.Id, new UpdateMockupTemplateRequestDto("Mug", "mug", 700, 700, 600, 600, null, Roundness: MugRoundness), cancellationToken: TestContext.CancellationToken);

        result.Error.Message.Should().Contain("round product");
    }

    // ---- UpdateAsync / DeleteAsync ----

    [TestMethod]
    public async Task UpdateAsync_WhenNotOwner_ReturnsForbidden()
    {
        var templateId = Guid.NewGuid();
        var templates = TemplateRepository(new MockupTemplate
        {
            Id = templateId, UserId = Guid.NewGuid(), Name = "Other's", ProductType = "mug",
            BaseImageUrl = "https://x/o.jpg", PrintAreaConfig = "{}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true
        });
        SetupGetById(templates, templateId);

        var result = await CreateService(Guid.NewGuid(), templates: templates)
            .UpdateAsync(templateId, new UpdateMockupTemplateRequestDto("New name", "mug", 0, 0, 100, 100, null));

        result.IsSuccess.Should().BeFalse();
        result.Error.Type.Should().Be(APCS.Common.Models.ErrorType.Forbidden);
    }

    [TestMethod]
    public async Task DeleteAsync_WhenOwner_DeactivatesWithoutHardDelete()
    {
        var userId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var template = new MockupTemplate
        {
            Id = templateId, UserId = userId, Name = "Mine", ProductType = "mug",
            BaseImageUrl = "https://x/m.jpg", PrintAreaConfig = "{}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true
        };
        var templates = TemplateRepository(template);
        SetupGetById(templates, templateId, template);

        var result = await CreateService(userId, templates: templates).DeleteAsync(templateId);

        result.IsSuccess.Should().BeTrue();
        template.IsActive.Should().BeFalse();
        templates.Verify(x => x.RemoveAsync(It.IsAny<MockupTemplate>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---- GenerateCompositeAsync ----

    [TestMethod]
    public async Task GenerateCompositeAsync_WhenNoOverride_UsesTemplateDefaultPosition()
    {
        var userId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var designImageId = Guid.NewGuid();

        var products = MockProducts(new Product { Id = productId, UserId = userId, Name = "P", ProductType = "tshirt", InputDescription = "d", ProcessingStatus = "pending" });
        var templates = TemplateRepository(new MockupTemplate
        {
            Id = templateId, Name = "Tee", ProductType = "tshirt", BaseImageUrl = "https://cdn/base.jpg",
            PrintAreaConfig = "{\"x\":820,\"y\":640,\"width\":900,\"height\":1100}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true
        });
        var designImages = MockDesignImages(new DesignImage
        {
            Id = designImageId, ProductId = productId, AiPromptId = Guid.NewGuid(), StorageKey = "design-images/p/0",
            ImageGeneratorModel = "m", StorageProvider = "cloudinary", ImageUrl = "https://cdn/design.png",
            ImageWidthPx = 1024, ImageHeightPx = 1024, FileFormat = "png", FileSizeMb = 1, ApprovalStatus = "pending", VariationIndex = 0, GenerationTimeSeconds = 1
        });
        var mockupImages = MockRepo<MockupImage>();
        var captured = CaptureAdded(mockupImages);
        var compositor = new Mock<IMockupCompositor>();
        compositor.Setup(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(), It.IsAny<MockupLayers?>()))
            .Returns<string, string, MockupPosition, MockupLayers?>((baseUrl, overlay, position, _) => $"{baseUrl}?l={overlay}&x={position.X}");

        var result = await CreateService(userId, templates: templates, products: products, designImages: designImages,
                mockupImages: mockupImages, compositor: compositor)
            .GenerateCompositeAsync(designImageId, new GenerateMockupImageRequestDto(templateId, null, null, null, null));

        result.IsSuccess.Should().BeTrue();
        result.Value.MockupImageUrl.Should().Be("https://cdn/base.jpg?l=design-images/p/0&x=820");
        captured.Should().ContainSingle();
        compositor.Verify(x => x.BuildCompositeUrl("https://cdn/base.jpg", "design-images/p/0", new MockupPosition(820, 640, 900, 1100), It.IsAny<MockupLayers?>()), Times.Once);
    }

    [TestMethod]
    public async Task GenerateCompositeAsync_WithOverride_UsesOverrideNotTemplateDefault()
    {
        var userId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var designImageId = Guid.NewGuid();

        var products = MockProducts(new Product { Id = productId, UserId = userId, Name = "P", ProductType = "mug", InputDescription = "d", ProcessingStatus = "pending" });
        var templates = TemplateRepository(new MockupTemplate
        {
            Id = templateId, Name = "Mug", ProductType = "mug", BaseImageUrl = "https://cdn/base.jpg",
            PrintAreaConfig = "{\"x\":1,\"y\":1,\"width\":1,\"height\":1}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true
        });
        var designImages = MockDesignImages(new DesignImage
        {
            Id = designImageId, ProductId = productId, AiPromptId = Guid.NewGuid(), StorageKey = "design-images/p/0",
            ImageGeneratorModel = "m", StorageProvider = "cloudinary", ImageUrl = "https://cdn/design.png",
            ImageWidthPx = 1024, ImageHeightPx = 1024, FileFormat = "png", FileSizeMb = 1, ApprovalStatus = "pending", VariationIndex = 0, GenerationTimeSeconds = 1
        });
        var mockupImages = MockRepo<MockupImage>();
        CaptureAdded(mockupImages);
        var compositor = new Mock<IMockupCompositor>();
        compositor.Setup(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(), It.IsAny<MockupLayers?>())).Returns("https://cdn/composed.jpg");

        var result = await CreateService(userId, templates: templates, products: products, designImages: designImages,
                mockupImages: mockupImages, compositor: compositor)
            .GenerateCompositeAsync(designImageId, new GenerateMockupImageRequestDto(templateId, 50, 60, 300, 400));

        result.IsSuccess.Should().BeTrue();
        compositor.Verify(x => x.BuildCompositeUrl("https://cdn/base.jpg", "design-images/p/0", new MockupPosition(50, 60, 300, 400), It.IsAny<MockupLayers?>()), Times.Once);
    }

    [TestMethod]
    public async Task GenerateCompositeAsync_WhenTemplateBaseImageHasNoUploadMarker_ReturnsConflictInsteadOfThrowing()
    {
        var userId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var designImageId = Guid.NewGuid();

        var products = MockProducts(new Product { Id = productId, UserId = userId, Name = "P", ProductType = "tshirt", InputDescription = "d", ProcessingStatus = "pending" });
        var templates = TemplateRepository(new MockupTemplate
        {
            // Mirrors the seeded system templates, which point at a placeholder domain with no
            // real Cloudinary "/upload/" segment.
            Id = templateId, Name = "Classic Tee - Male Model", ProductType = "tshirt",
            BaseImageUrl = "https://cdn.example.com/mockups/tshirt-male-model.jpg",
            PrintAreaConfig = "{\"x\":1,\"y\":1,\"width\":1,\"height\":1}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true
        });
        var designImages = MockDesignImages(new DesignImage
        {
            Id = designImageId, ProductId = productId, AiPromptId = Guid.NewGuid(), StorageKey = "design-images/p/0",
            ImageGeneratorModel = "m", StorageProvider = "cloudinary", ImageUrl = "https://cdn/design.png",
            ImageWidthPx = 1024, ImageHeightPx = 1024, FileFormat = "png", FileSizeMb = 1, ApprovalStatus = "pending", VariationIndex = 0, GenerationTimeSeconds = 1
        });
        var compositor = new Mock<IMockupCompositor>();
        compositor.Setup(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(), It.IsAny<MockupLayers?>()))
            .Throws(new InvalidOperationException("Base image URL does not contain an '/upload/' segment."));

        var result = await CreateService(userId, templates: templates, products: products, designImages: designImages, compositor: compositor)
            .GenerateCompositeAsync(designImageId, new GenerateMockupImageRequestDto(templateId, null, null, null, null));

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("BatchMockups.TemplateNotUsable");
        result.Error.Type.Should().Be(APCS.Common.Models.ErrorType.Conflict);
    }

    [TestMethod]
    public async Task GenerateCompositeAsync_WhenIncompatibleProductType_ReturnsConflict()
    {
        var userId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var designImageId = Guid.NewGuid();

        var products = MockProducts(new Product { Id = productId, UserId = userId, Name = "P", ProductType = "mug", InputDescription = "d", ProcessingStatus = "pending" });
        var templates = TemplateRepository(new MockupTemplate
        {
            Id = templateId, Name = "Tee", ProductType = "tshirt", BaseImageUrl = "https://cdn/base.jpg",
            PrintAreaConfig = "{\"x\":1,\"y\":1,\"width\":1,\"height\":1}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true
        });
        var designImages = MockDesignImages(new DesignImage
        {
            Id = designImageId, ProductId = productId, AiPromptId = Guid.NewGuid(), StorageKey = "design-images/p/0",
            ImageGeneratorModel = "m", StorageProvider = "cloudinary", ImageUrl = "https://cdn/design.png",
            ImageWidthPx = 1024, ImageHeightPx = 1024, FileFormat = "png", FileSizeMb = 1, ApprovalStatus = "pending", VariationIndex = 0, GenerationTimeSeconds = 1
        });

        var result = await CreateService(userId, templates: templates, products: products, designImages: designImages)
            .GenerateCompositeAsync(designImageId, new GenerateMockupImageRequestDto(templateId, null, null, null, null));

        result.IsSuccess.Should().BeFalse();
        result.Error.Type.Should().Be(APCS.Common.Models.ErrorType.Conflict);
    }

    [TestMethod]
    public async Task GenerateCompositeAsync_WhenDesignImageBelongsToAnotherSeller_ReturnsNotFound()
    {
        var productId = Guid.NewGuid();
        var designImageId = Guid.NewGuid();
        var products = MockProducts(new Product { Id = productId, UserId = Guid.NewGuid(), Name = "P", ProductType = "mug", InputDescription = "d", ProcessingStatus = "pending" });
        var designImages = MockDesignImages(new DesignImage
        {
            Id = designImageId, ProductId = productId, AiPromptId = Guid.NewGuid(), StorageKey = "design-images/p/0",
            ImageGeneratorModel = "m", StorageProvider = "cloudinary", ImageUrl = "https://cdn/design.png",
            ImageWidthPx = 1024, ImageHeightPx = 1024, FileFormat = "png", FileSizeMb = 1, ApprovalStatus = "pending", VariationIndex = 0, GenerationTimeSeconds = 1
        });

        var result = await CreateService(Guid.NewGuid(), products: products, designImages: designImages)
            .GenerateCompositeAsync(designImageId, new GenerateMockupImageRequestDto(Guid.NewGuid(), null, null, null, null));

        result.IsSuccess.Should().BeFalse();
        result.Error.Type.Should().Be(APCS.Common.Models.ErrorType.NotFound);
    }

    // ---- GenerateAllAsync ----

    [TestMethod]
    public async Task GenerateAllAsync_WhenBatchStillDraft_ReturnsConflict()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var batches = MockBatches(new BatchJob { Id = batchJobId, UserId = userId, Name = "B", Status = "draft", Config = "{}" });

        var result = await CreateService(userId, batches: batches).GenerateAllAsync(batchJobId);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("BatchMockups.JobNotReady");
    }

    [TestMethod]
    public async Task GenerateAllAsync_WhenNoTemplatesSelected_ReturnsConflict()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var batches = MockBatches(new BatchJob { Id = batchJobId, UserId = userId, Name = "B", Status = "completed", Config = "{}" });

        var result = await CreateService(userId, batches: batches).GenerateAllAsync(batchJobId);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("BatchMockups.NoTemplatesSelected");
    }

    [TestMethod]
    public async Task GenerateAllForJobAsync_WithoutASignedInUser_GeneratesForTheJobOwner()
    {
        var ownerId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(ownerId, batchJobId, "tshirt");
        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = ownerId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{templateId:D}\"]}}"
        });
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);

        // The background worker has no request, so there is no signed-in user.
        var result = await CreateService(null, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: batches,
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image),
                mockupImages: mockupImages, compositor: StubCompositor())
            .GenerateAllForJobAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        result.Value.GeneratedCount.Should().Be(1);
        added.Should().ContainSingle(m => m.DesignImageId == image.Id && m.MockupTemplateId == templateId);
    }

    [TestMethod]
    [DataRow("draft")]
    [DataRow("queued")]
    [DataRow("running")]
    [DataRow("failed")]
    public async Task GenerateAllForJobAsync_UnlessTheJobFinishedWithImages_ReturnsNotReady(string status)
    {
        var batchJobId = Guid.NewGuid();
        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = Guid.NewGuid(), Name = "B", Status = status,
            Config = $"{{\"mockupTemplateIds\":[\"{Guid.NewGuid():D}\"]}}"
        });

        var result = await CreateService(null, batches: batches).GenerateAllForJobAsync(batchJobId);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("BatchMockups.JobNotReady");
    }

    [TestMethod]
    public async Task GenerateForFinishedDesignsAsync_MakesOnlyTheProductsWhoseDesignIsDone()
    {
        var (userId, job, templateId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var (doneRow, doneProduct, doneImage) = MakeProductRow(userId, job, "tshirt");
        var (row, product, image) = MakeProductRow(userId, job, "tshirt");
        doneRow.Status = "approved";
        row.Status = "generating_image";
        doneImage.ApprovalStatus = image.ApprovalStatus = "approved";
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")),
                batches: MockBatches(GeneratingJob(job, userId, templateId)), rows: MockRows(doneRow, row), products: MockProducts(doneProduct, product),
                designImages: MockDesignImages(doneImage, image), mockupImages: mockupImages, compositor: StubCompositor())
            .GenerateForFinishedDesignsAsync(job, TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        added.Should().ContainSingle().Which.DesignImageId.Should().Be(doneImage.Id);
    }

    [TestMethod]
    public async Task GenerateForFinishedDesignsAsync_DesignsTheSellerReviews_LeavesTheMockupsToThem()
    {
        var (userId, job) = (Guid.NewGuid(), Guid.NewGuid());

        var result = await CreateService(userId, batches: MockBatches(GeneratingJob(job, userId, Guid.NewGuid(), requireApproval: true)))
            .GenerateForFinishedDesignsAsync(job, TestContext.CancellationToken);

        result.IsFailure.Should().BeTrue();
    }

    [TestMethod]
    [DataRow(false, 10, false, true)]
    [DataRow(true, 10, false, false)]
    [DataRow(false, 1, false, false)]
    [DataRow(false, 10, true, false)]
    public async Task CanMakeAsDesignsFinishAsync_NeedsAutomaticApprovalFewEnoughProductsAndAPlanForAllOfThem(
        bool requireApproval, int maximumProducts, bool allowanceUsedUp, bool expected)
    {
        var (userId, job, templateId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var (first, _, _) = MakeProductRow(userId, job, "tshirt");
        var (second, _, _) = MakeProductRow(userId, job, "tshirt");
        var entitlements = TestSupport.TestEntitlements.AllowAll();
        if (allowanceUsedUp) entitlements.AllowancesUsedUp.Add(APCS.Application.Features.Entitlements.UsageAllowances.Mockups);

        var can = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")),
                batches: MockBatches(GeneratingJob(job, userId, templateId, requireApproval)), rows: MockRows(first, second), entitlements: entitlements)
            .CanMakeAsDesignsFinishAsync(job, maximumProducts, TestContext.CancellationToken);

        can.Should().Be(expected);
    }

    [TestMethod]
    public async Task GenerateAllAsync_AskedTwiceAtOnce_MakesEachMockupOnce()
    {
        var (userId, job, templateId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var (row, product, image) = MakeProductRow(userId, job, "tshirt");
        var saved = new List<MockupImage>();
        var waiting = new List<MockupImage>();
        var mockupImages = new Mock<IRepository<MockupImage>>();
        mockupImages.Setup(x => x.Query()).Returns(() => saved.ToArray().AsQueryable().BuildMock());
        mockupImages.Setup(x => x.AddAsync(It.IsAny<MockupImage>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Callback((MockupImage added, bool _, CancellationToken _) => waiting.Add(added)).Returns(Task.CompletedTask);
        var saving = new TaskCompletionSource();
        var letSave = new TaskCompletionSource();
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(async () =>
        {
            saving.TrySetResult();
            await letSave.Task;
            saved.AddRange(waiting);
            waiting.Clear();
            return 1;
        });
        var service = CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")),
            batches: MockBatches(GeneratingJob(job, userId, templateId, requireApproval: null)), rows: MockRows(row), products: MockProducts(product),
            designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: StubCompositor(), unitOfWork: unitOfWork);

        var first = service.GenerateAllAsync(job, TestContext.CancellationToken);
        await saving.Task;
        var second = service.GenerateAllAsync(job, TestContext.CancellationToken);
        letSave.SetResult();
        await Task.WhenAll(first, second);

        saved.Should().ContainSingle();
    }

    private static BatchJob GeneratingJob(Guid id, Guid userId, Guid templateId, bool? requireApproval = false) => new()
    {
        Id = id, UserId = userId, Name = "B", Status = "running",
        Config = JsonSerializer.Serialize(requireApproval is { } required
            ? new Dictionary<string, object> { ["mockupTemplateIds"] = new[] { templateId }, ["requireApproval"] = required }
            : new Dictionary<string, object> { ["mockupTemplateIds"] = new[] { templateId } })
    };

    [TestMethod]
    public async Task GenerateAllForJobAsync_WhenNoTemplatesSelected_ChangesNothing()
    {
        var batchJobId = Guid.NewGuid();
        var batches = MockBatches(new BatchJob { Id = batchJobId, UserId = Guid.NewGuid(), Name = "B", Status = "completed", Config = "{}" });
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);

        var result = await CreateService(null, batches: batches, mockupImages: mockupImages).GenerateAllForJobAsync(batchJobId);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("BatchMockups.NoTemplatesSelected");
        added.Should().BeEmpty();
    }

    [TestMethod]
    public async Task GenerateAllAsync_WithMixedProductTypes_EachProductGetsItsCompatibleTemplate()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var teeTemplateId = Guid.NewGuid();
        var mugTemplateId = Guid.NewGuid();
        var (rowTee, productTee, imageTee) = MakeProductRow(userId, batchJobId, "tshirt");
        var (rowMug, productMug, imageMug) = MakeProductRow(userId, batchJobId, "mug");

        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{teeTemplateId:D}\",\"{mugTemplateId:D}\"]}}"
        });
        var templates = TemplateRepository(
            MakeTemplate(teeTemplateId, "tshirt"),
            MakeTemplate(mugTemplateId, "mug"));
        var rows = MockRows(rowTee, rowMug);
        var products = MockProducts(productTee, productMug);
        var designImages = MockDesignImages(imageTee, imageMug);
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);
        var compositor = StubCompositor();

        var result = await CreateService(userId, templates: templates, batches: batches, rows: rows,
                products: products, designImages: designImages, mockupImages: mockupImages, compositor: compositor)
            .GenerateAllAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        result.Value.GeneratedCount.Should().Be(2);
        added.Should().HaveCount(2);
        added.Should().Contain(m => m.DesignImageId == imageTee.Id && m.MockupTemplateId == teeTemplateId);
        added.Should().Contain(m => m.DesignImageId == imageMug.Id && m.MockupTemplateId == mugTemplateId);
    }

    [TestMethod]
    public async Task GenerateAllAsync_WhenProductMatchesTwoTemplates_GeneratesOneMockupPerTemplate()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var templateAId = Guid.NewGuid();
        var templateBId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");

        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{templateAId:D}\",\"{templateBId:D}\"]}}"
        });
        var templates = TemplateRepository(MakeTemplate(templateAId, "tshirt"), MakeTemplate(templateBId, "tshirt"));
        var rows = MockRows(row);
        var products = MockProducts(product);
        var designImages = MockDesignImages(image);
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);
        var compositor = StubCompositor();

        var result = await CreateService(userId, templates: templates, batches: batches, rows: rows,
                products: products, designImages: designImages, mockupImages: mockupImages, compositor: compositor)
            .GenerateAllAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        result.Value.GeneratedCount.Should().Be(2);
        added.Select(m => m.MockupTemplateId).Should().BeEquivalentTo([templateAId, templateBId]);
    }

    [TestMethod]
    public Task GenerateAllAsync_WhenUpToDateMockupExists_SkipsItWithoutDuplicating() =>
        RunExistingMockupCase(existingUrl: "https://cdn/composed.jpg", expectedGenerated: 0);

    [TestMethod]
    public Task GenerateAllAsync_WhenTemplateChangedSinceLastRun_RegeneratesAndReturnsOnlyTheNewImage() =>
        RunExistingMockupCase(existingUrl: "https://cdn/made-before-the-template-was-edited.jpg", expectedGenerated: 1);

    private static async Task RunExistingMockupCase(string existingUrl, int expectedGenerated)
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");

        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{templateId:D}\"]}}"
        });
        var templates = TemplateRepository(MakeTemplate(templateId, "tshirt"));
        var rows = MockRows(row);
        var products = MockProducts(product);
        var designImages = MockDesignImages(image);
        var existing = new MockupImage
        {
            Id = Guid.NewGuid(), DesignImageId = image.Id, ProductId = product.Id, MockupTemplateId = templateId,
            StorageProvider = "cloudinary", StorageKey = "mockups/x/y", MockupImageUrl = existingUrl,
            MockupWidthPx = 2000, MockupHeightPx = 2000, ApprovalStatus = "pending"
        };
        var mockupImages = MockRepo(existing);
        var added = CaptureAdded(mockupImages);
        var compositor = StubCompositor();

        var result = await CreateService(userId, templates: templates, batches: batches, rows: rows,
                products: products, designImages: designImages, mockupImages: mockupImages, compositor: compositor)
            .GenerateAllAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        result.Value.GeneratedCount.Should().Be(expectedGenerated);
        added.Should().HaveCount(expectedGenerated);
        result.Value.Images.Should().ContainSingle().Which.MockupImageUrl.Should().Be("https://cdn/composed.jpg");
        if (expectedGenerated == 0) result.Value.Images.Single().Id.Should().Be(existing.Id);
    }

    [TestMethod]
    public async Task GetJobMockupsAsync_ReturnsTheMockupsAlreadyMadeAndMakesNone()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var madeId = Guid.NewGuid();
        var notMadeId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var templates = TemplateRepository(MakeTemplate(madeId, "tshirt"), MakeTemplate(notMadeId, "tshirt"));
        var existing = ExistingMockup(image, product, madeId, "https://cdn/composed.jpg");
        var mockupImages = MockRepo(existing);
        var added = CaptureAdded(mockupImages);
        var unitOfWork = MockUnitOfWork();

        var result = await CreateService(userId, templates: templates,
                batches: MockBatches(CompletedJob(batchJobId, userId, madeId, notMadeId)), rows: MockRows(row),
                products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages,
                compositor: StubCompositor(), unitOfWork: unitOfWork)
            .GetJobMockupsAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        result.Value.GeneratedCount.Should().Be(0);
        // The second template has no mock-up yet: reading does not make it.
        result.Value.Images.Should().ContainSingle().Which.Id.Should().Be(existing.Id);
        added.Should().BeEmpty();
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        templates.Verify(x => x.UpdateAsync(It.IsAny<MockupTemplate>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task GetJobMockupsAsync_MockupFromBeforeTheTemplateWasEdited_IsLeftOut()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var stale = ExistingMockup(image, product, templateId, "https://cdn/made-before-the-template-was-edited.jpg");

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")),
                batches: MockBatches(CompletedJob(batchJobId, userId, templateId)), rows: MockRows(row),
                products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: MockRepo(stale),
                compositor: StubCompositor())
            .GetJobMockupsAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        result.Value.Images.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("draft", true, DisplayName = "not started yet")]
    [DataRow("completed", false, DisplayName = "no template selected")]
    public async Task GetJobMockupsAsync_JobThatCannotHaveMockupsYet_HasNoneRatherThanAnError(string status, bool withTemplate)
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var job = CompletedJob(batchJobId, userId, withTemplate ? [Guid.NewGuid()] : []);
        job.Status = status;

        var result = await CreateService(userId, batches: MockBatches(job)).GetJobMockupsAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        result.Value.Images.Should().BeEmpty();
        result.Value.Errors.Should().BeEmpty();
    }

    [TestMethod]
    public async Task GetJobMockupsAsync_SomeoneElsesJob_IsNotFound()
    {
        var batchJobId = Guid.NewGuid();
        var job = CompletedJob(batchJobId, Guid.NewGuid(), Guid.NewGuid());

        var result = await CreateService(Guid.NewGuid(), batches: MockBatches(job)).GetJobMockupsAsync(batchJobId);

        result.IsFailure.Should().BeTrue();
        result.Error.Type.Should().Be(APCS.Common.Models.ErrorType.NotFound);
    }

    private static BatchJob CompletedJob(Guid id, Guid userId, params Guid[] templateIds) => new()
    {
        Id = id, UserId = userId, Name = "B", Status = "completed",
        Config = $"{{\"mockupTemplateIds\":[{string.Join(",", templateIds.Select(templateId => $"\"{templateId:D}\""))}]}}"
    };

    private static MockupImage ExistingMockup(DesignImage image, Product product, Guid templateId, string url) => new()
    {
        Id = Guid.NewGuid(), DesignImageId = image.Id, ProductId = product.Id, MockupTemplateId = templateId,
        StorageProvider = "cloudinary", StorageKey = "mockups/x/y", MockupImageUrl = url,
        MockupWidthPx = 2000, MockupHeightPx = 2000, ApprovalStatus = "pending"
    };

    // ---- test infrastructure ----

    // ---- Realistic print maps and garment recolor ----

    [TestMethod]
    public async Task CreateAsync_GeneratesPrintMapsAndMarksThemCurrent()
    {
        var templates = TemplateRepository();
        var added = CaptureAdded(templates);
        var mapService = MockMapService();

        var result = await CreateService(Guid.NewGuid(), templates: templates,
                images: MockImages(new PublicImageUploadResult("https://cdn/x.jpg", 2000, 2000)), mapService: mapService)
            .CreateAsync(new CreateMockupTemplateRequestDto("Classic Tee", "tshirt", 100, 100, 500, 500, SampleFile()));

        result.IsSuccess.Should().BeTrue();
        result.Value.RealisticPrintReady.Should().BeTrue();
        added.Single().PrintMapsSourceUrl.Should().Be("https://cdn/x.jpg");
        mapService.Verify(x => x.StoreHelpersAsync(It.Is<string>(p => p.StartsWith($"mockup-templates/{added.Single().Id:N}-")), It.IsAny<PreparedBasePhoto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task CreateAsync_PhotoInAnotherFormat_IsAnalyzedFromItsStoredJpegAndNeverAsUploaded()
    {
        var templates = TemplateRepository();
        var added = CaptureAdded(templates);
        var mapService = MockMapService();

        // A TIFF sent as "image/png": what the file is decides, not what it was labelled.
        var result = await CreateService(Guid.NewGuid(), templates: templates,
                images: MockImages(new PublicImageUploadResult("https://cdn/x.tiff", 2000, 2000)), mapService: mapService)
            .CreateAsync(new CreateMockupTemplateRequestDto("Classic Tee", "tshirt", 100, 100, 500, 500, TiffFile()));

        result.IsSuccess.Should().BeTrue();
        result.Value.RealisticPrintReady.Should().BeTrue();
        added.Single().PrintMapsSourceUrl.Should().Be("https://cdn/x.tiff");
        mapService.Verify(x => x.PrepareAsync(It.Is<byte[]>(bytes => bytes.SequenceEqual(TiffBytes)), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        mapService.Verify(x => x.DownloadAsync("https://cdn/x.tiff", It.IsAny<CancellationToken>()), Times.Once);
        mapService.Verify(x => x.PrepareAsync(It.Is<byte[]>(bytes => bytes.SequenceEqual(new byte[] { 1, 2, 3 })), false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task CreateAsync_PhotoThatIsReadAsUploaded_IsNotDownloadedAgain()
    {
        var mapService = MockMapService();

        await CreateService(Guid.NewGuid(), templates: TemplateRepository(), mapService: mapService)
            .CreateAsync(new CreateMockupTemplateRequestDto("Classic Tee", "tshirt", 100, 100, 500, 500, SampleFile()));

        mapService.Verify(x => x.PrepareAsync(It.IsAny<byte[]>(), false, It.IsAny<CancellationToken>()), Times.Once);
        mapService.Verify(x => x.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task UpdateAsync_NewPhoto_IsStoredBesideTheOldOneSoEarlierMockupsKeepTheirs()
    {
        var userId = Guid.NewGuid();
        var template = MakeTemplate(Guid.NewGuid(), "tshirt");
        template.UserId = userId;
        var templates = TemplateRepository(template);
        SetupGetById(templates, template.Id);
        var images = MockImages(new PublicImageUploadResult("https://cdn/second.jpg", 2000, 2000));
        var keys = new List<string>();
        images.Setup(x => x.UploadImageWithMetadataAsync(It.IsAny<UploadFileDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((UploadFileDto _, string key, CancellationToken _) => keys.Add(key))
            .ReturnsAsync(new PublicImageUploadResult("https://cdn/second.jpg", 2000, 2000));

        var result = await CreateService(userId, templates: templates, images: images)
            .UpdateAsync(template.Id, new UpdateMockupTemplateRequestDto("Tee", "tshirt", 0, 0, 100, 100, SampleFile()));

        result.IsSuccess.Should().BeTrue();
        template.BaseImageUrl.Should().Be("https://cdn/second.jpg");
        keys.Should().ContainSingle().Which.Should().StartWith($"mockup-templates/{template.Id:N}-").And.EndWith("-photo")
            .And.NotBe(MockupRules.BaseImageKey(template.Id), "the first photo is not overwritten");
        images.Verify(x => x.DeleteImageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task UpdateAsync_RefusedAfterTheNewPhotoWasStored_RemovesOnlyThatPhoto()
    {
        var userId = Guid.NewGuid();
        var template = MakeTemplate(Guid.NewGuid(), "tshirt");
        template.UserId = userId;
        var templates = TemplateRepository(template);
        SetupGetById(templates, template.Id);
        var images = MockImages(new PublicImageUploadResult("https://cdn/second.jpg", 2000, 2000));
        var stored = new List<string>();
        var deleted = new List<string>();
        images.Setup(x => x.UploadImageWithMetadataAsync(It.IsAny<UploadFileDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((UploadFileDto _, string key, CancellationToken _) => stored.Add(key))
            .ReturnsAsync(new PublicImageUploadResult("https://cdn/second.jpg", 2000, 2000));
        images.Setup(x => x.DeleteImageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((string key, CancellationToken _) => deleted.Add(key))
            .Returns(Task.CompletedTask);

        // Recoloring is asked for, but the new photo shows a dark garment.
        var result = await CreateService(userId, templates: templates, images: images, mapService: MockMapService(luminance: 0.15))
            .UpdateAsync(template.Id, new UpdateMockupTemplateRequestDto("Tee", "tshirt", 0, 0, 100, 100, SampleFile(), AllowRecolor: true));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("BatchMockups.NotRecolorable");
        deleted.Should().Equal(stored);
        deleted.Should().NotContain(MockupRules.BaseImageKey(template.Id));
        templates.Verify(x => x.UpdateAsync(It.IsAny<MockupTemplate>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task UpdateAsync_NewPhotoInAnotherFormat_IsAnalyzedFromItsStoredJpeg()
    {
        var userId = Guid.NewGuid();
        var template = MakeTemplate(Guid.NewGuid(), "tshirt");
        template.UserId = userId;
        var templates = TemplateRepository(template);
        SetupGetById(templates, template.Id);
        var mapService = MockMapService();

        var result = await CreateService(userId, templates: templates,
                images: MockImages(new PublicImageUploadResult("https://cdn/new.tiff", 2000, 2000)), mapService: mapService)
            .UpdateAsync(template.Id, new UpdateMockupTemplateRequestDto("Tee", "tshirt", 0, 0, 100, 100, TiffFile()));

        result.IsSuccess.Should().BeTrue();
        template.PrintMapsSourceUrl.Should().Be("https://cdn/new.tiff");
        mapService.Verify(x => x.PrepareAsync(It.Is<byte[]>(bytes => bytes.SequenceEqual(TiffBytes)), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        mapService.Verify(x => x.DownloadAsync("https://cdn/new.tiff", It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task PreviewGarmentMaskAsync_PhotoInAnotherFormat_IsNotAnalyzed()
    {
        var mapService = MockMapService();

        var result = await CreateService(Guid.NewGuid(), mapService: mapService).PreviewGarmentMaskAsync(TiffFile());

        result.IsSuccess.Should().BeTrue();
        result.Value.Recolorable.Should().BeFalse();
        result.Value.MaskDataUrl.Should().BeNull();
        mapService.Verify(x => x.PrepareAsync(It.IsAny<byte[]>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        mapService.Verify(x => x.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    [DataRow(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0 }, true, DisplayName = "PNG")]
    [DataRow(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, true, DisplayName = "JPEG")]
    [DataRow(new byte[] { 0x52, 0x49, 0x46, 0x46, 1, 2, 3, 4, 0x57, 0x45, 0x42, 0x50 }, true, DisplayName = "WebP")]
    [DataRow(new byte[] { 0x49, 0x49, 0x2A, 0x00, 8, 0, 0, 0 }, false, DisplayName = "TIFF")]
    [DataRow(new byte[] { 0x49, 0x49, 0x2B, 0x00, 8, 0, 0, 0 }, false, DisplayName = "BigTIFF")]
    [DataRow(new byte[] { 0x42, 0x4D, 0, 0, 0, 0 }, false, DisplayName = "BMP")]
    [DataRow(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, false, DisplayName = "GIF")]
    [DataRow(new byte[] { 0x52, 0x49, 0x46, 0x46, 1, 2, 3, 4, 0x57, 0x41, 0x56, 0x45 }, false, DisplayName = "another RIFF file")]
    [DataRow(new byte[] { 0x89, 0x50 }, false, DisplayName = "cut short")]
    [DataRow(new byte[] { }, false, DisplayName = "empty")]
    public void IsDirectlyReadable_GoesByTheFirstBytesOfTheFile(byte[] photo, bool expected) =>
        MockupImageValidators.IsDirectlyReadable(photo).Should().Be(expected);

    [TestMethod]
    public async Task CreateAsync_WhenMapGenerationFails_StillSavesThePlainTemplate()
    {
        var templates = TemplateRepository();
        var added = CaptureAdded(templates);
        var mapService = MockMapService();
        mapService.Setup(x => x.PrepareAsync(It.IsAny<byte[]>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("unknown image format"));

        var result = await CreateService(Guid.NewGuid(), templates: templates, mapService: mapService)
            .CreateAsync(new CreateMockupTemplateRequestDto("Classic Tee", "tshirt", 100, 100, 500, 500, SampleFile()));

        result.IsSuccess.Should().BeTrue();
        result.Value.RealisticPrintReady.Should().BeFalse();
        added.Single().PrintMapsSourceUrl.Should().BeNull();
    }

    [TestMethod]
    public async Task CreateAsync_WithRecolorOnADarkGarment_RejectsAndDeletesTheUpload()
    {
        var templates = TemplateRepository();
        var added = CaptureAdded(templates);
        var images = MockImages();
        var mapService = MockMapService(luminance: 0.15);

        var result = await CreateService(Guid.NewGuid(), templates: templates, images: images, mapService: mapService)
            .CreateAsync(new CreateMockupTemplateRequestDto("Black Tee", "tshirt", 100, 100, 500, 500, SampleFile(), AllowRecolor: true));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("BatchMockups.NotRecolorable");
        added.Should().BeEmpty();
        images.Verify(x => x.DeleteImageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task CreateAsync_WithRecolorOnALightGarment_AllowsRecolorAndExposesTheMask()
    {
        var templates = TemplateRepository();
        var added = CaptureAdded(templates);
        var mapService = MockMapService();
        var compositor = StubCompositor();
        compositor.Setup(x => x.BuildAssetUrl(It.IsAny<string>(), It.IsAny<string>())).Returns<string, string>((_, key) => $"https://cdn/{key}.png");

        var result = await CreateService(Guid.NewGuid(), templates: templates, compositor: compositor, mapService: mapService)
            .CreateAsync(new CreateMockupTemplateRequestDto("White Tee", "tshirt", 100, 100, 500, 500, SampleFile(), AllowRecolor: true));

        result.IsSuccess.Should().BeTrue();
        added.Single().AllowRecolor.Should().BeTrue();
        result.Value.GarmentMaskUrl.Should().Be($"https://cdn/mockup-templates/{added.Single().Id:N}-{added.Single().PrintMapsVersion}-mask.png");
    }

    [TestMethod]
    public async Task CreateAsync_WithRecolorAndAColor_StoresTheTemplateColor()
    {
        var templates = TemplateRepository();
        var added = CaptureAdded(templates);
        var mapService = MockMapService();

        var result = await CreateService(Guid.NewGuid(), templates: templates, compositor: StubCompositor(), mapService: mapService)
            .CreateAsync(new CreateMockupTemplateRequestDto("Navy Tee", "tshirt", 100, 100, 500, 500, SampleFile(), AllowRecolor: true, GarmentColor: "#1f2a44"));

        result.IsSuccess.Should().BeTrue();
        result.Value.GarmentColor.Should().Be("#1F2A44");
        added.Single().GarmentColor.Should().Be("#1F2A44");
    }

    [TestMethod]
    public async Task CreateAsync_WithAColorButNoRecolor_ReturnsConflict()
    {
        var templates = TemplateRepository();
        var added = CaptureAdded(templates);

        var result = await CreateService(Guid.NewGuid(), templates: templates)
            .CreateAsync(new CreateMockupTemplateRequestDto("Navy Tee", "tshirt", 100, 100, 500, 500, SampleFile(), GarmentColor: "#1F2A44"));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("BatchMockups.RecolorNotAllowed");
        added.Should().BeEmpty();
    }

    [TestMethod]
    public async Task UpdateAsync_TurningRecolorOff_ClearsTheTemplateColor()
    {
        var userId = Guid.NewGuid();
        var template = MakeTemplate(Guid.NewGuid(), "tshirt");
        template.UserId = userId;
        template.PrintMapsSourceUrl = template.BaseImageUrl;
        template.PrintMapsVersion = 7;
        template.AllowRecolor = true;
        template.GarmentColor = "#1F2A44";
        var templates = TemplateRepository(template);
        SetupGetById(templates, template.Id);

        var result = await CreateService(userId, templates: templates)
            .UpdateAsync(template.Id, new UpdateMockupTemplateRequestDto("Tee", "tshirt", 0, 0, 100, 100, null));

        result.IsSuccess.Should().BeTrue();
        template.AllowRecolor.Should().BeFalse();
        template.GarmentColor.Should().BeNull();
    }

    [TestMethod]
    public async Task GenerateAllAsync_WithoutBatchColors_UsesTheTemplatesOwnColor()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var template = MakeTemplate(templateId, "tshirt");
        template.PrintMapsSourceUrl = template.BaseImageUrl;
        template.PrintMapsVersion = 7;
        template.AllowRecolor = true;
        template.GarmentColor = "#1F2A44";

        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{templateId:D}\"]}}"
        });
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);

        var result = await CreateService(userId, templates: TemplateRepository(template), batches: batches, rows: MockRows(row),
                products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: StubCompositor())
            .GenerateAllAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        added.Should().ContainSingle().Which.GarmentColor.Should().Be("#1F2A44");
    }

    [TestMethod]
    public async Task GenerateAllAsync_MarksEachMockupAsCompositedFromItsDesign()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var template = MakeTemplate(templateId, "tshirt");
        template.PrintMapsSourceUrl = template.BaseImageUrl;
        template.PrintMapsVersion = 7;
        template.AllowRecolor = true;
        template.GarmentColor = "#1F2A44";

        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{templateId:D}\"]}}"
        });
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);

        await CreateService(userId, templates: TemplateRepository(template), batches: batches, rows: MockRows(row),
                products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: StubCompositor())
            .GenerateAllAsync(batchJobId);

        // What a video source needs to know: where the mock-up came from, which design it shows and which color variant it is.
        var mockup = added.Should().ContainSingle().Subject;
        mockup.SourceType.Should().Be("generated");
        mockup.ArtworkGroupKey.Should().Be(image.Id.ToString());
        mockup.VariantKey.Should().Be("#1F2A44");
        mockup.Role.Should().Be("Hero");
        mockup.Regions.Should().Be("{}");
        mockup.MetadataRevision.Should().Be(1);
        mockup.ContentHash.Should().BeNull();
    }

    [TestMethod]
    public async Task UpdateAsync_WhenMapsAreMissing_BackfillsThemWithoutANewPhoto()
    {
        var userId = Guid.NewGuid();
        var template = MakeTemplate(Guid.NewGuid(), "tshirt");
        template.UserId = userId;
        var templates = TemplateRepository(template);
        SetupGetById(templates, template.Id);
        var mapService = MockMapService();

        var result = await CreateService(userId, templates: templates, mapService: mapService)
            .UpdateAsync(template.Id, new UpdateMockupTemplateRequestDto("Tee", "tshirt", 0, 0, 100, 100, null));

        result.IsSuccess.Should().BeTrue();
        template.PrintMapsSourceUrl.Should().Be(template.BaseImageUrl);
        mapService.Verify(x => x.StoreHelpersAsync(It.Is<string>(p => p.StartsWith($"mockup-templates/{template.Id:N}-")), It.IsAny<PreparedBasePhoto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task UpdateAsync_NewPhotoSmallerThanThePrintArea_IsRejectedBeforeAnythingIsStored()
    {
        var userId = Guid.NewGuid();
        var template = MakeTemplate(Guid.NewGuid(), "tshirt");
        template.UserId = userId;
        var templates = TemplateRepository(template);
        SetupGetById(templates, template.Id);
        var images = MockImages();
        var mapService = MockMapService(width: 700, height: 700);

        var result = await CreateService(userId, templates: templates, images: images, mapService: mapService)
            .UpdateAsync(template.Id, new UpdateMockupTemplateRequestDto("Tee", "tshirt", 1418, 1475, 1152, 1039, SampleFile()));

        result.IsFailure.Should().BeTrue();
        result.Error.Type.Should().Be(APCS.Common.Models.ErrorType.Validation);
        template.BaseImageUrl.Should().Be("https://cdn/base.jpg");
        images.Verify(x => x.UploadImageWithMetadataAsync(It.IsAny<UploadFileDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        mapService.Verify(x => x.StoreHelpersAsync(It.IsAny<string>(), It.IsAny<PreparedBasePhoto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task UpdateAsync_PhotoAlreadyAnalyzed_IsNotAnalyzedAgainAndOnlyTheRecolorChoiceChanges()
    {
        var userId = Guid.NewGuid();
        var template = MakeTemplate(Guid.NewGuid(), "tshirt");
        template.UserId = userId;
        template.GarmentIsLight = true;
        template.PrintMapsSourceUrl = template.BaseImageUrl;
        template.PrintMapsVersion = 7;
        var templates = TemplateRepository(template);
        SetupGetById(templates, template.Id);
        var images = MockImages();
        var mapService = MockMapService();

        var result = await CreateService(userId, templates: templates, images: images, mapService: mapService)
            .UpdateAsync(template.Id, new UpdateMockupTemplateRequestDto("Tee", "tshirt", 0, 0, 100, 100, null, AllowRecolor: true));

        result.IsSuccess.Should().BeTrue();
        template.AllowRecolor.Should().BeTrue();
        template.PrintMapsVersion.Should().Be(7);
        mapService.Verify(x => x.PrepareAsync(It.IsAny<byte[]>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        images.Verify(x => x.UploadImageWithMetadataAsync(It.IsAny<UploadFileDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task GenerateCompositeAsync_WithCurrentMaps_PassesMapKeysAndDesignSize()
    {
        var (service, compositor, templateId, designImageId) = CompositeCase(mapsCurrent: true, allowRecolor: false);

        var result = await service.GenerateCompositeAsync(designImageId, new GenerateMockupImageRequestDto(templateId, null, null, null, null));

        result.IsSuccess.Should().BeTrue();
        compositor.Verify(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(),
            It.Is<MockupLayers?>(l => l!.DesignWidthPx == 1024 && l.DisplacementMapKey == $"mockup-templates/{templateId:N}-7-displace"
                && l.GarmentMaskKey == $"mockup-templates/{templateId:N}-7-mask"
                && l.GarmentColor == null && l.MultiplyDesign && l.BasePhotoShortSidePx == 2000)), Times.Once);
    }

    [TestMethod]
    public async Task GenerateCompositeAsync_WithAColor_RecolorsInsteadOfMultiplyingTheDesign()
    {
        var (service, compositor, templateId, designImageId) = CompositeCase(mapsCurrent: true, allowRecolor: true);

        await service.GenerateCompositeAsync(designImageId, new GenerateMockupImageRequestDto(templateId, null, null, null, null, "#1F2A44"));

        compositor.Verify(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(),
            It.Is<MockupLayers?>(l => l!.GarmentColor == "#1F2A44" && !l.MultiplyDesign)), Times.Once);
    }

    [TestMethod]
    public async Task CreateAsync_OnADarkGarment_DoesNotMultiplyDesigns()
    {
        var templates = TemplateRepository();
        var added = CaptureAdded(templates);
        var mapService = MockMapService(luminance: 0.15);

        var result = await CreateService(Guid.NewGuid(), templates: templates, mapService: mapService)
            .CreateAsync(new CreateMockupTemplateRequestDto("Black Tee", "tshirt", 100, 100, 500, 500, SampleFile()));

        result.IsSuccess.Should().BeTrue();
        added.Single().GarmentIsLight.Should().BeFalse();
        added.Single().PrintMapsVersion.Should().NotBeNull();
    }

    [TestMethod]
    public async Task GenerateCompositeAsync_WithStaleMaps_FallsBackToNoMaps()
    {
        var (service, compositor, templateId, designImageId) = CompositeCase(mapsCurrent: false, allowRecolor: false);

        await service.GenerateCompositeAsync(designImageId, new GenerateMockupImageRequestDto(templateId, null, null, null, null));

        compositor.Verify(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(),
            It.Is<MockupLayers?>(l => l!.DisplacementMapKey == null && l.GarmentMaskKey == null && !l.MultiplyDesign)), Times.Once);
    }

    [TestMethod]
    public async Task GenerateCompositeAsync_ColorOnATemplateWithoutRecolor_ReturnsConflict()
    {
        var (service, _, templateId, designImageId) = CompositeCase(mapsCurrent: true, allowRecolor: false);

        var result = await service.GenerateCompositeAsync(designImageId, new GenerateMockupImageRequestDto(templateId, null, null, null, null, "#1F2A44"));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("BatchMockups.RecolorNotAllowed");
    }

    [TestMethod]
    public async Task GenerateCompositeAsync_ColorOnARecolorableTemplate_StoresTheColor()
    {
        var (service, compositor, templateId, designImageId) = CompositeCase(mapsCurrent: true, allowRecolor: true);

        var result = await service.GenerateCompositeAsync(designImageId, new GenerateMockupImageRequestDto(templateId, null, null, null, null, "#1f2a44"));

        result.IsSuccess.Should().BeTrue();
        result.Value.GarmentColor.Should().Be("#1F2A44");
        compositor.Verify(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(),
            It.Is<MockupLayers?>(l => l!.GarmentMaskKey == $"mockup-templates/{templateId:N}-7-mask" && l.GarmentColor == "#1F2A44")), Times.Once);
    }

    [TestMethod]
    public async Task GenerateAllAsync_WithColors_MakesOneMockupPerColorOnlyForRecolorableTemplates()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var recolorId = Guid.NewGuid();
        var plainId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var recolorable = MakeTemplate(recolorId, "tshirt");
        recolorable.PrintMapsSourceUrl = recolorable.BaseImageUrl;
        recolorable.PrintMapsVersion = 7;
        recolorable.AllowRecolor = true;

        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{recolorId:D}\",\"{plainId:D}\"],\"mockupGarmentColors\":[\"#1F2A44\",\"#B22222\"]}}"
        });
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);
        var compositor = new Mock<IMockupCompositor>();
        compositor.Setup(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(), It.IsAny<MockupLayers?>()))
            .Returns<string, string, MockupPosition, MockupLayers?>((_, _, _, layers) => $"https://cdn/{Guid.NewGuid():N}?c={layers?.GarmentColor}");

        var result = await CreateService(userId, templates: TemplateRepository(recolorable, MakeTemplate(plainId, "tshirt")),
                batches: batches, rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image),
                mockupImages: mockupImages, compositor: compositor)
            .GenerateAllAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        result.Value.GeneratedCount.Should().Be(3);
        added.Where(m => m.MockupTemplateId == recolorId).Select(m => m.GarmentColor).Should().BeEquivalentTo(["#1F2A44", "#B22222"]);
        added.Where(m => m.MockupTemplateId == plainId).Should().ContainSingle().Which.GarmentColor.Should().BeNull();
    }

    [TestMethod]
    public async Task ApplyAsync_StoresGarmentColorsUppercased()
    {
        var userId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var batch = new BatchJob { Id = batchId, UserId = userId, Name = "B", Status = "completed", Config = "{}" };
        var batches = MockBatches(batch);
        batches.Setup(r => r.UpdateAsync(It.IsAny<BatchJob>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: batches, rows: MockRows())
            .ApplyAsync(batchId, new ApplyMockupTemplatesRequestDto([templateId], ["#1f2a44"]));

        result.IsSuccess.Should().BeTrue();
        result.Value.GarmentColors.Should().Equal("#1F2A44");
        batch.Config.Should().Contain("\"mockupGarmentColors\":[\"#1F2A44\"]");
    }

    [TestMethod]
    public async Task ApplyAsync_StoresColorsPerTemplate_AndReturnsThemUppercased()
    {
        var userId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var teeId = Guid.NewGuid();
        var hoodieId = Guid.NewGuid();
        var batch = new BatchJob { Id = batchId, UserId = userId, Name = "B", Status = "completed", Config = "{}" };
        var batches = MockBatches(batch);
        batches.Setup(r => r.UpdateAsync(It.IsAny<BatchJob>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var colors = new Dictionary<Guid, IReadOnlyList<string>>
        {
            [teeId] = ["#1f2a44", "#b22222"],
            [hoodieId] = ["#2f4f3a"],
        };

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(teeId, "tshirt"), MakeTemplate(hoodieId, "hoodie")),
                batches: batches, rows: MockRows())
            .ApplyAsync(batchId, new ApplyMockupTemplatesRequestDto([teeId, hoodieId], TemplateColors: colors));

        result.IsSuccess.Should().BeTrue();
        result.Value.TemplateColors![teeId].Should().Equal("#1F2A44", "#B22222");
        result.Value.TemplateColors[hoodieId].Should().Equal("#2F4F3A");
        batch.Config.Should().Contain("mockupTemplateColors").And.Contain("#1F2A44");

        // What was stored is what a later read returns.
        var read = await CreateService(userId, batches: batches).GetSelectionAsync(batchId);
        read.Value.TemplateColors![teeId].Should().Equal("#1F2A44", "#B22222");
    }

    [TestMethod]
    public async Task ApplyAsync_WithoutPerTemplateColors_RemovesTheOnesStoredBefore()
    {
        var userId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var batch = new BatchJob
        {
            Id = batchId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateColors\":{{\"{templateId:D}\":[\"#1F2A44\"]}}}}"
        };
        var batches = MockBatches(batch);
        batches.Setup(r => r.UpdateAsync(It.IsAny<BatchJob>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: batches, rows: MockRows())
            .ApplyAsync(batchId, new ApplyMockupTemplatesRequestDto([templateId]));

        result.IsSuccess.Should().BeTrue();
        result.Value.TemplateColors.Should().BeEmpty();
        batch.Config.Should().NotContain("mockupTemplateColors");
    }

    [TestMethod]
    public async Task ApplyAsync_WithColorsForATemplateThatIsNotSelected_ReturnsValidationError()
    {
        var selected = Guid.NewGuid();
        var other = Guid.NewGuid();
        var colors = new Dictionary<Guid, IReadOnlyList<string>> { [other] = ["#1F2A44"] };

        var result = await CreateService(Guid.NewGuid())
            .ApplyAsync(Guid.NewGuid(), new ApplyMockupTemplatesRequestDto([selected], TemplateColors: colors));

        result.IsFailure.Should().BeTrue();
        result.Error.Type.Should().Be(APCS.Common.Models.ErrorType.Validation);
    }

    [TestMethod]
    public async Task ApplyAsync_WithTooManyOrRepeatedColorsForATemplate_ReturnsValidationError()
    {
        var templateId = Guid.NewGuid();
        var tooMany = new Dictionary<Guid, IReadOnlyList<string>>
        {
            [templateId] = ["#111111", "#222222", "#333333", "#444444", "#555555", "#666666"],
        };
        var repeated = new Dictionary<Guid, IReadOnlyList<string>> { [templateId] = ["#111111", "#111111"] };
        var invalid = new Dictionary<Guid, IReadOnlyList<string>> { [templateId] = ["navy"] };
        var service = CreateService(Guid.NewGuid());

        foreach (var colors in new[] { tooMany, repeated, invalid })
        {
            var result = await service.ApplyAsync(Guid.NewGuid(), new ApplyMockupTemplatesRequestDto([templateId], TemplateColors: colors));

            result.IsFailure.Should().BeTrue();
            result.Error.Type.Should().Be(APCS.Common.Models.ErrorType.Validation);
        }
    }

    // ---- Approval: which design images get mock-ups ----

    private static DesignImage AnotherVariation(DesignImage image, int variation, string approval) => new()
    {
        Id = Guid.NewGuid(), ProductId = image.ProductId, AiPromptId = image.AiPromptId, BatchJobProductId = image.BatchJobProductId,
        StorageKey = $"{image.StorageKey}/{variation}", ImageGeneratorModel = "m", StorageProvider = "cloudinary",
        ImageUrl = $"https://cdn/design-{variation}.png", ImageWidthPx = 1024, ImageHeightPx = 1024, FileFormat = "png",
        FileSizeMb = 1, ApprovalStatus = approval, VariationIndex = variation, GenerationTimeSeconds = 1
    };

    private static async Task<(APCS.Common.Models.Result<APCS.Application.Features.BatchMockups.Dtos.Response.GenerateAllMockupsResultDto> Result, List<MockupImage> Added)> GenerateWithApprovalAsync(
        string? requireApproval, params (int Variation, string Approval)[] images)
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (row, product, first) = MakeProductRow(userId, batchJobId, "tshirt");
        var designs = images.Select(entry => AnotherVariation(first, entry.Variation, entry.Approval)).ToArray();
        var approvalKey = requireApproval is null ? string.Empty : $",\"requireApproval\":{requireApproval}";
        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{templateId:D}\"]{approvalKey}}}"
        });
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: batches, rows: MockRows(row),
                products: MockProducts(product), designImages: MockDesignImages(designs), mockupImages: mockupImages, compositor: ColorAwareCompositor())
            .GenerateAllAsync(batchJobId);
        return (result, added);
    }

    [TestMethod]
    public async Task GenerateAllAsync_WhenApprovalIsRequired_MakesMockupsOnlyForApprovedImages()
    {
        var (result, added) = await GenerateWithApprovalAsync("true", (1, "approved"), (2, "pending"), (3, "rejected"));

        result.IsSuccess.Should().BeTrue();
        result.Value.GeneratedCount.Should().Be(1);
        added.Should().ContainSingle();
        result.Value.NoApprovedImageCount.Should().Be(0);
    }

    [TestMethod]
    public async Task GenerateAllAsync_WhenSeveralImagesAreApproved_EachOneGetsItsMockups()
    {
        var (result, added) = await GenerateWithApprovalAsync("true", (1, "approved"), (2, "approved"), (3, "rejected"));

        result.Value.GeneratedCount.Should().Be(2);
        added.Select(m => m.DesignImageId).Distinct().Should().HaveCount(2);
    }

    [TestMethod]
    public async Task GenerateAllAsync_WhenNoImageOfAProductIsApproved_CountsItAndMakesNothing()
    {
        var (result, added) = await GenerateWithApprovalAsync("true", (1, "pending"), (2, "rejected"));

        result.IsSuccess.Should().BeTrue();
        added.Should().BeEmpty();
        result.Value.NoApprovedImageCount.Should().Be(1);
        result.Value.NoDesignImageCount.Should().Be(0);
    }

    [TestMethod]
    public async Task GenerateAllAsync_WhenApprovalIsAutomatic_MakesMockupsForEveryApprovedImage()
    {
        var (result, added) = await GenerateWithApprovalAsync("false", (1, "approved"), (2, "approved"));

        result.Value.GeneratedCount.Should().Be(2);
        added.Should().HaveCount(2);
    }

    [TestMethod]
    public async Task GenerateAllAsync_ForAJobFromBeforeApprovalExisted_StillUsesTheFirstVariationOnly()
    {
        var (result, added) = await GenerateWithApprovalAsync(null, (2, "pending"), (1, "pending"));

        result.Value.GeneratedCount.Should().Be(1);
        added.Should().ContainSingle().Which.DesignImageId.Should().NotBeEmpty();
    }

    [TestMethod]
    public async Task GenerateAllForJobAsync_WhenApprovalIsRequired_LeavesTheMockupsToTheSeller()
    {
        var batchJobId = Guid.NewGuid();
        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = Guid.NewGuid(), Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{Guid.NewGuid():D}\"],\"requireApproval\":true}}"
        });
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);

        var result = await CreateService(null, batches: batches, mockupImages: mockupImages).GenerateAllForJobAsync(batchJobId);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("BatchMockups.ApprovalPending");
        added.Should().BeEmpty();
    }

    [TestMethod]
    public async Task GenerateAllAsync_WithPerTemplateColors_EachTemplateIsMadeOnlyInItsOwnColors()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var (teeAId, teeBId) = (Guid.NewGuid(), Guid.NewGuid());
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var teeA = RecolorableTemplate(teeAId);
        var teeB = RecolorableTemplate(teeBId);
        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{teeAId:D}\",\"{teeBId:D}\"],\"mockupTemplateColors\":{{\"{teeAId:D}\":[\"#1F2A44\"],\"{teeBId:D}\":[\"#B22222\",\"#2F4F3A\"]}}}}"
        });
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);

        var result = await CreateService(userId, templates: TemplateRepository(teeA, teeB), batches: batches, rows: MockRows(row),
                products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: ColorAwareCompositor())
            .GenerateAllAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        added.Where(m => m.MockupTemplateId == teeAId).Select(m => m.GarmentColor).Should().BeEquivalentTo(["#1F2A44"]);
        added.Where(m => m.MockupTemplateId == teeBId).Select(m => m.GarmentColor).Should().BeEquivalentTo(["#B22222", "#2F4F3A"]);
    }

    [TestMethod]
    public async Task GenerateAllAsync_TemplateWithoutItsOwnColors_UsesTheSharedColorList()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var (teeAId, teeBId) = (Guid.NewGuid(), Guid.NewGuid());
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{teeAId:D}\",\"{teeBId:D}\"],\"mockupGarmentColors\":[\"#2B4FA3\"],\"mockupTemplateColors\":{{\"{teeAId:D}\":[\"#1F2A44\"]}}}}"
        });
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);

        await CreateService(userId, templates: TemplateRepository(RecolorableTemplate(teeAId), RecolorableTemplate(teeBId)), batches: batches,
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages,
                compositor: ColorAwareCompositor())
            .GenerateAllAsync(batchJobId);

        added.Single(m => m.MockupTemplateId == teeAId).GarmentColor.Should().Be("#1F2A44");
        added.Single(m => m.MockupTemplateId == teeBId).GarmentColor.Should().Be("#2B4FA3");
    }

    // ---- Backgrounds ----

    private static (Mock<IRepository<BatchJob>> Batches, BatchJob Job, Mock<IRepository<BatchJobProduct>> Rows, Mock<IRepository<Product>> Products) DraftJobWithATee(Guid userId)
    {
        var productId = Guid.NewGuid();
        var job = new BatchJob { Id = Guid.NewGuid(), UserId = userId, Name = "B", Status = "draft", Config = "{}" };
        return (MockBatches(job), job,
            MockRows(new BatchJobProduct { Id = Guid.NewGuid(), BatchJobId = job.Id, ProductId = productId, Status = "pending" }),
            MockProducts(new Product { Id = productId, UserId = userId, Name = "P", ProductType = "tshirt", InputDescription = "d", ProcessingStatus = "pending" }));
    }

    [TestMethod]
    public async Task ApplyAsync_WithABackground_MakesTheCutMaskAndStoresTheChoice()
    {
        var userId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (batches, job, rows, products) = DraftJobWithATee(userId);
        var mapService = MockMapService();
        mapService.Setup(x => x.EnsureCutMaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var result = await CreateService(userId, TemplateRepository(RecolorableTemplate(templateId)), batches, rows, products, mapService: mapService)
            .ApplyAsync(job.Id, new ApplyMockupTemplatesRequestDto([templateId], TemplateBackgrounds: new Dictionary<Guid, IReadOnlyDictionary<string, string>> { [templateId] = new Dictionary<string, string> { ["default"] = "#ede6da" } }));

        result.IsSuccess.Should().BeTrue();
        result.Value.TemplateBackgrounds![templateId].Should().Contain("default", "#EDE6DA");
        job.Config.Should().Contain("\"mockupTemplateBackgrounds\"").And.Contain("#EDE6DA");
        mapService.Verify(x => x.EnsureCutMaskAsync(It.IsAny<string>(), It.IsAny<string>(), $"mockup-templates/{templateId:N}-7-cut", It.IsAny<CancellationToken>()), Times.Once);

        var read = await CreateService(userId, TemplateRepository(RecolorableTemplate(templateId)), batches, rows, products).GetSelectionAsync(job.Id);
        read.Value.TemplateBackgrounds![templateId].Should().Contain("default", "#EDE6DA");
    }

    [TestMethod]
    public async Task ApplyAsync_WithoutABackground_RemovesAnEarlierChoiceAndMakesNoCutMask()
    {
        var userId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (batches, job, rows, products) = DraftJobWithATee(userId);
        job.Config = $"{{\"mockupTemplateBackgrounds\":{{\"{templateId:D}\":\"#EDE6DA\"}}}}";
        var mapService = MockMapService();

        var result = await CreateService(userId, TemplateRepository(RecolorableTemplate(templateId)), batches, rows, products, mapService: mapService)
            .ApplyAsync(job.Id, new ApplyMockupTemplatesRequestDto([templateId]));

        result.IsSuccess.Should().BeTrue();
        job.Config.Should().NotContain("mockupTemplateBackgrounds");
        mapService.Verify(x => x.EnsureCutMaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    [DataRow(true, DisplayName = "The garment could not be separated from the photo's background")]
    [DataRow(false, DisplayName = "The photo was never analyzed")]
    public async Task ApplyAsync_WhenTheGarmentCannotBeCutOut_RefusesTheBackground(bool analyzed)
    {
        var userId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (batches, job, rows, products) = DraftJobWithATee(userId);
        var mapService = MockMapService();
        mapService.Setup(x => x.EnsureCutMaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var template = analyzed ? RecolorableTemplate(templateId) : MakeTemplate(templateId, "tshirt");

        var result = await CreateService(userId, TemplateRepository(template), batches, rows, products, mapService: mapService)
            .ApplyAsync(job.Id, new ApplyMockupTemplatesRequestDto([templateId], TemplateBackgrounds: new Dictionary<Guid, IReadOnlyDictionary<string, string>> { [templateId] = new Dictionary<string, string> { ["default"] = "#EDE6DA" } }));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("BatchMockups.BackgroundNotAllowed");
        job.Config.Should().Be("{}");
    }

    [TestMethod]
    [DataRow("default", "EDE6DA", DisplayName = "Not a color")]
    [DataRow("navy", "#EDE6DA", DisplayName = "Not a garment color")]
    [DataRow(null, "#EDE6DA", DisplayName = "A template that is not selected")]
    public async Task ApplyAsync_WithABadBackgroundRequest_ReturnsValidationFailure(string? garment, string color)
    {
        var userId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (batches, job, rows, products) = DraftJobWithATee(userId);
        var backgrounds = new Dictionary<Guid, IReadOnlyDictionary<string, string>>
        {
            [garment is null ? Guid.NewGuid() : templateId] = new Dictionary<string, string> { [garment ?? "default"] = color }
        };

        var result = await CreateService(userId, TemplateRepository(RecolorableTemplate(templateId)), batches, rows, products)
            .ApplyAsync(job.Id, new ApplyMockupTemplatesRequestDto([templateId], TemplateBackgrounds: backgrounds));

        result.IsFailure.Should().BeTrue();
        job.Config.Should().Be("{}");
    }

    [TestMethod]
    public async Task GenerateAllAsync_WithABackground_CompositesOnItAndRecordsIt()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var withBackground = Guid.NewGuid();
        var plain = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{withBackground:D}\",\"{plain:D}\"],\"mockupTemplateBackgrounds\":{{\"{withBackground:D}\":\"#22262E\"}}}}"
        });
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);
        var seen = new List<MockupLayers?>();
        var compositor = new Mock<IMockupCompositor>();
        compositor.Setup(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(), It.IsAny<MockupLayers?>()))
            .Returns<string, string, MockupPosition, MockupLayers?>((_, _, _, layers) => { seen.Add(layers); return $"https://cdn/{Guid.NewGuid():N}.jpg"; });

        var result = await CreateService(userId, templates: TemplateRepository(RecolorableTemplate(withBackground), RecolorableTemplate(plain)), batches: batches,
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: compositor)
            .GenerateAllAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        added.Single(m => m.MockupTemplateId == withBackground).BackgroundColor.Should().Be("#22262E");
        added.Single(m => m.MockupTemplateId == plain).BackgroundColor.Should().BeNull();
        seen.Should().ContainSingle(layers => layers!.BackgroundColor == "#22262E")
            .Which!.CutMaskKey.Should().Be($"mockup-templates/{withBackground:N}-7-cut");
        seen.Should().ContainSingle(layers => layers!.BackgroundColor == null).Which!.CutMaskKey.Should().BeNull();
        result.Value.Images.Should().ContainSingle(i => i.BackgroundColor == "#22262E");
    }

    [TestMethod]
    public async Task GenerateAllAsync_WithABackgroundPerGarmentColor_PutsEachColorOnItsOwn()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        // White on charcoal, black on white, and red on the default; the old one-color shape still reads as the default.
        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{templateId:D}\"],\"mockupTemplateColors\":{{\"{templateId:D}\":[\"#FFFFFF\",\"#111111\",\"#B22222\"]}},"
                + $"\"mockupTemplateBackgrounds\":{{\"{templateId:D}\":{{\"#ffffff\":\"#22262E\",\"#111111\":\"#FFFFFF\",\"default\":\"#EDE6DA\"}}}}}}"
        });
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);

        var result = await CreateService(userId, templates: TemplateRepository(RecolorableTemplate(templateId)), batches: batches,
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: ColorAwareCompositor())
            .GenerateAllAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        added.ToDictionary(m => m.GarmentColor!, m => m.BackgroundColor).Should().BeEquivalentTo(new Dictionary<string, string?>
        {
            ["#FFFFFF"] = "#22262E", ["#111111"] = "#FFFFFF", ["#B22222"] = "#EDE6DA"
        });
    }

    [TestMethod]
    public async Task GetSelectionAsync_ReadsABackgroundSavedAsOneColor_AsTheDefault()
    {
        var userId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (batches, job, rows, products) = DraftJobWithATee(userId);
        job.Config = $"{{\"mockupTemplateBackgrounds\":{{\"{templateId:D}\":\"#22262e\"}}}}";

        var read = await CreateService(userId, TemplateRepository(RecolorableTemplate(templateId)), batches, rows, products).GetSelectionAsync(job.Id);

        read.Value.TemplateBackgrounds![templateId].Should().Contain("default", "#22262E").And.HaveCount(1);
    }

    private static MockupTemplate RecolorableTemplate(Guid id)
    {
        var template = MakeTemplate(id, "tshirt");
        template.PrintMapsSourceUrl = template.BaseImageUrl;
        template.PrintMapsVersion = 7;
        template.AllowRecolor = true;
        return template;
    }

    private static Mock<IMockupCompositor> ColorAwareCompositor()
    {
        var compositor = new Mock<IMockupCompositor>();
        compositor.Setup(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(), It.IsAny<MockupLayers?>()))
            .Returns<string, string, MockupPosition, MockupLayers?>((_, _, _, layers) => $"https://cdn/{Guid.NewGuid():N}?c={layers?.GarmentColor}");
        return compositor;
    }

    [TestMethod]
    public async Task ApplyAsync_WithAnInvalidColor_ReturnsValidationError()
    {
        var result = await CreateService(Guid.NewGuid())
            .ApplyAsync(Guid.NewGuid(), new ApplyMockupTemplatesRequestDto([Guid.NewGuid()], ["navy"]));

        result.IsFailure.Should().BeTrue();
        result.Error.Type.Should().Be(APCS.Common.Models.ErrorType.Validation);
    }

    private static (MockupTemplateService Service, Mock<IMockupCompositor> Compositor, Guid TemplateId, Guid DesignImageId) CompositeCase(bool mapsCurrent, bool allowRecolor)
    {
        var userId = Guid.NewGuid();
        var (_, product, image) = MakeProductRow(userId, Guid.NewGuid(), "tshirt");
        var template = MakeTemplate(Guid.NewGuid(), "tshirt");
        template.PrintMapsSourceUrl = mapsCurrent ? template.BaseImageUrl : "https://cdn/an-older-photo.jpg";
        template.PrintMapsVersion = 7;
        template.AllowRecolor = allowRecolor;
        template.GarmentIsLight = true;
        var mockupImages = MockRepo<MockupImage>();
        CaptureAdded(mockupImages);
        var compositor = StubCompositor();

        var service = CreateService(userId, templates: TemplateRepository(template), products: MockProducts(product),
            designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: compositor);
        return (service, compositor, template.Id, image.Id);
    }

    [TestMethod]
    public async Task PreviewGarmentMaskAsync_LightGarment_ReturnsTheMaskAsADataUrl()
    {
        var result = await CreateService(Guid.NewGuid(), mapService: MockMapService()).PreviewGarmentMaskAsync(SampleFile());

        result.IsSuccess.Should().BeTrue();
        result.Value.Recolorable.Should().BeTrue();
        result.Value.Reason.Should().BeNull();
        result.Value.MaskDataUrl.Should().Be("data:image/png;base64,CQgH");
    }

    [TestMethod]
    public async Task PreviewGarmentMaskAsync_DarkGarment_SaysWhyItCannotBeRecolored()
    {
        var result = await CreateService(Guid.NewGuid(), mapService: MockMapService(luminance: 0.2)).PreviewGarmentMaskAsync(SampleFile());

        result.IsSuccess.Should().BeTrue();
        result.Value.Recolorable.Should().BeFalse();
        result.Value.Reason.Should().Contain("too dark");
    }

    [TestMethod]
    public async Task PreviewGarmentMaskAsync_UnreadablePhoto_IsNotRecolorableRatherThanAnError()
    {
        var mapService = MockMapService();
        mapService.Setup(x => x.PrepareAsync(It.IsAny<byte[]>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("unknown format"));

        var result = await CreateService(Guid.NewGuid(), mapService: mapService).PreviewGarmentMaskAsync(SampleFile());

        result.IsSuccess.Should().BeTrue();
        result.Value.Recolorable.Should().BeFalse();
        result.Value.MaskDataUrl.Should().BeNull();
    }

    [TestMethod]
    public async Task CreateAsync_ModelNotInstalled_IsRejectedBeforeAnythingIsStored()
    {
        var images = MockImages();
        var templates = TemplateRepository();
        var mapService = MockMapService();
        mapService.SetupGet(x => x.IsAvailable).Returns(false);

        var result = await CreateService(Guid.NewGuid(), templates: templates, images: images, mapService: mapService)
            .CreateAsync(new CreateMockupTemplateRequestDto("Tee", "tshirt", 10, 10, 100, 100, SampleFile()));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("BatchMockups.ProcessingUnavailable");
        images.Invocations.Should().BeEmpty();
        mapService.Verify(x => x.PrepareAsync(It.IsAny<byte[]>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task PreviewGarmentMaskAsync_ModelNotInstalled_SaysSo()
    {
        var mapService = MockMapService();
        mapService.SetupGet(x => x.IsAvailable).Returns(false);

        var result = await CreateService(Guid.NewGuid(), mapService: mapService).PreviewGarmentMaskAsync(SampleFile());

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("BatchMockups.ProcessingUnavailable");
    }

    [TestMethod]
    public async Task PreviewGarmentMaskAsync_NotAnImage_ReturnsValidationError()
    {
        var file = new UploadFileDto("notes.txt", "text/plain", 4, new MemoryStream([1, 2, 3, 4]));

        var result = await CreateService(Guid.NewGuid()).PreviewGarmentMaskAsync(file);

        result.IsFailure.Should().BeTrue();
        result.Error.Type.Should().Be(APCS.Common.Models.ErrorType.Validation);
    }

    private static Mock<IMockupMapService> MockMapService(double coverage = 0.35, double luminance = 0.93, int width = 0, int height = 0)
    {
        var mapService = new Mock<IMockupMapService>();
        mapService.SetupGet(x => x.IsAvailable).Returns(true);
        mapService.Setup(x => x.PrepareAsync(It.IsAny<byte[]>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((byte[] _, bool preview, CancellationToken _) => new PreparedBasePhoto(
                [9, 8, 7], preview ? null : [1], new GarmentMaskStats(coverage, luminance), width, height));
        mapService.Setup(x => x.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync([1, 2, 3]);
        mapService.Setup(x => x.StoreHelpersAsync(It.IsAny<string>(), It.IsAny<PreparedBasePhoto>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return mapService;
    }

    private static UploadFileDto SampleFile() => new("photo.jpg", "image/jpeg", 4, new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0]));

    private static readonly byte[] TiffBytes = [0x49, 0x49, 0x2A, 0x00, 8, 0, 0, 0];

    // A TIFF by its first bytes, labelled as a PNG the way a crafted upload would be.
    private static UploadFileDto TiffFile() => new("photo.png", "image/png", TiffBytes.Length, new MemoryStream(TiffBytes));

    // ---- One mock-up made its own way ----

    [TestMethod]
    public async Task GenerateAllAsync_MockupMadeItsOwnWay_UsesItsTemplateColorBackgroundAndPrintArea()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var (sharedId, ownId) = (Guid.NewGuid(), Guid.NewGuid());
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var own = RecolorableTemplate(ownId);
        own.BaseImageUrl = own.PrintMapsSourceUrl = "https://cdn/other-photo.jpg";
        var slot = MockupRules.SlotKey(image.Id, sharedId, "#FFFFFF");
        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{sharedId:D}\"],\"mockupTemplateColors\":{{\"{sharedId:D}\":[\"#FFFFFF\",\"#B22222\"]}},"
                + $"\"mockupOverrides\":{{\"{slot}\":{{\"mockupTemplateId\":\"{ownId:D}\",\"garmentColor\":\"#111111\",\"backgroundColor\":\"#22262E\",\"printArea\":{{\"x\":10,\"y\":20,\"width\":300,\"height\":400}}}}}}}}"
        });
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);
        var calls = new List<(string BaseUrl, MockupPosition Position, MockupLayers? Layers)>();
        var compositor = new Mock<IMockupCompositor>();
        compositor.Setup(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(), It.IsAny<MockupLayers?>()))
            .Returns<string, string, MockupPosition, MockupLayers?>((baseUrl, _, position, layers) => { calls.Add((baseUrl, position, layers)); return $"https://cdn/{Guid.NewGuid():N}.jpg"; });

        var result = await CreateService(userId, templates: TemplateRepository(RecolorableTemplate(sharedId), own), batches: batches,
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: compositor)
            .GenerateAllAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        // The red one still follows the job; the white one is made its own way.
        added.Should().HaveCount(2);
        added.Should().ContainSingle(m => m.MockupTemplateId == sharedId && m.GarmentColor == "#B22222");
        var custom = added.Single(m => m.MockupTemplateId == ownId);
        custom.GarmentColor.Should().Be("#111111");
        custom.BackgroundColor.Should().Be("#22262E");
        calls.Should().ContainSingle(call => call.BaseUrl == "https://cdn/other-photo.jpg")
            .Which.Position.Should().Be(new MockupPosition(10, 20, 300, 400));
        var shown = result.Value.Images.Single(i => i.MockupTemplateId == ownId);
        shown.SlotKey.Should().Be(slot);
        shown.Override!.MockupTemplateId.Should().Be(ownId);
        result.Value.Images.Single(i => i.MockupTemplateId == sharedId).Override.Should().BeNull();
    }

    [TestMethod]
    public async Task GenerateAllAsync_MockupRemovedForItsProduct_IsNotMadeAndIsListed()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var slot = MockupRules.SlotKey(image.Id, templateId, null);
        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{templateId:D}\"],\"mockupOverrides\":{{\"{slot}\":{{\"mockupTemplateId\":\"{templateId:D}\",\"removed\":true}}}}}}"
        });
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: batches,
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: StubCompositor())
            .GenerateAllAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        added.Should().BeEmpty();
        result.Value.Images.Should().BeEmpty();
        result.Value.Removed.Should().ContainSingle().Which.Should().BeEquivalentTo(new { SlotKey = slot, ProductId = product.Id, MockupTemplateId = templateId });
        // What it would look like comes with it, so it can be shown before it is put back; nothing is made for it.
        result.Value.Removed![0].MockupImageUrl.Should().NotBeNullOrEmpty();
    }

    [TestMethod]
    public async Task GenerateAllAsync_MockupSetUpOnATemplateNoLongerUsable_IsMadeWithTheJobSettingsAndSaysSo()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var slot = MockupRules.SlotKey(image.Id, templateId, null);
        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{templateId:D}\"],\"mockupOverrides\":{{\"{slot}\":{{\"mockupTemplateId\":\"{Guid.NewGuid():D}\"}}}}}}"
        });
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: batches,
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: StubCompositor())
            .GenerateAllAsync(batchJobId);

        added.Should().ContainSingle().Which.MockupTemplateId.Should().Be(templateId);
        result.Value.Errors.Should().ContainSingle(error => error.Contains("can't be used any more"));
        result.Value.Images.Single().Override.Should().BeNull();
    }

    [TestMethod]
    public async Task GenerateAllAsync_MockupThatWasRemoved_IsMadeAgainRatherThanShown()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var gone = ExistingMockup(image, product, templateId, "https://cdn/composed.jpg");
        gone.DeletedAt = DateTime.UtcNow;
        var mockupImages = MockRepo(gone);
        var added = CaptureAdded(mockupImages);

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")),
                batches: MockBatches(CompletedJob(batchJobId, userId, templateId)), rows: MockRows(row), products: MockProducts(product),
                designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: StubCompositor())
            .GenerateAllAsync(batchJobId);

        result.Value.GeneratedCount.Should().Be(1);
        result.Value.Images.Single().Id.Should().NotBe(gone.Id);
    }

    [TestMethod]
    public async Task GenerateAllAsync_OlderVersionsOfAMockup_GoUnlessTheyAreAlreadyVideoSourcesOrApproved()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        MockupImage Older(string url, string? contentHash = null, string approval = "pending", string source = MockupSources.Generated)
        {
            var mockup = ExistingMockup(image, product, templateId, url);
            (mockup.SourceType, mockup.ContentHash, mockup.ApprovalStatus) = (source, contentHash, approval);
            return mockup;
        }
        var stale = Older("https://cdn/made-before-the-template-was-edited.jpg");
        var otherTemplate = Older("https://cdn/template-taken-out.jpg");
        otherTemplate.MockupTemplateId = Guid.NewGuid();
        var imported = Older("https://cdn/imported.jpg", contentHash: "a-hash");
        var approved = Older("https://cdn/approved.jpg", approval: "approved");
        var uploaded = Older("https://cdn/uploaded.jpg", source: "uploaded");
        var current = Older("https://cdn/composed.jpg");
        var mockupImages = MockRepo(stale, otherTemplate, imported, approved, uploaded, current);
        var added = CaptureAdded(mockupImages);
        var unitOfWork = MockUnitOfWork();

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: MockBatches(job),
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages,
                compositor: StubCompositor(), unitOfWork: unitOfWork)
            .GenerateAllAsync(job.Id);

        result.Value.Images.Single().Id.Should().Be(current.Id);
        added.Should().BeEmpty();
        stale.DeletedAt.Should().NotBeNull();
        otherTemplate.DeletedAt.Should().NotBeNull();
        new[] { imported, approved, uploaded, current }.Should().OnlyContain(x => x.DeletedAt == null);
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task GenerateAllAsync_TemplateThatCannotBeMadeThisTime_KeepsItsEarlierMockups()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var earlier = ExistingMockup(image, product, templateId, "https://cdn/composed.jpg");
        earlier.SourceType = MockupSources.Generated;
        var compositor = new Mock<IMockupCompositor>();
        compositor.Setup(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(), It.IsAny<MockupLayers?>()))
            .Throws(new InvalidOperationException("No upload marker."));

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: MockBatches(job),
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: MockRepo(earlier),
                compositor: compositor)
            .GenerateAllAsync(job.Id);

        result.Value.Errors.Should().ContainSingle();
        earlier.DeletedAt.Should().BeNull();
    }

    [TestMethod]
    public async Task GetJobMockupsAsync_OlderVersionsOfAMockup_AreOnlyLeftOutNotRemoved()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var stale = ExistingMockup(image, product, templateId, "https://cdn/made-before-the-template-was-edited.jpg");
        stale.SourceType = MockupSources.Generated;

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: MockBatches(job),
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: MockRepo(stale),
                compositor: StubCompositor())
            .GetJobMockupsAsync(job.Id);

        result.Value.Images.Should().BeEmpty();
        stale.DeletedAt.Should().BeNull();
    }

    [TestMethod]
    public async Task SaveOverrideAsync_KeepsTheChangeThroughAnotherApplyAndEveryLaterGeneration()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var batches = MockBatches(job);
        var templates = TemplateRepository(MakeTemplate(templateId, "tshirt"));
        var slot = MockupRules.SlotKey(image.Id, templateId, null);
        var positions = new List<MockupPosition>();
        var compositor = new Mock<IMockupCompositor>();
        compositor.Setup(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(), It.IsAny<MockupLayers?>()))
            .Returns<string, string, MockupPosition, MockupLayers?>((_, _, position, _) => { positions.Add(position); return $"https://cdn/{position.X}.jpg"; });
        MockupTemplateService Service() => CreateService(userId, templates: templates, batches: batches, rows: MockRows(row),
            products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: MockRepo<MockupImage>(), compositor: compositor);

        var saved = await Service().SaveOverrideAsync(job.Id,
            new SaveMockupOverrideRequestDto(slot, new(templateId, null, null, new(5, 6, 50, 60))));

        saved.IsSuccess.Should().BeTrue();
        saved.Value.Images.Single().Override!.PrintArea.Should().Be(new MockupPrintAreaDto(5, 6, 50, 60));
        positions.Should().Equal(new MockupPosition(5, 6, 50, 60));

        // Choosing the job's templates again leaves the mock-up made its own way as it is.
        (await Service().ApplyAsync(job.Id, new ApplyMockupTemplatesRequestDto([templateId]))).IsSuccess.Should().BeTrue();
        job.Config.Should().Contain("mockupOverrides").And.Contain(slot);
        positions.Clear();
        await Service().GenerateAllAsync(job.Id);
        positions.Should().Equal(new MockupPosition(5, 6, 50, 60));
    }

    [TestMethod]
    [DataRow(null, true, DisplayName = "not a video source yet: removed")]
    [DataRow("a-hash", false, DisplayName = "already a video source: kept for the seller")]
    public async Task SaveOverrideAsync_TheMockupItReplaces_GoesUnlessItIsAlreadyAVideoSource(string? contentHash, bool removed)
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var old = ExistingMockup(image, product, templateId, "https://cdn/old.jpg");
        old.SourceType = MockupSources.Generated;
        old.ContentHash = contentHash;
        var mockupImages = MockRepo(old);
        CaptureAdded(mockupImages);

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: MockBatches(job),
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: StubCompositor())
            .SaveOverrideAsync(job.Id, new SaveMockupOverrideRequestDto(MockupRules.SlotKey(image.Id, templateId, null),
                new(templateId, null, null, new(1, 1, 10, 10)), old.Id));

        result.IsSuccess.Should().BeTrue();
        (old.DeletedAt is not null).Should().Be(removed);
        mockupImages.Verify(x => x.UpdateAsync(old, It.IsAny<bool>(), It.IsAny<CancellationToken>()), removed ? Times.Once() : Times.Never());
    }

    [TestMethod]
    public async Task SaveOverrideAsync_WithAColorAndABackground_StoresThemForTheTemplateThatAllowsThem()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var mapService = MockMapService();
        mapService.Setup(x => x.EnsureCutMaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);

        var result = await CreateService(userId, templates: TemplateRepository(RecolorableTemplate(templateId)), batches: MockBatches(job),
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages,
                compositor: ColorAwareCompositor(), mapService: mapService)
            .SaveOverrideAsync(job.Id, new SaveMockupOverrideRequestDto(MockupRules.SlotKey(image.Id, templateId, null),
                new(templateId, "#b22222", "#ede6da", null)));

        result.IsSuccess.Should().BeTrue();
        added.Single().GarmentColor.Should().Be("#B22222");
        added.Single().BackgroundColor.Should().Be("#EDE6DA");
        result.Value.Images.Single().Override.Should().Be(new MockupOverrideDto(templateId, "#B22222", "#EDE6DA", null));
    }

    [TestMethod]
    public async Task SaveOverrideAsync_RemovingAMockup_ListsItAsRemoved()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var slot = MockupRules.SlotKey(image.Id, templateId, null);

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: MockBatches(job),
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: MockRepo<MockupImage>(), compositor: StubCompositor())
            .SaveOverrideAsync(job.Id, new SaveMockupOverrideRequestDto(slot, new(templateId, "#FFFFFF", null, null, Removed: true)));

        result.Value.Images.Should().BeEmpty();
        result.Value.Removed.Should().ContainSingle().Which.SlotKey.Should().Be(slot);
    }

    [TestMethod]
    public async Task SaveOverridesAsync_AColorAddedToOneMockup_IsMadeBesideTheJobsAndGoesWhenRemovedAgain()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var template = RecolorableTemplate(templateId);
        var jobSlot = MockupRules.SlotKey(image.Id, templateId, template.GarmentColor);
        var addedSlot = MockupRules.SlotKey(image.Id, templateId, "#B22222");
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);
        MockupTemplateService Service() => CreateService(userId, templates: TemplateRepository(template), batches: MockBatches(job),
            rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages,
            compositor: ColorAwareCompositor());

        var result = await Service().SaveOverridesAsync(job.Id, new SaveMockupOverridesRequestDto(
            [new SaveMockupOverrideRequestDto(addedSlot, new(templateId, "#B22222", null, null))]));

        result.IsSuccess.Should().BeTrue();
        result.Value.Images.Select(item => item.SlotKey).Should().BeEquivalentTo([jobSlot, addedSlot]);
        added.Select(item => item.GarmentColor).Should().Contain("#B22222");

        var removed = await Service().SaveOverridesAsync(job.Id, new SaveMockupOverridesRequestDto(
            [new SaveMockupOverrideRequestDto(addedSlot, new(templateId, "#B22222", null, null, Removed: true))]));

        removed.Value.Images.Select(item => item.SlotKey).Should().Equal(jobSlot);
        // Not one of the job's own, so it is not offered back.
        removed.Value.Removed.Should().BeEmpty();
    }

    [TestMethod]
    public async Task SaveOverridesAsync_MockupMovedToATemplateWithABack_GetsTheBackOnlyWhileItsFrontIsThere()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, jobTemplateId) = CompletedTeeJob(userId);
        var frontId = Guid.NewGuid();
        var backId = Guid.NewGuid();
        var front = MakeTemplate(frontId, "tshirt");
        front.PrintAreaConfig = $"{{\"x\":0,\"y\":0,\"width\":100,\"height\":100,\"views\":{{\"back\":\"{backId:D}\"}}}}";
        var back = MakeTemplate(backId, "tshirt");
        back.PrintAreaConfig = $"{{\"x\":0,\"y\":0,\"width\":100,\"height\":100,\"view\":\"back\",\"mainTemplateId\":\"{frontId:D}\"}}";
        var jobSlot = MockupRules.SlotKey(image.Id, jobTemplateId, null);
        var backSlot = MockupRules.SlotKey(image.Id, backId, null);
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);
        MockupTemplateService Service() => CreateService(userId, templates: TemplateRepository(MakeTemplate(jobTemplateId, "tshirt"), front, back),
            batches: MockBatches(job), rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image),
            mockupImages: mockupImages, compositor: StubCompositor());

        // The job's template has no back; this mock-up moved to one that has, and gets its back beside it.
        var moved = await Service().SaveOverridesAsync(job.Id, new SaveMockupOverridesRequestDto([
            new SaveMockupOverrideRequestDto(jobSlot, new(frontId, null, null, null)),
            new SaveMockupOverrideRequestDto(backSlot, new(backId, null, null, null))]));

        moved.IsSuccess.Should().BeTrue();
        moved.Value.Images.Select(item => item.SlotKey).Should().BeEquivalentTo([jobSlot, backSlot]);
        added.Should().Contain(item => item.MockupTemplateId == backId && item.Role == "AlternativeAngle");

        // Back on the job's template, the back is no longer made, though its edit is still stored.
        var movedBack = await Service().SaveOverridesAsync(job.Id, new SaveMockupOverridesRequestDto([
            new SaveMockupOverrideRequestDto(jobSlot, new(jobTemplateId, null, null, null))]));

        movedBack.IsSuccess.Should().BeTrue();
        movedBack.Value.Images.Select(item => item.SlotKey).Should().Equal(jobSlot);
    }

    [TestMethod]
    public async Task SaveOverrideAsync_SlotOnATemplateThatIsNoOtherSide_IsNotFound()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, jobTemplateId) = CompletedTeeJob(userId);
        var otherId = Guid.NewGuid();

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(jobTemplateId, "tshirt"), MakeTemplate(otherId, "tshirt")),
                batches: MockBatches(job), rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image))
            .SaveOverrideAsync(job.Id, new(MockupRules.SlotKey(image.Id, otherId, null), new(otherId, null, null, null)));

        result.Error.Code.Should().Be("BatchMockups.SlotNotFound");
    }

    [TestMethod]
    public async Task ResetOverrideAsync_PutsTheMockupBackOnTheJobSettings()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var slot = MockupRules.SlotKey(image.Id, templateId, null);
        job.Config = $"{{\"mockupTemplateIds\":[\"{templateId:D}\"],\"mockupOverrides\":{{\"{slot}\":{{\"mockupTemplateId\":\"{templateId:D}\",\"removed\":true}}}}}}";

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: MockBatches(job),
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: MockRepo<MockupImage>(), compositor: StubCompositor())
            .ResetOverrideAsync(job.Id, slot, null);

        result.IsSuccess.Should().BeTrue();
        result.Value.Images.Should().ContainSingle().Which.Override.Should().BeNull();
        result.Value.Removed.Should().BeEmpty();
        job.Config.Should().NotContain("mockupOverrides").And.Contain("mockupTemplateIds");
    }

    [TestMethod]
    public async Task SaveOverrideAsync_TemplateForAnotherProductType_IsRefused()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var mugId = Guid.NewGuid();

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt"), MakeTemplate(mugId, "mug")),
                batches: MockBatches(job), rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image))
            .SaveOverrideAsync(job.Id, new SaveMockupOverrideRequestDto(MockupRules.SlotKey(image.Id, templateId, null), new(mugId, null, null, null)));

        result.Error.Code.Should().Be("BatchMockups.TemplateNotForProduct");
        job.Config.Should().NotContain("mockupOverrides");
    }

    [TestMethod]
    public async Task SaveOverrideAsync_ColorOrPrintAreaTheTemplateCannotTake_IsRefused()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var slot = MockupRules.SlotKey(image.Id, templateId, null);
        MockupTemplateService Service() => CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")),
            batches: MockBatches(job), rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image));

        (await Service().SaveOverrideAsync(job.Id, new(slot, new(templateId, "#B22222", null, null)))).Error.Code.Should().Be("BatchMockups.RecolorNotAllowed");
        (await Service().SaveOverrideAsync(job.Id, new(slot, new(templateId, null, "#EDE6DA", null)))).Error.Code.Should().Be("BatchMockups.BackgroundNotAllowed");
        // The template's photo is 2000 x 2000.
        (await Service().SaveOverrideAsync(job.Id, new(slot, new(templateId, null, null, new(1900, 0, 200, 200))))).Error.Type.Should().Be(APCS.Common.Models.ErrorType.Validation);
        (await Service().SaveOverrideAsync(job.Id, new("not-a-slot", new(templateId, null, null, null)))).Error.Type.Should().Be(APCS.Common.Models.ErrorType.Validation);
        job.Config.Should().NotContain("mockupOverrides");
    }

    // ---- Templates linked to a Printify product ----

    private static MockupTemplate PrintifyTemplate(Guid id, long blueprintId = 12)
    {
        var template = RecolorableTemplate(id);
        template.PrintAreaConfig = "{\"x\":500,\"y\":500,\"width\":400,\"height\":400}";
        template.MockupTemplatePrintifyLink = new MockupTemplatePrintifyLink
        {
            MockupTemplateId = id, BlueprintId = blueprintId, BlueprintTitle = "Unisex Jersey Short Sleeve Tee",
            PrintProviderId = 99, PrintProviderTitle = "Printify Choice", DefaultSizes = ["S", "M", "L"],
        };
        return template;
    }

    private static Mock<IRepository<PrintifyColorMap>> ColorMap(params (string Hex, string Name, long? BlueprintId)[] rows) =>
        MockRepo(rows.Select((row, index) => new PrintifyColorMap
        {
            Id = Guid.NewGuid(), Hex = row.Hex, PrintifyName = row.Name, BlueprintId = row.BlueprintId,
            CreatedAt = new DateTime(2026, 11, 11, 0, 0, index, DateTimeKind.Utc),
        }).ToArray());

    [TestMethod]
    public async Task ListAsync_PrintifyTemplate_ListsItsBlueprintsColors_WhiteAndBlackFirst()
    {
        var linkedId = Guid.NewGuid();
        var plainId = Guid.NewGuid();
        var colors = ColorMap(
            ("#252A3F", "Navy", 12), ("#232424", "Black", 12), ("#FFFFFF", "White", 12),
            ("#282828", "Black", 6),
            ("#000080", "Navy", null), ("#B8B8B9", "Sport Grey", null));

        var result = await CreateService(Guid.NewGuid(), templates: TemplateRepository(PrintifyTemplate(linkedId), MakeTemplate(plainId, "tshirt")),
            printifyColors: colors).ListAsync(null);

        result.IsSuccess.Should().BeTrue();
        var printify = result.Value.Single(template => template.Id == linkedId).Printify!;
        printify.BlueprintId.Should().Be(12);
        printify.PrintProviderTitle.Should().Be("Printify Choice");
        printify.DefaultSizes.Should().Equal("S", "M", "L");
        // The blueprint's own Navy wins over the shared one; a shared color it has no row for fills in.
        printify.Colors.Should().Equal(
            new PrintifyGarmentColorDto("White", "#FFFFFF"), new PrintifyGarmentColorDto("Black", "#232424"),
            new PrintifyGarmentColorDto("Navy", "#252A3F"), new PrintifyGarmentColorDto("Sport Grey", "#B8B8B9"));
        result.Value.Single(template => template.Id == plainId).Printify.Should().BeNull();
    }

    [TestMethod]
    public async Task ApplyAsync_PrintifyTemplate_OnlyTakesItsPrintifyColors()
    {
        var userId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var teeId = Guid.NewGuid();
        var batch = new BatchJob { Id = batchId, UserId = userId, Name = "B", Status = "completed", Config = "{}" };
        var batches = MockBatches(batch);
        batches.Setup(r => r.UpdateAsync(It.IsAny<BatchJob>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        MockupTemplateService Service() => CreateService(userId, templates: TemplateRepository(PrintifyTemplate(teeId)), batches: batches,
            rows: MockRows(), printifyColors: ColorMap(("#232424", "Black", 12), ("#252A3F", "Navy", 12)));

        var stray = await Service().ApplyAsync(batchId, new ApplyMockupTemplatesRequestDto([teeId],
            TemplateColors: new Dictionary<Guid, IReadOnlyList<string>> { [teeId] = ["#232424", "#1F2A44"] }));
        stray.Error.Type.Should().Be(APCS.Common.Models.ErrorType.Validation);
        stray.Error.Message.Should().Contain("#1F2A44");
        batch.Config.Should().NotContain("mockupTemplateColors");

        var offered = await Service().ApplyAsync(batchId, new ApplyMockupTemplatesRequestDto([teeId],
            TemplateColors: new Dictionary<Guid, IReadOnlyList<string>> { [teeId] = ["#232424", "#252a3f"] }));
        offered.IsSuccess.Should().BeTrue();
        offered.Value.TemplateColors![teeId].Should().Equal("#232424", "#252A3F");
    }

    [TestMethod]
    public async Task ApplyAsync_APrintPosition_IsKeptOnTheJob_AndLeavesTheSharedTemplateAlone()
    {
        var userId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var teeId = Guid.NewGuid();
        var batch = new BatchJob { Id = batchId, UserId = userId, Name = "B", Status = "completed", Config = "{}" };
        var batches = MockBatches(batch);
        batches.Setup(r => r.UpdateAsync(It.IsAny<BatchJob>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var shared = MakeTemplate(teeId, "tshirt");
        shared.UserId = null;
        shared.IsSystemTemplate = true;
        shared.PrintAreaConfig = "{\"x\":500,\"y\":500,\"width\":400,\"height\":400}";
        var before = shared.PrintAreaConfig;
        var templates = TemplateRepository(shared);
        var placement = new MockupTemplatePlacementDto(600, 700, 300, 300, 10);

        var result = await CreateService(userId, templates: templates, batches: batches, rows: MockRows())
            .ApplyAsync(batchId, new ApplyMockupTemplatesRequestDto([teeId],
                TemplatePlacements: new Dictionary<Guid, MockupTemplatePlacementDto> { [teeId] = placement }), cancellationToken: TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.TemplatePlacements![teeId].Should().Be(placement);
        MockupRules.ReadTemplatePlacements(batch.Config)[teeId].Should().Be(placement);
        shared.PrintAreaConfig.Should().Be(before);
        templates.Verify(r => r.UpdateAsync(It.IsAny<MockupTemplate>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task ApplyAsync_PrintifyTemplate_KeepsThePrintPositionInsideItsPrintArea()
    {
        var userId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var teeId = Guid.NewGuid();
        var batch = new BatchJob { Id = batchId, UserId = userId, Name = "B", Status = "completed", Config = "{}" };
        var batches = MockBatches(batch);
        batches.Setup(r => r.UpdateAsync(It.IsAny<BatchJob>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        MockupTemplateService Service() => CreateService(userId, templates: TemplateRepository(PrintifyTemplate(teeId)), batches: batches, rows: MockRows());
        ApplyMockupTemplatesRequestDto At(int x, int y) => new([teeId],
            TemplatePlacements: new Dictionary<Guid, MockupTemplatePlacementDto> { [teeId] = new(x, y, 200, 200) });

        // Printify's print area is (500, 500) 400 x 400.
        (await Service().ApplyAsync(batchId, At(800, 800), cancellationToken: TestContext.CancellationToken)).IsFailure.Should().BeTrue();
        batch.Config.Should().NotContain(MockupRules.TemplatePlacementsConfigKey);

        (await Service().ApplyAsync(batchId, At(550, 550), cancellationToken: TestContext.CancellationToken)).IsSuccess.Should().BeTrue();
    }

    // A Printify hoodie with a photo of its back, whose print area is (500, 500) 400 x 400 on each photo.
    private static (MockupTemplate Front, MockupTemplate Back) PrintifyFrontAndBack(Guid frontId)
    {
        var front = PrintifyTemplate(frontId);
        var back = MakeTemplate(Guid.NewGuid(), "tshirt");
        front.PrintAreaConfig = MockupRules.WithViewLinks(front.PrintAreaConfig, new Dictionary<string, Guid> { [MockupRules.ViewBack] = back.Id }, null);
        back.UserId = null;
        back.PrintAreaConfig = $$"""{"x":500,"y":500,"width":400,"height":400,"view":"back","mainTemplateId":"{{frontId}}"}""";
        return (front, back);
    }

    [TestMethod]
    public async Task ApplyAsync_APrintPositionOnTheBack_IsKept_AndHeldToTheBacksPrintArea()
    {
        var userId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var frontId = Guid.NewGuid();
        var (front, back) = PrintifyFrontAndBack(frontId);
        var batch = new BatchJob { Id = batchId, UserId = userId, Name = "B", Status = "completed", Config = "{}" };
        var batches = MockBatches(batch);
        batches.Setup(r => r.UpdateAsync(It.IsAny<BatchJob>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        MockupTemplateService Service() => CreateService(userId, templates: TemplateRepository(front, back), batches: batches, rows: MockRows());
        ApplyMockupTemplatesRequestDto At(Guid photoId, int x, int y) => new([frontId],
            TemplatePlacements: new Dictionary<Guid, MockupTemplatePlacementDto> { [photoId] = new(x, y, 200, 200) });

        // The back is held to its own print area, by the Printify product its front is linked to.
        (await Service().ApplyAsync(batchId, At(back.Id, 800, 800), cancellationToken: TestContext.CancellationToken)).IsFailure.Should().BeTrue();
        batch.Config.Should().NotContain(MockupRules.TemplatePlacementsConfigKey);

        (await Service().ApplyAsync(batchId, At(back.Id, 550, 650), cancellationToken: TestContext.CancellationToken)).IsSuccess.Should().BeTrue();
        MockupRules.ReadTemplatePlacements(batch.Config).Should().ContainSingle().Which.Should()
            .Be(new KeyValuePair<Guid, MockupTemplatePlacementDto>(back.Id, new(550, 650, 200, 200)));
    }

    [TestMethod]
    public async Task ApplyAsync_APrintPositionOfAPhotoTheTemplatesDoNotHave_IsLeftOut()
    {
        var userId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var frontId = Guid.NewGuid();
        var (front, back) = PrintifyFrontAndBack(frontId);
        // The side was taken off the template after the seller moved the design on it.
        back.IsActive = false;
        var batch = new BatchJob { Id = batchId, UserId = userId, Name = "B", Status = "completed", Config = "{}" };
        var batches = MockBatches(batch);
        batches.Setup(r => r.UpdateAsync(It.IsAny<BatchJob>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateService(userId, templates: TemplateRepository(front, back), batches: batches, rows: MockRows())
            .ApplyAsync(batchId, new ApplyMockupTemplatesRequestDto([frontId], TemplatePlacements: new Dictionary<Guid, MockupTemplatePlacementDto>
            {
                [back.Id] = new(550, 550, 200, 200),
                [Guid.NewGuid()] = new(550, 550, 200, 200),
            }), cancellationToken: TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.TemplatePlacements.Should().BeEmpty();
        batch.Config.Should().NotContain(MockupRules.TemplatePlacementsConfigKey);
    }

    [TestMethod]
    public async Task GenerateAllAsync_TheJobsPrintPositionOnTheBack_MovesTheBackAlone()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var frontId = Guid.NewGuid();
        var (front, back) = PrintifyFrontAndBack(frontId);
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{frontId:D}\"],\"mockupTemplatePlacements\":{{\"{back.Id:D}\":{{\"x\":550,\"y\":650,\"width\":200,\"height\":200,\"rotation\":0}}}}}}",
        });
        var positions = new List<MockupPosition>();
        var compositor = new Mock<IMockupCompositor>();
        compositor.Setup(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(), It.IsAny<MockupLayers?>()))
            .Returns<string, string, MockupPosition, MockupLayers?>((_, _, position, _) => { positions.Add(position); return $"https://cdn/{Guid.NewGuid():N}.jpg"; });

        var result = await CreateService(userId, templates: TemplateRepository(front, back), batches: batches,
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: MockRepo<MockupImage>(), compositor: compositor)
            .GenerateAllAsync(batchJobId, cancellationToken: TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        positions.Should().BeEquivalentTo([new MockupPosition(500, 500, 400, 400), new MockupPosition(550, 650, 200, 200)]);
    }

    [TestMethod]
    public async Task GenerateAllAsync_TheJobsPrintPosition_PlacesTheDesign()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{templateId:D}\"],\"mockupTemplatePlacements\":{{\"{templateId:D}\":{{\"x\":100,\"y\":200,\"width\":300,\"height\":400,\"rotation\":0}}}}}}",
        });
        var positions = new List<MockupPosition>();
        var compositor = new Mock<IMockupCompositor>();
        compositor.Setup(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(), It.IsAny<MockupLayers?>()))
            .Returns<string, string, MockupPosition, MockupLayers?>((_, _, position, _) => { positions.Add(position); return $"https://cdn/{Guid.NewGuid():N}.jpg"; });

        var result = await CreateService(userId, templates: TemplateRepository(RecolorableTemplate(templateId)), batches: batches,
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: MockRepo<MockupImage>(), compositor: compositor)
            .GenerateAllAsync(batchJobId, cancellationToken: TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        positions.Should().ContainSingle().Which.Should().Be(new MockupPosition(100, 200, 300, 400));
        result.Value.TemplatePlacements![templateId].Should().Be(new MockupTemplatePlacementDto(100, 200, 300, 400));
    }

    [TestMethod]
    public async Task SaveOverrideAsync_TheBackOfAPrintifyTemplate_KeepsTheDesignInsideItsPrintArea()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var backId = Guid.NewGuid();
        var front = PrintifyTemplate(templateId);
        front.PrintAreaConfig = $$$"""{"x":500,"y":500,"width":400,"height":400,"views":{"back":"{{{backId}}}"}}""";
        var back = RecolorableTemplate(backId);
        back.PrintAreaConfig = $$"""{"x":500,"y":500,"width":400,"height":400,"view":"back","mainTemplateId":"{{templateId}}"}""";
        var slot = MockupRules.SlotKey(image.Id, backId, null);
        MockupTemplateService Service() => CreateService(userId, templates: TemplateRepository(front, back),
            batches: MockBatches(job), rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image),
            mockupImages: MockRepo<MockupImage>(), compositor: ColorAwareCompositor());

        var past = await Service().SaveOverrideAsync(job.Id, new(slot, new(backId, null, null, new(800, 800, 200, 200))), cancellationToken: TestContext.CancellationToken);
        past.Error.Message.Should().Contain("Printify print area");
        job.Config.Should().NotContain("mockupOverrides");

        var inside = await Service().SaveOverrideAsync(job.Id, new(slot, new(backId, null, null, new(550, 600, 200, 150))), cancellationToken: TestContext.CancellationToken);
        inside.IsSuccess.Should().BeTrue();
    }

    [TestMethod]
    public async Task SaveOverrideAsync_PrintifyTemplate_KeepsTheDesignInsideItsPrintArea()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var slot = MockupRules.SlotKey(image.Id, templateId, null);
        // The template's print area, which is Printify's, is (500, 500) 400 x 400 on a 2000 x 2000 photo.
        MockupTemplateService Service() => CreateService(userId, templates: TemplateRepository(PrintifyTemplate(templateId)),
            batches: MockBatches(job), rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image),
            mockupImages: MockRepo<MockupImage>(), compositor: ColorAwareCompositor());

        var past = await Service().SaveOverrideAsync(job.Id, new(slot, new(templateId, null, null, new(800, 800, 200, 200))));
        past.Error.Message.Should().Contain("Printify print area");
        // Turned, a box that fits straight sticks out at its corners.
        var turned = await Service().SaveOverrideAsync(job.Id, new(slot, new(templateId, null, null, null,
            Areas: [new MockupAreaDto(MockupRules.MainAreaKey, null, 500, 500, 400, 400, 30, MockupRules.SourceSame)])));
        turned.Error.Message.Should().Contain("Printify print area");
        job.Config.Should().NotContain("mockupOverrides");

        var inside = await Service().SaveOverrideAsync(job.Id, new(slot, new(templateId, null, null, new(550, 600, 200, 150))));
        inside.IsSuccess.Should().BeTrue();
        job.Config.Should().Contain("mockupOverrides");
    }

    [TestMethod]
    public async Task SaveOverrideAsync_TemplateNotLinkedToPrintify_MayMoveItsPrintAreaAnywhereOnThePhoto()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);

        var result = await CreateService(userId, templates: TemplateRepository(RecolorableTemplate(templateId)), batches: MockBatches(job),
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: MockRepo<MockupImage>(),
                compositor: ColorAwareCompositor())
            .SaveOverrideAsync(job.Id, new(MockupRules.SlotKey(image.Id, templateId, null), new(templateId, null, null, new(500, 500, 300, 300))));

        result.IsSuccess.Should().BeTrue();
    }

    [TestMethod]
    [DataRow("running", "BatchMockups.JobGenerating")]
    [DataRow("draft", "BatchMockups.JobNotReady")]
    public async Task SaveOverrideAsync_JobThatIsNotFinished_IsRefused(string status, string code)
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        job.Status = status;

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: MockBatches(job),
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image))
            .SaveOverrideAsync(job.Id, new(MockupRules.SlotKey(image.Id, templateId, null), new(templateId, null, null, null)));

        result.Error.Code.Should().Be(code);
    }

    [TestMethod]
    public async Task SaveOverrideAsync_MockupTheJobDoesNotMake_IsNotFound()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var (_, _, otherImage) = MakeProductRow(userId, Guid.NewGuid(), "tshirt");
        MockupTemplateService Service() => CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")),
            batches: MockBatches(job), rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image, otherImage));

        // A template the job did not select, and a design of another job.
        (await Service().SaveOverrideAsync(job.Id, new(MockupRules.SlotKey(image.Id, Guid.NewGuid(), null), new(templateId, null, null, null))))
            .Error.Code.Should().Be("BatchMockups.SlotNotFound");
        (await Service().SaveOverrideAsync(job.Id, new(MockupRules.SlotKey(otherImage.Id, templateId, null), new(templateId, null, null, null))))
            .Error.Code.Should().Be("BatchMockups.SlotNotFound");
        (await Service().ResetOverrideAsync(job.Id, "not-a-slot", null)).Error.Code.Should().Be("BatchMockups.SlotNotFound");
    }

    [TestMethod]
    public async Task SaveOverrideAsync_SomeoneElsesJobOrNoUser_IsRefused()
    {
        var (job, row, product, image, templateId) = CompletedTeeJob(Guid.NewGuid());
        var request = new SaveMockupOverrideRequestDto(MockupRules.SlotKey(image.Id, templateId, null), new(templateId, null, null, null));

        (await CreateService(Guid.NewGuid(), batches: MockBatches(job)).SaveOverrideAsync(job.Id, request)).Error.Code.Should().Be("BatchMockups.BatchNotFound");
        (await CreateService(null, batches: MockBatches(job)).SaveOverrideAsync(job.Id, request)).Error.Type.Should().Be(APCS.Common.Models.ErrorType.Unauthorized);
        (await CreateService(null, batches: MockBatches(job)).ResetOverrideAsync(job.Id, request.SlotKey, null)).Error.Type.Should().Be(APCS.Common.Models.ErrorType.Unauthorized);
    }

    [TestMethod]
    public async Task SaveOverridesAsync_KeepsEveryChangeAndMakesTheMockupsOnce()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var (secondRow, secondProduct, second) = MakeProductRow(userId, job.Id, "tshirt");
        var batches = MockBatches(job);
        var positions = new List<MockupPosition>();
        var compositor = new Mock<IMockupCompositor>();
        compositor.Setup(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(), It.IsAny<MockupLayers?>()))
            .Returns<string, string, MockupPosition, MockupLayers?>((_, key, position, _) => { positions.Add(position); return $"https://cdn/{key}/{position.X}.jpg"; });
        var first = MockupRules.SlotKey(image.Id, templateId, null);
        var other = MockupRules.SlotKey(second.Id, templateId, null);

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: batches, rows: MockRows(row, secondRow),
                products: MockProducts(product, secondProduct), designImages: MockDesignImages(image, second), mockupImages: MockRepo<MockupImage>(), compositor: compositor)
            .SaveOverridesAsync(job.Id, new SaveMockupOverridesRequestDto([
                new(first, new(templateId, null, null, new(5, 6, 50, 60))),
                new(other, new(templateId, null, null, new(5, 6, 50, 60)))]));

        result.IsSuccess.Should().BeTrue();
        result.Value.Images.Should().HaveCount(2).And.OnlyContain(item => item.Override!.PrintArea == new MockupPrintAreaDto(5, 6, 50, 60));
        positions.Should().Equal(new MockupPosition(5, 6, 50, 60), new MockupPosition(5, 6, 50, 60));
        job.Config.Should().Contain(first).And.Contain(other);
        batches.Verify(x => x.UpdateAsync(job, true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task SaveOverridesAsync_ABackgroundForMockupsOfOneTemplate_MakesSureOfItsCutMaskOnce()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var (secondRow, secondProduct, second) = MakeProductRow(userId, job.Id, "tshirt");
        var mapService = MockMapService();
        mapService.Setup(x => x.EnsureCutMaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);

        var result = await CreateService(userId, templates: TemplateRepository(RecolorableTemplate(templateId)), batches: MockBatches(job),
                rows: MockRows(row, secondRow), products: MockProducts(product, secondProduct), designImages: MockDesignImages(image, second), mockupImages: mockupImages,
                compositor: ColorAwareCompositor(), mapService: mapService)
            .SaveOverridesAsync(job.Id, new SaveMockupOverridesRequestDto([
                new(MockupRules.SlotKey(image.Id, templateId, null), new(templateId, null, "#ede6da", null)),
                new(MockupRules.SlotKey(second.Id, templateId, null), new(templateId, null, "#ede6da", null))]));

        result.IsSuccess.Should().BeTrue();
        added.Should().HaveCount(2).And.OnlyContain(item => item.BackgroundColor == "#EDE6DA");
        mapService.Verify(x => x.EnsureCutMaskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task SaveOverridesAsync_OneChangeThatCannotBeKept_KeepsNone()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var (secondRow, secondProduct, second) = MakeProductRow(userId, job.Id, "tshirt");

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: MockBatches(job),
                rows: MockRows(row, secondRow), products: MockProducts(product, secondProduct), designImages: MockDesignImages(image, second))
            .SaveOverridesAsync(job.Id, new SaveMockupOverridesRequestDto([
                new(MockupRules.SlotKey(image.Id, templateId, null), new(templateId, null, null, new(5, 6, 50, 60))),
                new(MockupRules.SlotKey(second.Id, templateId, null), new(templateId, "#B22222", null, null))]));

        result.Error.Code.Should().Be("BatchMockups.RecolorNotAllowed");
        job.Config.Should().NotContain("mockupOverrides");
    }

    [TestMethod]
    public async Task SaveOverridesAsync_AMockupTheJobDoesNotMake_KeepsNone()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var (_, _, otherImage) = MakeProductRow(userId, Guid.NewGuid(), "tshirt");

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: MockBatches(job),
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image, otherImage))
            .SaveOverridesAsync(job.Id, new SaveMockupOverridesRequestDto([
                new(MockupRules.SlotKey(image.Id, templateId, null), new(templateId, null, null, null)),
                new(MockupRules.SlotKey(otherImage.Id, templateId, null), new(templateId, null, null, null))]));

        result.Error.Code.Should().Be("BatchMockups.SlotNotFound");
        job.Config.Should().NotContain("mockupOverrides");
    }

    [TestMethod]
    public async Task SaveOverridesAsync_EveryMockupItReplaces_GoesUnlessItIsAlreadyAVideoSource()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var (secondRow, secondProduct, second) = MakeProductRow(userId, job.Id, "tshirt");
        var oldFirst = ExistingMockup(image, product, templateId, "https://cdn/old-1.jpg");
        var oldSecond = ExistingMockup(second, secondProduct, templateId, "https://cdn/old-2.jpg");
        var imported = ExistingMockup(second, secondProduct, templateId, "https://cdn/imported.jpg");
        foreach (var old in new[] { oldFirst, oldSecond, imported })
            old.SourceType = MockupSources.Generated;
        imported.ContentHash = "a-hash";
        var mockupImages = MockRepo(oldFirst, oldSecond, imported);
        CaptureAdded(mockupImages);

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: MockBatches(job),
                rows: MockRows(row, secondRow), products: MockProducts(product, secondProduct), designImages: MockDesignImages(image, second), mockupImages: mockupImages,
                compositor: ColorAwareCompositor())
            .SaveOverridesAsync(job.Id, new SaveMockupOverridesRequestDto([
                new(MockupRules.SlotKey(image.Id, templateId, null), new(templateId, null, null, new(1, 1, 10, 10)), oldFirst.Id),
                new(MockupRules.SlotKey(second.Id, templateId, null), new(templateId, null, null, new(1, 1, 10, 10)), imported.Id)]));

        result.IsSuccess.Should().BeTrue();
        oldFirst.DeletedAt.Should().NotBeNull();
        imported.DeletedAt.Should().BeNull();
    }

    [TestMethod]
    public async Task SaveOverridesAsync_NoChangeOrTheSameMockupTwice_IsRefused()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var slot = MockupRules.SlotKey(image.Id, templateId, null);
        MockupTemplateService Service() => CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")),
            batches: MockBatches(job), rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image));

        (await Service().SaveOverridesAsync(job.Id, new SaveMockupOverridesRequestDto([]))).Error.Type.Should().Be(APCS.Common.Models.ErrorType.Validation);
        (await Service().SaveOverridesAsync(job.Id, new SaveMockupOverridesRequestDto([new(slot, new(templateId, null, null, null)), new(slot, new(templateId, null, null, null))])))
            .Error.Type.Should().Be(APCS.Common.Models.ErrorType.Validation);
        (await CreateService(null, batches: MockBatches(job)).SaveOverridesAsync(job.Id, new SaveMockupOverridesRequestDto([new(slot, new(templateId, null, null, null))])))
            .Error.Type.Should().Be(APCS.Common.Models.ErrorType.Unauthorized);
        job.Config.Should().NotContain("mockupOverrides");
    }

    [TestMethod]
    public void SlotKey_NamesTheDesignTemplateAndColor_AndReadsBack()
    {
        var (designId, templateId) = (Guid.NewGuid(), Guid.NewGuid());

        MockupRules.SlotKey(designId, templateId, "#b22222").Should().Be($"{designId:N}.{templateId:N}.B22222");
        MockupRules.SlotKey(designId, templateId, null).Should().EndWith(".own");
        MockupRules.TryReadSlotKey(MockupRules.SlotKey(designId, templateId, null), out var readDesign, out var readTemplate).Should().BeTrue();
        (readDesign, readTemplate).Should().Be((designId, templateId));
        MockupRules.TryReadSlotKey("../etc", out _, out _).Should().BeFalse();
    }

    private static (BatchJob Job, BatchJobProduct Row, Product Product, DesignImage Image, Guid TemplateId) CompletedTeeJob(Guid userId)
    {
        var batchJobId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        return (CompletedJob(batchJobId, userId, templateId), row, product, image, templateId);
    }

    // ---- Several print areas ----

    private const string ChestAndSleeve =
        "{\"x\":0,\"y\":0,\"width\":100,\"height\":100,\"unit\":\"px\",\"areas\":[{\"key\":\"sleeve\",\"x\":500,\"y\":500,\"width\":200,\"height\":200,\"source\":\"none\"}]}";

    // Records every composite, whichever way it is asked for, as the designs and areas it lays.
    private static (Mock<IMockupCompositor> Compositor, List<IReadOnlyList<MockupPlacement>> Calls) RecordingCompositor()
    {
        var calls = new List<IReadOnlyList<MockupPlacement>>();
        var compositor = new Mock<IMockupCompositor>();
        compositor.Setup(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(), It.IsAny<MockupLayers?>()))
            .Returns<string, string, MockupPosition, MockupLayers?>((_, key, position, layers) =>
            {
                calls.Add([new MockupPlacement(key, position, layers?.DesignWidthPx, layers?.DesignHeightPx)]);
                return $"https://cdn/{Guid.NewGuid():N}.jpg";
            });
        compositor.Setup(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<IReadOnlyList<MockupPlacement>>(), It.IsAny<MockupLayers?>()))
            .Returns<string, IReadOnlyList<MockupPlacement>, MockupLayers?>((_, placements, _) =>
            {
                calls.Add(placements);
                return $"https://cdn/{Guid.NewGuid():N}.jpg";
            });
        return (compositor, calls);
    }

    [TestMethod]
    public async Task GenerateAllAsync_SleeveSetToAnotherDesignOfTheJob_PrintsItBesideEachMockupsOwnDesign()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var (logoRow, logoProduct, logo) = MakeProductRow(userId, batchJobId, "tshirt");
        logo.StorageKey = "design-images/logo";
        var template = MakeTemplate(templateId, "tshirt");
        template.PrintAreaConfig = ChestAndSleeve;
        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{templateId:D}\"],\"mockupAreaSources\":{{\"{templateId:D}\":{{\"sleeve\":{{\"kind\":\"design\",\"designImageId\":\"{logo.Id:D}\"}}}}}}}}"
        });
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);
        var (compositor, calls) = RecordingCompositor();

        var result = await CreateService(userId, templates: TemplateRepository(template), batches: batches, rows: MockRows(row, logoRow),
                products: MockProducts(product, logoProduct), designImages: MockDesignImages(image, logo), mockupImages: mockupImages, compositor: compositor)
            .GenerateAllAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        added.Should().HaveCount(2);
        calls.Should().HaveCount(2).And.OnlyContain(placements => placements.Count == 2);
        var chest = calls.Single(placements => placements[0].OverlayStorageKey == image.StorageKey);
        chest[0].Area.Should().Be(new MockupPosition(0, 0, 100, 100));
        chest[1].OverlayStorageKey.Should().Be("design-images/logo");
        chest[1].Area.Should().Be(new MockupPosition(500, 500, 200, 200));
    }

    [TestMethod]
    public async Task GenerateAllAsync_SleeveDesignNoLongerInTheJob_LeavesTheSleeveEmptyAndSaysSo()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var template = MakeTemplate(templateId, "tshirt");
        template.PrintAreaConfig = ChestAndSleeve;
        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{templateId:D}\"],\"mockupAreaSources\":{{\"{templateId:D}\":{{\"sleeve\":{{\"kind\":\"design\",\"designImageId\":\"{Guid.NewGuid():D}\"}}}}}}}}"
        });
        var (compositor, calls) = RecordingCompositor();

        var result = await CreateService(userId, templates: TemplateRepository(template), batches: batches, rows: MockRows(row),
                products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: MockRepo<MockupImage>(), compositor: compositor)
            .GenerateAllAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        result.Value.GeneratedCount.Should().Be(1);
        calls.Should().ContainSingle().Which.Should().ContainSingle().Which.OverlayStorageKey.Should().Be(image.StorageKey);
        result.Value.Errors.Should().ContainSingle().Which.Should().Contain("no longer in this job");
    }

    [TestMethod]
    public async Task GenerateAllAsync_TemplateOfTheBack_MakesMockupsOfAnotherAngle()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var template = MakeTemplate(templateId, "tshirt");
        template.PrintAreaConfig = "{\"x\":0,\"y\":0,\"width\":100,\"height\":100,\"view\":\"back\"}";
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);

        var result = await CreateService(userId, templates: TemplateRepository(template), batches: MockBatches(CompletedJob(batchJobId, userId, templateId)),
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: StubCompositor())
            .GenerateAllAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        added.Should().ContainSingle().Which.Role.Should().Be("AlternativeAngle");
    }

    [TestMethod]
    public async Task SaveOverrideAsync_WithItsOwnAreas_TurnsTheDesignAndKeepsTheAreas()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var template = MakeTemplate(templateId, "tshirt");
        template.PrintAreaConfig = ChestAndSleeve;
        var (compositor, calls) = RecordingCompositor();
        var slot = MockupRules.SlotKey(image.Id, templateId, null);

        var result = await CreateService(userId, templates: TemplateRepository(template), batches: MockBatches(job), rows: MockRows(row),
                products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: MockRepo<MockupImage>(), compositor: compositor)
            .SaveOverrideAsync(job.Id, new(slot, new(templateId, null, null, null,
                Areas: [new MockupAreaDto(MockupRules.MainAreaKey, null, 200, 200, 400, 400, 15, MockupRules.SourceSame),
                        new MockupAreaDto("sleeve", null, 500, 500, 200, 200, Source: MockupRules.SourceSame)])));

        result.IsSuccess.Should().BeTrue();
        var placements = calls.Should().ContainSingle().Subject;
        placements.Should().HaveCount(2);
        placements[0].Rotation.Should().Be(15);
        placements[0].Area.Should().Be(new MockupPosition(200, 200, 400, 400));
        placements[1].OverlayStorageKey.Should().Be(image.StorageKey);
        MockupRules.ReadOverrides(job.Config)[slot].Areas.Should().HaveCount(2);
    }

    [TestMethod]
    public async Task SaveOverrideAsync_AreaTheTemplateDoesNotHaveOrADesignFromAnotherJob_IsRefused()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var template = MakeTemplate(templateId, "tshirt");
        template.PrintAreaConfig = ChestAndSleeve;
        var slot = MockupRules.SlotKey(image.Id, templateId, null);
        MockupTemplateService Service() => CreateService(userId, templates: TemplateRepository(template),
            batches: MockBatches(job), rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image));

        (await Service().SaveOverrideAsync(job.Id, new(slot, new(templateId, null, null, null,
                Areas: [new MockupAreaDto("collar", null, 0, 0, 10, 10)]))))
            .Error.Code.Should().Be(APCS.Common.Constants.ErrorCodes.Validation);
        (await Service().SaveOverrideAsync(job.Id, new(slot, new(templateId, null, null, null,
                Areas: [new MockupAreaDto("sleeve", null, 500, 500, 200, 200, Source: MockupRules.SourceDesign, DesignImageId: Guid.NewGuid())]))))
            .Error.Code.Should().Be("BatchMockups.AreaDesignNotFound");
        job.Config.Should().NotContain("mockupOverrides");
    }

    [TestMethod]
    public async Task SaveOverrideAsync_RemovedWithItsOwnSetup_KeepsItSoItComesBackTheSame()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var slot = MockupRules.SlotKey(image.Id, templateId, null);

        var result = await CreateService(userId, templates: TemplateRepository(MakeTemplate(templateId, "tshirt")), batches: MockBatches(job),
                rows: MockRows(row), products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: MockRepo<MockupImage>(),
                compositor: StubCompositor())
            .SaveOverrideAsync(job.Id, new(slot, new(templateId, null, null, new MockupPrintAreaDto(10, 20, 300, 300), Removed: true)));

        result.IsSuccess.Should().BeTrue();
        MockupRules.ReadOverrides(job.Config)[slot].Should().BeEquivalentTo(new { Removed = true, PrintArea = new MockupPrintAreaDto(10, 20, 300, 300) });
        var removed = result.Value.Removed.Should().ContainSingle().Subject;
        removed.Override!.PrintArea.Should().Be(new MockupPrintAreaDto(10, 20, 300, 300));
        removed.MockupImageUrl.Should().NotBeNullOrEmpty();
    }

    [TestMethod]
    public async Task SaveOverrideAsync_DesignOfAnotherProductOfTheJob_IsRefused()
    {
        var userId = Guid.NewGuid();
        var (job, row, product, image, templateId) = CompletedTeeJob(userId);
        var (otherRow, otherProduct, otherDesign) = MakeProductRow(userId, job.Id, "tshirt");
        var template = MakeTemplate(templateId, "tshirt");
        template.PrintAreaConfig = ChestAndSleeve;
        var slot = MockupRules.SlotKey(image.Id, templateId, null);

        // The product's listing is written for its own designs, so another product's can't go on its mock-up.
        var result = await CreateService(userId, templates: TemplateRepository(template), batches: MockBatches(job), rows: MockRows(row, otherRow),
                products: MockProducts(product, otherProduct), designImages: MockDesignImages(image, otherDesign))
            .SaveOverrideAsync(job.Id, new(slot, new(templateId, null, null, null,
                Areas: [new MockupAreaDto("sleeve", null, 500, 500, 200, 200, Source: MockupRules.SourceDesign, DesignImageId: otherDesign.Id)])));

        result.Error.Code.Should().Be("BatchMockups.AreaDesignNotFound");
        job.Config.Should().NotContain("mockupOverrides");
    }

    [TestMethod]
    public async Task CreateAsync_WithSeveralAreasOnTheBack_StoresThemAll()
    {
        var userId = Guid.NewGuid();
        var templates = TemplateRepository();
        var added = CaptureAdded(templates);
        var images = MockImages(uploadResult: new PublicImageUploadResult("https://cdn/x.jpg", 2000, 2000));

        var result = await CreateService(userId, templates: templates, images: images)
            .CreateAsync(new CreateMockupTemplateRequestDto("Back Tee", "tshirt", 0, 0, 0, 0, SampleFile(), View: MockupRules.ViewBack,
                Areas: [new MockupAreaDto("neck", "Neck", 900, 200, 200, 100), new MockupAreaDto(MockupRules.MainAreaKey, "Back", 600, 400, 800, 900)]));

        result.IsSuccess.Should().BeTrue();
        var layout = MockupRules.ParsePrintLayout(added.Should().ContainSingle().Subject.PrintAreaConfig)!;
        layout.View.Should().Be(MockupRules.ViewBack);
        layout.Areas.Select(area => (area.Key, area.Name, area.Source)).Should().Equal(
            (MockupRules.MainAreaKey, "Back", MockupRules.SourceSame), ("neck", "Neck", MockupRules.SourceNone));
    }

    [TestMethod]
    public async Task CreateAsync_TurnedAreaReachingOffThePhoto_IsRejected()
    {
        var images = MockImages(uploadResult: new PublicImageUploadResult("https://cdn/x.jpg", 1000, 1000));

        var result = await CreateService(Guid.NewGuid(), templates: TemplateRepository(), images: images)
            .CreateAsync(new CreateMockupTemplateRequestDto("Turned", "tshirt", 0, 0, 0, 0, SampleFile(),
                Areas: [new MockupAreaDto(MockupRules.MainAreaKey, null, 0, 0, 400, 400, 45)]));

        result.Error.Code.Should().Be(APCS.Common.Constants.ErrorCodes.Validation);
        images.Verify(x => x.DeleteImageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task ApplyAsync_KeepsWhatEachPrintAreaPrintsOnlyForAreasTheTemplateHas()
    {
        var userId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var template = MakeTemplate(templateId, "tshirt");
        template.PrintAreaConfig = ChestAndSleeve;
        var (batches, job, rows, products) = DraftJobWithATee(userId);

        var result = await CreateService(userId, templates: TemplateRepository(template), batches: batches, rows: rows, products: products)
            .ApplyAsync(job.Id, new ApplyMockupTemplatesRequestDto([templateId], AreaSources: new Dictionary<Guid, IReadOnlyDictionary<string, MockupAreaSourceDto>>
            {
                [templateId] = new Dictionary<string, MockupAreaSourceDto> { ["sleeve"] = new(MockupRules.SourceSame), ["collar"] = new(MockupRules.SourceSame) },
            }));

        result.IsSuccess.Should().BeTrue();
        MockupRules.ReadAreaSources(job.Config)[templateId].Keys.Should().Equal("sleeve");
        result.Value.AreaSources![templateId].Keys.Should().Equal("sleeve");
    }

    // ---- Photos of the other sides of a template ----

    // A tee whose front is `front` and whose back photo is a template of its own, kept with it.
    private static (MockupTemplate Front, MockupTemplate Back) TeeWithABack(Guid userId)
    {
        var front = MakeTemplate(Guid.NewGuid(), "tshirt");
        var back = MakeTemplate(Guid.NewGuid(), "tshirt");
        front.UserId = back.UserId = userId;
        front.Name = "Tee";
        back.Name = "Tee - Back";
        back.BaseImageUrl = "https://cdn/back.jpg";
        front.PrintAreaConfig = MockupRules.WithViewLinks(front.PrintAreaConfig, new Dictionary<string, Guid> { [MockupRules.ViewBack] = back.Id }, null);
        back.PrintAreaConfig = MockupRules.WithViewLinks(MockupRules.WithView(back.PrintAreaConfig, MockupRules.ViewBack), null, front.Id);
        return (front, back);
    }

    [TestMethod]
    public void ViewLinks_AreKeptThroughAChangeOfThePrintAreas()
    {
        var backId = Guid.NewGuid();
        var linked = MockupRules.WithViewLinks("{\"x\":0,\"y\":0,\"width\":10,\"height\":10}", new Dictionary<string, Guid> { [MockupRules.ViewBack] = backId, ["top"] = Guid.NewGuid() }, null);

        var changed = MockupRules.KeepViewLinks(linked, MockupRules.SerializePrintArea(new MockupPosition(5, 5, 20, 20)));

        MockupRules.ViewTemplateIds(changed).Should().Equal(new Dictionary<string, Guid> { [MockupRules.ViewBack] = backId });
        MockupRules.ParsePrintArea(changed).Should().Be(new MockupPosition(5, 5, 20, 20));
        MockupRules.MainTemplateId(changed).Should().BeNull();
    }

    [TestMethod]
    public async Task ListAsync_PhotoOfAnotherSide_IsListedWithItsTemplateOnly()
    {
        var userId = Guid.NewGuid();
        var (front, back) = TeeWithABack(userId);

        var result = await CreateService(userId, templates: TemplateRepository(front, back)).ListAsync("tshirt");

        var listed = result.Value.Should().ContainSingle().Subject;
        listed.Id.Should().Be(front.Id);
        listed.Views.Should().ContainSingle().Which.BaseImageUrl.Should().Be("https://cdn/back.jpg");
    }

    [TestMethod]
    public async Task SetViewAsync_LinksTheSideBothWaysAndMarksWhatItShows()
    {
        var userId = Guid.NewGuid();
        var front = MakeTemplate(Guid.NewGuid(), "tshirt");
        var side = MakeTemplate(Guid.NewGuid(), "tshirt");
        front.UserId = side.UserId = userId;
        var templates = TemplateRepository(front, side);
        SetupGetById(templates, front.Id, front);
        SetupGetById(templates, side.Id, side);

        var result = await CreateService(userId, templates: templates).SetViewAsync(front.Id, MockupRules.ViewLeft, side.Id);

        result.IsSuccess.Should().BeTrue();
        MockupRules.ViewTemplateIds(front.PrintAreaConfig)[MockupRules.ViewLeft].Should().Be(side.Id);
        MockupRules.MainTemplateId(side.PrintAreaConfig).Should().Be(front.Id);
        MockupRules.ParseView(side.PrintAreaConfig).Should().Be(MockupRules.ViewLeft);
        result.Value.Views.Should().ContainSingle().Which.Id.Should().Be(side.Id);
    }

    [TestMethod]
    public async Task CreateAsync_AnotherSide_IsLinkedToItsTemplateInTheSameSave()
    {
        var userId = Guid.NewGuid();
        var (front, oldBack) = TeeWithABack(userId);
        // A back photo left on its own by an earlier failed save keeps the name the new one gets.
        var loose = MakeTemplate(Guid.NewGuid(), "tshirt");
        loose.UserId = userId;
        loose.Name = "Tee - Back";
        var templates = TemplateRepository(front, oldBack, loose);
        SetupGetById(templates, front.Id, front);
        SetupGetById(templates, oldBack.Id, oldBack);
        var added = CaptureAdded(templates);
        var images = MockImages(uploadResult: new PublicImageUploadResult("https://cdn/x.jpg", 2000, 2000));

        var result = await CreateService(userId, templates: templates, images: images)
            .CreateAsync(new CreateMockupTemplateRequestDto("Tee - Back", "tshirt", 100, 100, 500, 500, SampleFile(),
                View: MockupRules.ViewBack, MainTemplateId: front.Id));

        result.IsSuccess.Should().BeTrue();
        var side = added.Should().ContainSingle().Subject;
        // Names are unique in the whole table, so the new side's name can't be the loose one's.
        side.Name.Should().Be($"Tee - Back ({side.Id.ToString("N")[..8]})");
        MockupRules.MainTemplateId(side.PrintAreaConfig).Should().Be(front.Id);
        MockupRules.ParseView(side.PrintAreaConfig).Should().Be(MockupRules.ViewBack);
        MockupRules.ViewTemplateIds(front.PrintAreaConfig)[MockupRules.ViewBack].Should().Be(side.Id);
        oldBack.IsActive.Should().BeFalse();
        templates.Verify(r => r.AddAsync(side, false, It.IsAny<CancellationToken>()), Times.Once);
        templates.Verify(r => r.UpdateAsync(front, true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task CreateAsync_SideOfAnotherSellersTemplateOrAFront_IsRefusedBeforeUpload()
    {
        var userId = Guid.NewGuid();
        var foreign = MakeTemplate(Guid.NewGuid(), "tshirt");
        foreign.UserId = Guid.NewGuid();
        var templates = TemplateRepository(foreign);
        SetupGetById(templates, foreign.Id, foreign);
        var images = MockImages();
        MockupTemplateService Service() => CreateService(userId, templates: templates, images: images);

        (await Service().CreateAsync(new CreateMockupTemplateRequestDto("Back", "tshirt", 0, 0, 100, 100, SampleFile(),
                View: MockupRules.ViewBack, MainTemplateId: foreign.Id)))
            .Error.Code.Should().Be(MockupErrors.UpdateNotOwner().Code);
        (await Service().CreateAsync(new CreateMockupTemplateRequestDto("Front", "tshirt", 0, 0, 100, 100, SampleFile(),
                View: MockupRules.ViewFront, MainTemplateId: foreign.Id)))
            .Error.Code.Should().Be(APCS.Common.Constants.ErrorCodes.Validation);
        images.Verify(x => x.UploadImageWithMetadataAsync(It.IsAny<UploadFileDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task SetViewAsync_TakingTheSideOff_RemovesItsPhoto()
    {
        var userId = Guid.NewGuid();
        var (front, back) = TeeWithABack(userId);
        var templates = TemplateRepository(front, back);
        SetupGetById(templates, front.Id, front);
        SetupGetById(templates, back.Id, back);

        var result = await CreateService(userId, templates: templates).SetViewAsync(front.Id, MockupRules.ViewBack, null);

        result.IsSuccess.Should().BeTrue();
        MockupRules.ViewTemplateIds(front.PrintAreaConfig).Should().BeEmpty();
        back.IsActive.Should().BeFalse();
    }

    [TestMethod]
    public async Task SetViewAsync_FrontOrASideOfAnotherTemplateOrAnotherSellers_IsRefused()
    {
        var userId = Guid.NewGuid();
        var (front, back) = TeeWithABack(userId);
        var other = MakeTemplate(Guid.NewGuid(), "tshirt");
        var foreign = MakeTemplate(Guid.NewGuid(), "tshirt");
        other.UserId = userId;
        foreign.UserId = Guid.NewGuid();
        var templates = TemplateRepository(front, back, other, foreign);
        foreach (var item in new[] { front, back, other, foreign })
            SetupGetById(templates, item.Id, item);
        MockupTemplateService Service() => CreateService(userId, templates: templates);

        (await Service().SetViewAsync(other.Id, MockupRules.ViewFront, front.Id)).Error.Type.Should().Be(APCS.Common.Models.ErrorType.Validation);
        (await Service().SetViewAsync(other.Id, MockupRules.ViewBack, back.Id)).Error.Code.Should().Be("BatchMockups.ViewTaken");
        (await Service().SetViewAsync(other.Id, MockupRules.ViewBack, foreign.Id)).Error.Type.Should().Be(APCS.Common.Models.ErrorType.NotFound);
        MockupRules.ViewTemplateIds(other.PrintAreaConfig).Should().BeEmpty();
    }

    [TestMethod]
    public async Task DeleteAsync_TemplateWithOtherSides_RemovesThemToo()
    {
        var userId = Guid.NewGuid();
        var (front, back) = TeeWithABack(userId);
        var templates = TemplateRepository(front, back);
        SetupGetById(templates, front.Id, front);

        (await CreateService(userId, templates: templates).DeleteAsync(front.Id)).IsSuccess.Should().BeTrue();

        front.IsActive.Should().BeFalse();
        back.IsActive.Should().BeFalse();
    }

    [TestMethod]
    public async Task GenerateAllAsync_TemplateWithABackPhoto_MakesTheBackInTheSameColorsAsAnotherAngle()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var (front, back) = TeeWithABack(userId);
        var batches = MockBatches(new BatchJob
        {
            Id = batchJobId, UserId = userId, Name = "B", Status = "completed",
            Config = $"{{\"mockupTemplateIds\":[\"{front.Id:D}\"]}}"
        });
        var mockupImages = MockRepo<MockupImage>();
        var added = CaptureAdded(mockupImages);
        var (compositor, calls) = RecordingCompositor();

        var result = await CreateService(userId, templates: TemplateRepository(front, back), batches: batches, rows: MockRows(row),
                products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: mockupImages, compositor: compositor)
            .GenerateAllAsync(batchJobId);

        result.IsSuccess.Should().BeTrue();
        added.Should().HaveCount(2);
        added.Single(item => item.MockupTemplateId == front.Id).Role.Should().Be(MockupSources.DefaultRole);
        added.Single(item => item.MockupTemplateId == back.Id).Role.Should().Be("AlternativeAngle");
        // The back prints the same design.
        calls.Should().HaveCount(2).And.OnlyContain(placements => placements.Single().OverlayStorageKey == image.StorageKey);
    }

    [TestMethod]
    public async Task SaveOverrideAsync_MockupOfTheBackOfASelectedTemplate_CanBeChanged()
    {
        var userId = Guid.NewGuid();
        var batchJobId = Guid.NewGuid();
        var (row, product, image) = MakeProductRow(userId, batchJobId, "tshirt");
        var (front, back) = TeeWithABack(userId);
        var job = CompletedJob(batchJobId, userId, front.Id);
        var slot = MockupRules.SlotKey(image.Id, back.Id, null);

        var result = await CreateService(userId, templates: TemplateRepository(front, back), batches: MockBatches(job), rows: MockRows(row),
                products: MockProducts(product), designImages: MockDesignImages(image), mockupImages: MockRepo<MockupImage>(), compositor: StubCompositor())
            .SaveOverrideAsync(job.Id, new(slot, new(back.Id, null, null, new(5, 6, 50, 60))));

        result.IsSuccess.Should().BeTrue();
        job.Config.Should().Contain(slot);
    }

    private static (BatchJobProduct Row, Product Product, DesignImage Image) MakeProductRow(Guid userId, Guid batchJobId, string productType)
    {
        var productId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var row = new BatchJobProduct { Id = rowId, BatchJobId = batchJobId, ProductId = productId, SequenceOrder = 1, Status = "completed" };
        var product = new Product { Id = productId, UserId = userId, Name = $"P-{productType}", ProductType = productType, InputDescription = "d", ProcessingStatus = "completed" };
        var image = new DesignImage
        {
            Id = Guid.NewGuid(), ProductId = productId, AiPromptId = Guid.NewGuid(), BatchJobProductId = rowId,
            StorageKey = $"design-images/{productId:N}/0", ImageGeneratorModel = "m", StorageProvider = "cloudinary",
            ImageUrl = "https://cdn/design.png", ImageWidthPx = 1024, ImageHeightPx = 1024, FileFormat = "png",
            FileSizeMb = 1, ApprovalStatus = "pending", VariationIndex = 0, GenerationTimeSeconds = 1
        };
        return (row, product, image);
    }

    // ---- Shared templates, as an admin manages them ----

    [TestMethod]
    public async Task CreateAsync_System_SavesASharedTemplateWithoutAPlanCheck()
    {
        var templates = TemplateRepository();
        var added = CaptureAdded(templates);

        var seller = await CreateService(Guid.NewGuid(), templates: templates, entitlements: TestEntitlements.Free())
            .CreateAsync(new CreateMockupTemplateRequestDto("Shared Tee", "tshirt", 100, 100, 500, 500, SampleFile()));
        var admin = await CreateService(Guid.NewGuid(), templates: templates, entitlements: TestEntitlements.Free())
            .CreateAsync(new CreateMockupTemplateRequestDto("Shared Tee", "tshirt", 100, 100, 500, 500, SampleFile()), system: true);

        seller.IsFailure.Should().BeTrue();
        admin.IsSuccess.Should().BeTrue();
        added.Should().ContainSingle().Which.Should().Match<MockupTemplate>(template => template.UserId == null && template.IsSystemTemplate == true);
    }

    [TestMethod]
    public async Task UpdateAsync_SharedTemplate_ChangedByAnAdminButNotBySellers()
    {
        var id = Guid.NewGuid();
        var templates = TemplateRepository(RecolorableTemplate(id));
        SetupGetById(templates, id);
        var request = new UpdateMockupTemplateRequestDto("Renamed", "tshirt", 0, 0, 100, 100, null);

        var seller = await CreateService(Guid.NewGuid(), templates: templates).UpdateAsync(id, request);
        var admin = await CreateService(Guid.NewGuid(), templates: templates, entitlements: TestEntitlements.Free()).UpdateAsync(id, request, system: true);

        seller.Error.Type.Should().Be(APCS.Common.Models.ErrorType.Forbidden);
        admin.IsSuccess.Should().BeTrue();
        admin.Value.Name.Should().Be("Renamed");
    }

    [TestMethod]
    public async Task UpdateAsync_AdminCannotChangeASellersTemplate()
    {
        var id = Guid.NewGuid();
        var template = RecolorableTemplate(id);
        template.UserId = Guid.NewGuid();
        var templates = TemplateRepository(template);
        SetupGetById(templates, id);

        var result = await CreateService(Guid.NewGuid(), templates: templates)
            .UpdateAsync(id, new UpdateMockupTemplateRequestDto("Renamed", "tshirt", 0, 0, 100, 100, null), system: true);

        result.Error.Type.Should().Be(APCS.Common.Models.ErrorType.Forbidden);
    }

    [TestMethod]
    public async Task UpdateAsync_PrintifyTemplate_MovesTheDesignInsidePrintifysPrintAreaButKeepsItsPhoto()
    {
        var id = Guid.NewGuid();
        var template = PrintifyTemplate(id);
        var templates = TemplateRepository(template);
        SetupGetById(templates, id);
        var images = MockImages();
        MockupTemplateService Service() => CreateService(Guid.NewGuid(), templates: templates, images: images);

        var renamed = await Service().UpdateAsync(id, new UpdateMockupTemplateRequestDto("Bella Tee", "tshirt", 500, 500, 400, 400, null), system: true);
        var inside = await Service().UpdateAsync(id, new UpdateMockupTemplateRequestDto("Bella Tee", "tshirt", 550, 520, 200, 150, null), system: true);
        var config = template.PrintAreaConfig;
        var outside = await Service().UpdateAsync(id, new UpdateMockupTemplateRequestDto("Bella Tee", "tshirt", 450, 500, 400, 400, null), system: true);
        var photo = await Service().UpdateAsync(id, new UpdateMockupTemplateRequestDto("Bella Tee", "tshirt", 500, 500, 400, 400, SampleFile()), system: true);

        renamed.IsSuccess.Should().BeTrue();
        renamed.Value.Name.Should().Be("Bella Tee");
        inside.IsSuccess.Should().BeTrue();
        MockupRules.ParsePrintArea(config).Should().Be(new MockupPosition(550, 520, 200, 150));
        MockupRules.PrintifyFrameOf(config).Should().Be(new MockupPosition(500, 500, 400, 400));
        outside.Error.Type.Should().Be(APCS.Common.Models.ErrorType.Validation);
        outside.Error.Message.Should().Contain("Printify print area");
        photo.Error.Code.Should().Be("BatchMockups.PrintifyPhotoLocked");
        images.Verify(x => x.UploadImageWithMetadataAsync(It.IsAny<UploadFileDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task SetViewAsync_PrintifyTemplate_TakesNoUploadedSide()
    {
        var id = Guid.NewGuid();
        var sideId = Guid.NewGuid();
        var templates = TemplateRepository(PrintifyTemplate(id), MakeTemplate(sideId, "tshirt"));
        SetupGetById(templates, id);
        SetupGetById(templates, sideId);

        var result = await CreateService(Guid.NewGuid(), templates: templates).SetViewAsync(id, "back", sideId, system: true);

        result.Error.Code.Should().Be("BatchMockups.PrintifyPhotoLocked");
    }

    [TestMethod]
    public async Task CreateAsync_UploadedSideOfAPrintifyTemplate_IsRefused()
    {
        var id = Guid.NewGuid();
        var templates = TemplateRepository(PrintifyTemplate(id));
        SetupGetById(templates, id);
        var images = MockImages();

        var result = await CreateService(Guid.NewGuid(), templates: templates, images: images)
            .CreateAsync(new CreateMockupTemplateRequestDto("Back", "tshirt", 10, 10, 100, 100, SampleFile(), View: "back", MainTemplateId: id), system: true);

        result.Error.Code.Should().Be("BatchMockups.PrintifyPhotoLocked");
        images.Verify(x => x.UploadImageWithMetadataAsync(It.IsAny<UploadFileDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task DeleteAsync_System_TurnsASharedTemplateOff()
    {
        var id = Guid.NewGuid();
        var template = MakeTemplate(id, "tshirt");
        var templates = TemplateRepository(template);
        SetupGetById(templates, id, template);

        var seller = await CreateService(Guid.NewGuid(), templates: templates).DeleteAsync(id);
        var admin = await CreateService(Guid.NewGuid(), templates: templates).DeleteAsync(id, system: true);

        seller.IsFailure.Should().BeTrue();
        admin.IsSuccess.Should().BeTrue();
        template.IsActive.Should().BeFalse();
    }

    [TestMethod]
    public async Task ListSystemAsync_ListsOnlySharedTemplates()
    {
        var shared = Guid.NewGuid();
        var own = MakeTemplate(Guid.NewGuid(), "tshirt");
        own.UserId = Guid.NewGuid();

        var result = await CreateService(Guid.NewGuid(), templates: TemplateRepository(MakeTemplate(shared, "tshirt"), own)).ListSystemAsync();

        result.Value.Should().ContainSingle().Which.Id.Should().Be(shared);
    }

    private static MockupTemplate MakeTemplate(Guid id, string productType) => new()
    {
        Id = id, Name = $"Template-{id:N}", ProductType = productType, BaseImageUrl = "https://cdn/base.jpg",
        PrintAreaConfig = "{\"x\":0,\"y\":0,\"width\":100,\"height\":100}", OutputWidthPx = 2000, OutputHeightPx = 2000, IsActive = true
    };

    private static Mock<IMockupCompositor> StubCompositor()
    {
        var compositor = new Mock<IMockupCompositor>();
        compositor.Setup(x => x.BuildCompositeUrl(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MockupPosition>(), It.IsAny<MockupLayers?>()))
            .Returns("https://cdn/composed.jpg");
        return compositor;
    }

    private static MockupTemplateService CreateService(
        Guid? userId,
        Mock<IRepository<MockupTemplate>>? templates = null,
        Mock<IRepository<BatchJob>>? batches = null,
        Mock<IRepository<BatchJobProduct>>? rows = null,
        Mock<IRepository<Product>>? products = null,
        Mock<IRepository<DesignImage>>? designImages = null,
        Mock<IRepository<MockupImage>>? mockupImages = null,
        Mock<IPublicImageService>? images = null,
        Mock<IMockupCompositor>? compositor = null,
        Mock<IUnitOfWork>? unitOfWork = null,
        Mock<IMockupMapService>? mapService = null,
        Mock<IRepository<PrintifyColorMap>>? printifyColors = null,
        APCS.Application.Features.Entitlements.IPlanEntitlementService? entitlements = null)
    {
        var currentUser = new Mock<ICurrentUser>();
        currentUser.SetupGet(user => user.IsAuthenticated).Returns(userId.HasValue);
        currentUser.SetupGet(user => user.UserId).Returns(userId);

        return new MockupTemplateService(
            currentUser.Object,
            (templates ?? new Mock<IRepository<MockupTemplate>>()).Object,
            (batches ?? new Mock<IRepository<BatchJob>>()).Object,
            (rows ?? new Mock<IRepository<BatchJobProduct>>()).Object,
            (products ?? new Mock<IRepository<Product>>()).Object,
            (designImages ?? new Mock<IRepository<DesignImage>>()).Object,
            (mockupImages ?? new Mock<IRepository<MockupImage>>()).Object,
            (images ?? MockImages()).Object,
            (compositor ?? new Mock<IMockupCompositor>()).Object,
            (mapService ?? MockMapService()).Object,
            (unitOfWork ?? MockUnitOfWork()).Object,
            new ApplyMockupTemplatesValidator(),
            new CreateMockupTemplateValidator(),
            new UpdateMockupTemplateValidator(),
            new GenerateMockupImageValidator(),
            new SaveMockupOverrideValidator(),
            new SaveMockupOverridesValidator(),
            TimeProvider.System,
            NullLogger<MockupTemplateService>.Instance,
            entitlements ?? TestEntitlements.AllowAll(),
            printifyColors?.Object);
    }

    private static Mock<IRepository<MockupTemplate>> TemplateRepository(params MockupTemplate[] items)
    {
        var repository = new Mock<IRepository<MockupTemplate>>();
        repository.Setup(r => r.Query()).Returns(items.AsQueryable().BuildMock());
        repository.Setup(r => r.UpdateAsync(It.IsAny<MockupTemplate>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        return repository;
    }

    private static void SetupGetById(Mock<IRepository<MockupTemplate>> repository, Guid id, MockupTemplate? item = null)
    {
        var found = item ?? repository.Object.Query().SingleOrDefault(x => x.Id == id);
        repository.Setup(r => r.GetByIdAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(found);
    }

    private static Mock<IRepository<BatchJob>> MockBatches(params BatchJob[] items)
    {
        var repository = new Mock<IRepository<BatchJob>>();
        repository.Setup(r => r.Query()).Returns(items.AsQueryable().BuildMock());
        return repository;
    }

    private static Mock<IRepository<BatchJobProduct>> MockRows(params BatchJobProduct[] items)
    {
        var repository = new Mock<IRepository<BatchJobProduct>>();
        repository.Setup(r => r.Query()).Returns(items.AsQueryable().BuildMock());
        return repository;
    }

    private static Mock<IRepository<Product>> MockProducts(params Product[] items)
    {
        var repository = new Mock<IRepository<Product>>();
        repository.Setup(r => r.Query()).Returns(items.AsQueryable().BuildMock());
        return repository;
    }

    private static Mock<IRepository<DesignImage>> MockDesignImages(params DesignImage[] items)
    {
        var repository = new Mock<IRepository<DesignImage>>();
        repository.Setup(r => r.Query()).Returns(items.AsQueryable().BuildMock());
        return repository;
    }

    private static Mock<IRepository<TEntity>> MockRepo<TEntity>(params TEntity[] items) where TEntity : class
    {
        var repository = new Mock<IRepository<TEntity>>();
        repository.Setup(r => r.Query()).Returns(items.AsQueryable().BuildMock());
        return repository;
    }

    private static List<TEntity> CaptureAdded<TEntity>(Mock<IRepository<TEntity>> repository) where TEntity : class
    {
        var added = new List<TEntity>();
        repository.Setup(r => r.AddAsync(It.IsAny<TEntity>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Callback<TEntity, bool, CancellationToken>((entity, _, _) => added.Add(entity))
            .Returns(Task.CompletedTask);
        return added;
    }

    private static Mock<IPublicImageService> MockImages(PublicImageUploadResult? uploadResult = null)
    {
        var images = new Mock<IPublicImageService>();
        images.Setup(x => x.UploadImageWithMetadataAsync(It.IsAny<UploadFileDto>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(uploadResult ?? new PublicImageUploadResult("https://cdn/default.jpg", 2000, 2000));
        images.Setup(x => x.DeleteImageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        return images;
    }

    private static Mock<IUnitOfWork> MockUnitOfWork()
    {
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(0);
        return unitOfWork;
    }
}
