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
    public TestContext TestContext { get; set; } = null!;

    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly DateTime Start = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly List<WorkflowRun> runRows = [];
    private readonly List<WorkflowNodeRun> nodeRows = [];
    private readonly List<MockupImage> mockupRows = [];
    private readonly List<DesignImage> designRows = [];
    private readonly List<ListingTitle> titleRows = [];
    private readonly List<PromoVideo> videoRows = [];
    private readonly List<BatchJobProduct> jobProductRows = [];
    private readonly List<Workflow> workflowRows = [];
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
        var result = await Service().ListAsync(new(), cancellationToken: TestContext.CancellationToken);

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
        var result = await Service().ListAsync(new(Status: WorkflowProductStatuses.Published), cancellationToken: TestContext.CancellationToken);

        result.Value.Items.Should().ContainSingle().Which.DesignNumber.Should().Be(2);
    }

    [TestMethod]
    public async Task ListAsync_SearchAndProductType_NarrowTheList()
    {
        var byName = await Service().ListAsync(new(Search: "MUG"), cancellationToken: TestContext.CancellationToken);
        var byBatch = await Service().ListAsync(new(Search: "summer", ProductType: "tshirt"), cancellationToken: TestContext.CancellationToken);

        byName.Value.Items.Should().ContainSingle().Which.ProductName.Should().Be("Camping mug");
        byBatch.Value.Items.Should().HaveCount(2).And.OnlyContain(item => item.ProductType == "tshirt");
    }

    [TestMethod]
    public async Task ListAsync_PagesThroughTheProducts()
    {
        var result = await Service().ListAsync(new(PageNumber: 2, PageSize: 2), cancellationToken: TestContext.CancellationToken);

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

        var result = await Service().ListAsync(new(), cancellationToken: TestContext.CancellationToken);

        result.Value.Items.Select(item => item.ProductName).Should().OnlyContain(name => name == "Road trip tee");
    }

    [TestMethod]
    public async Task ListAsync_UnknownStatus_FailsValidation()
    {
        var result = await Service().ListAsync(new(Status: "shipped"), cancellationToken: TestContext.CancellationToken);

        result.Error.Type.Should().Be(ErrorType.Validation);
    }

    [TestMethod]
    public async Task GetFiltersAsync_OffersTheBatchesWorkflowsAndTypesWithProducts()
    {
        var result = await Service().GetFiltersAsync(cancellationToken: TestContext.CancellationToken);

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

        var result = await Service().GetAsync(run.Id, cancellationToken: TestContext.CancellationToken);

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

        var result = await Service().GetAsync(run.Id, cancellationToken: TestContext.CancellationToken);

        result.Error.Type.Should().Be(ErrorType.NotFound);
    }

    [TestMethod]
    public async Task PushListingAsync_SendsTheListingToThePrintifyProductTheRunMade()
    {
        var run = runRows.Single(row => row.ArtworkGroupKey == second.Id.ToString());
        printify.Setup(x => x.UpdateListingTextAsync(tee.Id, "p-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new PrintifyProductDto(tee.Id, "p-1", "Edited title", "published", "42", "https://www.etsy.com/listing/42", [], null, true, 0, [])));

        var result = await Service().PushListingAsync(run.Id, cancellationToken: TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        printify.Verify(x => x.UpdateListingTextAsync(tee.Id, "p-1", It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task PushListingAsync_RunNotOnPrintify_FailsWithoutAskingPrintify()
    {
        var run = runRows.Single(row => row.ProductId == mug.Id);

        var result = await Service().PushListingAsync(run.Id, cancellationToken: TestContext.CancellationToken);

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
            Id = Guid.NewGuid(), ProductId = product.Id, Product = product, ImageGeneratorModel = "m", StorageProvider = "s", StorageKey = "k", ImageUrl = $"design-{variation}",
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
            jobProductRows.Add(new() { Id = Guid.NewGuid(), BatchJob = job, BatchJobId = job.Id, ProductId = tee.Id, Product = tee, BatchId = batch.Id, Status = "completed" });
        var run = runRows.Single(row => row.ArtworkGroupKey == first.Id.ToString() && row.Status == "completed");

        var result = await Service().GetAsync(run.Id, cancellationToken: TestContext.CancellationToken);

        result.Value.MockupJobId.Should().Be(newer.Id);
    }

    [TestMethod]
    public async Task GetAsync_ProductNoDesignJobMade_HasNoMockupJob()
    {
        var result = await Service().GetAsync(runRows.Single(row => row.ProductId == mug.Id).Id, cancellationToken: TestContext.CancellationToken);

        result.Value.MockupJobId.Should().BeNull();
    }

    private BatchJob Job(DateTime created, string config = "{}") => new()
    {
        Id = Guid.NewGuid(), UserId = Owner, BatchId = batch.Id, Name = "Designs", SourceFileType = "manual", Status = "completed", Config = config,
        Priority = "normal", JobType = "design_generation", CreatedAt = created,
    };

    /// <summary>A cap a workflow's design job made and approved, then stopped before its run: plus a rejected design of it.</summary>
    private (Product Cap, DesignImage Approved, BatchJob Job) CapNeverRun()
    {
        workflowRows.Add(workflow);
        var cap = Product("Trucker hat", "cap");
        var approved = Design(cap, 1);
        approved.CreatedAt = Start.AddHours(5);
        Design(cap, 2).ApprovalStatus = "rejected";
        var job = Job(Start.AddHours(4), $"{{\"workflowId\":\"{workflow.Id}\",\"requireApproval\":true}}");
        jobProductRows.Add(new() { Id = Guid.NewGuid(), BatchJob = job, BatchJobId = job.Id, ProductId = cap.Id, Product = cap, BatchId = batch.Id, Status = "completed" });
        // The tee was run for both its designs, so its job adds nothing.
        jobProductRows.Add(new() { Id = Guid.NewGuid(), BatchJob = job, BatchJobId = job.Id, ProductId = tee.Id, Product = tee, BatchId = batch.Id, Status = "completed" });
        return (cap, approved, job);
    }

    private void Composite(DesignImage design, Guid templateId, string url, DateTime created) => mockupRows.Add(new()
    {
        Id = Guid.NewGuid(), ProductId = design.ProductId, DesignImageId = design.Id, ArtworkGroupKey = design.Id.ToString(), MockupTemplateId = templateId,
        StorageProvider = "cloudinary", StorageKey = "", MockupImageUrl = url, SourceType = "generated", Role = "Hero", Regions = "{}",
        ApprovalStatus = "pending", MetadataRevision = 1, CreatedAt = created,
    });

    [TestMethod]
    public async Task ListAsync_ShowsAnApprovedDesignOfAWorkflowJobNeverRun_AsNotStarted_WhereItWasMade()
    {
        var (cap, approved, job) = CapNeverRun();

        var result = await Service().ListAsync(new(), cancellationToken: TestContext.CancellationToken);

        result.Value.TotalCount.Should().Be(4);
        result.Value.Items[0].Should().BeEquivalentTo(new
        {
            RunId = (Guid?)null, ProductId = cap.Id, ProductType = "cap", WorkflowName = "Tees to Etsy", BatchJobId = (Guid?)job.Id,
            ArtworkGroupKey = approved.Id.ToString(), DesignNumber = 1, RunStatus = WorkflowProductStatuses.NotStarted, PreviewUrl = "design-1",
        });
    }

    [TestMethod]
    public async Task ListAsync_NotStartedFilter_ListsOnlyTheDesignsNeverRun_AndOtherStatusesNone()
    {
        CapNeverRun();

        var notStarted = await Service().ListAsync(new(Status: WorkflowProductStatuses.NotStarted), cancellationToken: TestContext.CancellationToken);
        var completed = await Service().ListAsync(new(Status: WorkflowProductStatuses.Completed), cancellationToken: TestContext.CancellationToken);
        var byType = await Service().ListAsync(new(ProductType: "CAP"), cancellationToken: TestContext.CancellationToken);

        notStarted.Value.Items.Should().ContainSingle().Which.ProductName.Should().Be("Trucker hat");
        completed.Value.Items.Should().NotContain(item => item.RunId == null);
        byType.Value.TotalCount.Should().Be(1);
    }

    [TestMethod]
    public async Task ListAsync_JobNotStartedFromAWorkflow_AddsNothing()
    {
        var cap = Product("Plain hat", "cap");
        Design(cap, 1);
        var job = Job(Start);
        jobProductRows.Add(new() { Id = Guid.NewGuid(), BatchJob = job, BatchJobId = job.Id, ProductId = cap.Id, Product = cap, BatchId = batch.Id, Status = "completed" });

        var result = await Service().ListAsync(new(), cancellationToken: TestContext.CancellationToken);

        result.Value.TotalCount.Should().Be(3);
    }

    [TestMethod]
    public async Task GetFiltersAsync_OffersTheTypesOfDesignsNeverRunToo()
    {
        CapNeverRun();

        var result = await Service().GetFiltersAsync(cancellationToken: TestContext.CancellationToken);

        result.Value.ProductTypes.Should().Equal("cap", "mug", "tshirt");
    }

    [TestMethod]
    public async Task GetNotStartedAsync_ShowsTheNewestCompositeOfEachTemplate_NotStoredYet()
    {
        var (_, approved, job) = CapNeverRun();
        var template = Guid.NewGuid();
        Composite(approved, template, "https://res.cloudinary.com/old.png", Start);
        Composite(approved, template, "https://res.cloudinary.com/new.png", Start.AddMinutes(5));

        var result = await Service().GetNotStartedAsync(approved.Id, cancellationToken: TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        result.Value.MockupJobId.Should().Be(job.Id);
        result.Value.Summary.RunStatus.Should().Be(WorkflowProductStatuses.NotStarted);
        result.Value.Mockups.Should().ContainSingle().Which.Url.Should().Be("https://res.cloudinary.com/new.png");
        result.Value.Steps.Should().BeEmpty();
    }

    [TestMethod]
    public async Task GetNotStartedAsync_DesignThatWasRunOrRejected_IsNotFound()
    {
        CapNeverRun();
        var rejected = designRows.Single(design => design.ApprovalStatus == "rejected");

        var ran = await Service().GetNotStartedAsync(first.Id, cancellationToken: TestContext.CancellationToken);
        var notApproved = await Service().GetNotStartedAsync(rejected.Id, cancellationToken: TestContext.CancellationToken);

        ran.Error.Type.Should().Be(ErrorType.NotFound);
        notApproved.Error.Type.Should().Be(ErrorType.NotFound);
    }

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
            jobProducts: Rows(jobProductRows).Object, workflows: Rows(workflowRows).Object);
    }

    private static Mock<IRepository<T>> Rows<T>(List<T> rows) where T : class
    {
        var repository = new Mock<IRepository<T>>();
        repository.Setup(x => x.Query()).Returns(() => rows.AsQueryable().BuildMock());
        return repository;
    }
}
