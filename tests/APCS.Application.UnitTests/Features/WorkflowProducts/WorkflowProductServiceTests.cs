using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.ListingContent;
using APCS.Application.Features.ListingContent.Dtos;
using APCS.Application.Features.Shops;
using APCS.Application.Features.Shops.Dtos.Response;
using APCS.Application.Features.WorkflowProducts;
using APCS.Application.Features.WorkflowProducts.Dtos.Request;
using APCS.Application.Features.Workflows;
using APCS.Common.Models;
using APCS.Domain.Entities;
using FluentAssertions;
using MockQueryable.Moq;
using Moq;
using ListingContentEntity = APCS.Domain.Entities.ListingContent;

namespace APCS.Application.UnitTests.Features.WorkflowProducts;

[TestClass]
public sealed class WorkflowProductServiceTests
{
    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly DateTime Start = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly List<WorkflowRun> runRows = [];
    private readonly List<WorkflowNodeRun> nodeRows = [];
    private readonly List<MockupImage> mockupRows = [];
    private readonly List<DesignImage> designRows = [];
    private readonly List<ListingTitle> titleRows = [];
    private readonly List<PromoVideo> videoRows = [];
    private readonly List<BatchJobProduct> jobProductRows = [];
    private readonly Mock<IListingContentService> listings = new();
    private readonly Mock<IPrintifyService> printify = new();

    private readonly Batch batch = new() { Id = Guid.NewGuid(), UserId = Owner, Name = "Summer drop", InputMethod = "manual", Status = "completed" };
    private readonly Workflow workflow = new() { Id = Guid.NewGuid(), UserId = Owner, Name = "Tees to Etsy", Description = "", Definition = "{}" };
    private Product tee = null!;
    private Product mug = null!;
    private DesignImage first = null!;
    private DesignImage second = null!;

    [TestInitialize]
    public void Seed()
    {
        tee = Product("Road trip tee", "tshirt");
        mug = Product("Camping mug", "mug");
        listings.Setup(x => x.GetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<ListingContentResponseDto>(Error.NotFound("ListingContent.NotFound", "No listing.")));
        first = Design(tee, 1);
        second = Design(tee, 2);
        // The first design was run twice: only its newer run stands for it.
        Run(tee, first.Id.ToString(), "cancelled", Start);
        Run(tee, first.Id.ToString(), "completed", Start.AddHours(2));
        var onEtsy = Run(tee, second.Id.ToString(), "completed", Start.AddHours(1));
        nodeRows.Add(Node(onEtsy, WorkflowCapabilityRegistry.PrintifyStep, "succeeded",
            WorkflowJson.Write(new PublishNodeState("done", "p-1", EtsyListingId: "42", EtsyUrl: "https://www.etsy.com/listing/42"))));
        // A run of one product, from before runs were started per design.
        Run(mug, null, "failed", Start.AddHours(3));
        Mockup(first, "approved");
        Mockup(second, "pending");
        var listing = new ListingContentEntity { Id = Guid.NewGuid(), ProductId = tee.Id, AiModelUsed = "m", ModelVersion = "m", ApprovalStatus = "pending" };
        titleRows.Add(new() { Id = Guid.NewGuid(), ListingContent = listing, ListingContentId = listing.Id, AiGeneratedTitle = "AI", CurrentTitle = "Old", VersionNumber = 1 });
        titleRows.Add(new() { Id = Guid.NewGuid(), ListingContent = listing, ListingContentId = listing.Id, AiGeneratedTitle = "AI", CurrentTitle = "Edited title", VersionNumber = 2 });
    }

    [TestMethod]
    public async Task ListAsync_ShowsEachDesignOnce_FromItsNewestRun_NewestFirst()
    {
        var result = await Service().ListAsync(new());

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        result.Value.TotalCount.Should().Be(3);
        result.Value.Items.Select(item => (item.ProductName, item.DesignNumber, item.RunStatus)).Should().Equal(
            ("Camping mug", null, "failed"), ("Road trip tee", 1, "completed"), ("Road trip tee", 2, "completed"));
        var firstDesign = result.Value.Items[1];
        firstDesign.Should().BeEquivalentTo(new
        {
            BatchName = "Summer drop", WorkflowName = "Tees to Etsy", PreviewUrl = $"signed:{first.Id}", MockupCount = 1, ListingTitle = "Edited title",
        });
        result.Value.Items[2].Printify.Should().BeEquivalentTo(new { Status = "succeeded", PrintifyProductId = "p-1", EtsyUrl = "https://www.etsy.com/listing/42" });
    }

    [TestMethod]
    public async Task ListAsync_PublishedFilter_ListsOnlyProductsPrintifyFinished()
    {
        var result = await Service().ListAsync(new(Status: WorkflowProductStatuses.Published));

        result.Value.Items.Should().ContainSingle().Which.DesignNumber.Should().Be(2);
    }

    [TestMethod]
    public async Task ListAsync_SearchAndProductType_NarrowTheList()
    {
        var byName = await Service().ListAsync(new(Search: "MUG"));
        var byBatch = await Service().ListAsync(new(Search: "summer", ProductType: "tshirt"));

        byName.Value.Items.Should().ContainSingle().Which.ProductName.Should().Be("Camping mug");
        byBatch.Value.Items.Should().HaveCount(2).And.OnlyContain(item => item.ProductType == "tshirt");
    }

    [TestMethod]
    public async Task ListAsync_PagesThroughTheProducts()
    {
        var result = await Service().ListAsync(new(PageNumber: 2, PageSize: 2));

        result.Value.Should().BeEquivalentTo(new { TotalCount = 3, PageNumber = 2, PageSize = 2, TotalPages = 2 });
        result.Value.Items.Should().ContainSingle().Which.DesignNumber.Should().Be(2);
    }

    [TestMethod]
    public async Task ListAsync_DeletedProductsAndOtherSellersRuns_AreLeftOut()
    {
        mug.DeletedAt = Start;
        var stranger = Product("Not mine", "tshirt");
        stranger.UserId = Guid.NewGuid();
        Run(stranger, null, "completed", Start.AddHours(5)).UserId = stranger.UserId;

        var result = await Service().ListAsync(new());

        result.Value.Items.Select(item => item.ProductName).Should().OnlyContain(name => name == "Road trip tee");
    }

    [TestMethod]
    public async Task ListAsync_UnknownStatus_FailsValidation()
    {
        var result = await Service().ListAsync(new(Status: "shipped"));

        result.Error.Type.Should().Be(ErrorType.Validation);
    }

    [TestMethod]
    public async Task GetFiltersAsync_OffersTheBatchesWorkflowsAndTypesWithProducts()
    {
        var result = await Service().GetFiltersAsync();

        result.Value.Batches.Should().ContainSingle().Which.Should().BeEquivalentTo(new { batch.Id, Name = "Summer drop", Count = 3 });
        result.Value.Workflows.Should().ContainSingle().Which.Count.Should().Be(3);
        result.Value.ProductTypes.Should().Equal("mug", "tshirt");
    }

    [TestMethod]
    public async Task GetAsync_ShowsTheDesignsOwnMockupsAndTheSharedListing()
    {
        var run = runRows.Single(row => row.ArtworkGroupKey == first.Id.ToString() && row.Status == "completed");
        listings.Setup(x => x.GetAsync(tee.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new ListingContentResponseDto(tee.Id, Guid.NewGuid(), "Edited title", "Text", [], 2, "m", Start)));

        var result = await Service().GetAsync(run.Id);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        result.Value.Design!.Id.Should().Be(first.Id);
        result.Value.Mockups.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Url = $"signed:{first.Id}", ApprovalStatus = "approved", Revision = 1L, SourceType = "uploaded", DesignImageId = first.Id,
        });
        result.Value.Listing!.Title.Should().Be("Edited title");
        result.Value.DesignsSharingListing.Should().Be(1);
    }

    [TestMethod]
    public async Task GetAsync_AnotherSellersRun_IsNotFound()
    {
        var run = runRows[0];
        run.UserId = Guid.NewGuid();

        var result = await Service().GetAsync(run.Id);

        result.Error.Type.Should().Be(ErrorType.NotFound);
    }

    [TestMethod]
    public async Task PushListingAsync_SendsTheListingToThePrintifyProductTheRunMade()
    {
        var run = runRows.Single(row => row.ArtworkGroupKey == second.Id.ToString());
        printify.Setup(x => x.UpdateListingTextAsync(tee.Id, "p-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new PrintifyProductDto(tee.Id, "p-1", "Edited title", "published", "42", "https://www.etsy.com/listing/42", [], null, true, 0, [])));

        var result = await Service().PushListingAsync(run.Id);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        printify.Verify(x => x.UpdateListingTextAsync(tee.Id, "p-1", It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task PushListingAsync_RunNotOnPrintify_FailsWithoutAskingPrintify()
    {
        var run = runRows.Single(row => row.ProductId == mug.Id);

        var result = await Service().PushListingAsync(run.Id);

        result.Error.Type.Should().Be(ErrorType.Validation);
        printify.VerifyNoOtherCalls();
    }

    private Product Product(string name, string type) => new()
    {
        Id = Guid.NewGuid(), UserId = Owner, Name = name, ProductType = type, InputDescription = name, ProcessingStatus = "completed",
        BatchId = batch.Id, Batch = batch,
    };

    private DesignImage Design(Product product, int variation)
    {
        var design = new DesignImage
        {
            Id = Guid.NewGuid(), ProductId = product.Id, ImageGeneratorModel = "m", StorageProvider = "s", StorageKey = "k", ImageUrl = $"design-{variation}",
            FileFormat = "png", ApprovalStatus = "approved", VariationIndex = variation, CreatedAt = Start,
        };
        designRows.Add(design);
        return design;
    }

    private WorkflowRun Run(Product product, string? key, string status, DateTime createdAt)
    {
        var run = new WorkflowRun
        {
            Id = Guid.NewGuid(), WorkflowId = workflow.Id, Workflow = workflow, UserId = Owner, ProductId = product.Id, Product = product,
            ArtworkGroupKey = key, Status = status, DefinitionSnapshot = "{}", IdempotencyKey = Guid.NewGuid().ToString(), RequestHash = "h",
            CreatedAt = createdAt, UpdatedAt = createdAt,
        };
        runRows.Add(run);
        return run;
    }

    private static WorkflowNodeRun Node(WorkflowRun run, string type, string status, string output)
    {
        var node = new WorkflowNodeRun
        {
            Id = Guid.NewGuid(), WorkflowRunId = run.Id, WorkflowRun = run, NodeId = type, NodeType = type, Status = status,
            InputSnapshot = "{}", OutputSnapshot = output,
        };
        run.WorkflowNodeRuns.Add(node);
        return node;
    }

    private void Mockup(DesignImage design, string approval) => mockupRows.Add(new()
    {
        Id = Guid.NewGuid(), ProductId = design.ProductId, DesignImageId = design.Id, ArtworkGroupKey = design.Id.ToString(),
        StorageProvider = "cloudinary", StorageKey = design.Id.ToString(), SourceType = "uploaded", ContentHash = "hash", Role = "Hero",
        Regions = "{}", ApprovalStatus = approval, MetadataRevision = 1, ApprovedRevision = approval == "approved" ? 1 : null, CreatedAt = Start,
    });

    [TestMethod]
    public async Task GetAsync_RunOfTheWholeBatch_NamesTheProductsNewestJobForItsMockups()
    {
        var older = Job(Start.AddDays(-2));
        var newer = Job(Start.AddDays(-1));
        var gone = Job(Start);
        gone.DeletedAt = Start;
        foreach (var job in new[] { older, newer, gone })
            jobProductRows.Add(new() { Id = Guid.NewGuid(), BatchJob = job, BatchJobId = job.Id, ProductId = tee.Id, BatchId = batch.Id, Status = "completed" });
        var run = runRows.Single(row => row.ArtworkGroupKey == first.Id.ToString() && row.Status == "completed");

        var result = await Service().GetAsync(run.Id);

        result.Value.MockupJobId.Should().Be(newer.Id);
    }

    [TestMethod]
    public async Task GetAsync_ProductNoDesignJobMade_HasNoMockupJob()
    {
        var result = await Service().GetAsync(runRows.Single(row => row.ProductId == mug.Id).Id);

        result.Value.MockupJobId.Should().BeNull();
    }

    private BatchJob Job(DateTime created) => new()
    {
        Id = Guid.NewGuid(), UserId = Owner, BatchId = batch.Id, Name = "Designs", SourceFileType = "manual", Status = "completed", Config = "{}",
        Priority = "normal", JobType = "design_generation", CreatedAt = created,
    };

    private WorkflowProductService Service()
    {
        var user = new Mock<ICurrentUser>();
        user.SetupGet(x => x.IsAuthenticated).Returns(true);
        user.SetupGet(x => x.UserId).Returns(Owner);
        var storage = new Mock<IMediaStorage>();
        storage.Setup(x => x.SignRead(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<bool>()))
            .Returns((string key, string _, string? _, bool _) => $"signed:{key}");
        return new(user.Object, Rows(runRows).Object, Rows(nodeRows).Object, Rows(mockupRows).Object, Rows(designRows).Object,
            Rows(titleRows).Object, Rows(videoRows).Object, listings.Object, printify.Object, storage.Object,
            jobProducts: Rows(jobProductRows).Object);
    }

    private static Mock<IRepository<T>> Rows<T>(List<T> rows) where T : class
    {
        var repository = new Mock<IRepository<T>>();
        repository.Setup(x => x.Query()).Returns(() => rows.AsQueryable().BuildMock());
        return repository;
    }
}
