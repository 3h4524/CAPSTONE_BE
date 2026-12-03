using MockQueryable.Moq;
using System.Linq.Expressions;
using APCS.Application.UnitTests.TestSupport;
using System.Text.Json;
using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.Workflows;
using APCS.Application.Features.ListingContent;
using APCS.Application.Features.ListingContent.Common;
using APCS.Application.Features.ListingContent.Dtos;
using APCS.Application.Features.ListingStreams;
using APCS.Application.UnitTests.Features.ListingStreams;
using APCS.Application.Features.Shops;
using APCS.Application.Features.Shops.Common;
using APCS.Application.Features.Shops.Dtos.Response;
using APCS.Application.Features.Workflows.Validators;
using APCS.Common.Models;
using APCS.Domain.Entities;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace APCS.Application.UnitTests.Features.Workflows;

internal sealed class WorkflowTestData
{
    public static readonly Guid Owner = Guid.Parse("10000000-0000-0000-0000-000000000001");
    public static readonly DateTimeOffset Now = new(2026, 10, 5, 8, 0, 0, TimeSpan.Zero);
    public FakeTimeProvider Time { get; } = new(Now);
    public List<Workflow> WorkflowRows { get; } = [];
    public List<WorkflowRun> RunRows { get; } = [];
    public List<WorkflowRunGroup> RunGroupRows { get; } = [];
    public List<WorkflowNodeRun> NodeRows { get; } = [];
    public List<Product> ProductRows { get; } = [];
    public List<MockupImage> AssetRows { get; } = [];
    public List<PromoVideo> VideoRows { get; } = [];
    public List<PromoVideoScene> SceneRows { get; } = [];
    public List<WorkflowNodeAttempt> AttemptRows { get; } = [];
    public Mock<IRepository<WorkflowNodeAttempt>> Attempts { get; }
    public List<MediaJob> JobRows { get; } = [];
    public List<VideoTemplate> TemplateRows { get; } = [];
    public List<AiCharacterModel> CharacterModelRows { get; } = [];
    public List<ExportPackage> ExportRows { get; } = [];
    public List<ExportPackageItem> ItemRows { get; } = [];
    public Mock<IRepository<Workflow>> Workflows { get; }
    public Mock<IRepository<WorkflowRun>> Runs { get; }
    public Mock<IRepository<WorkflowNodeRun>> Nodes { get; }
    public Mock<IRepository<Product>> Products { get; }
    public Mock<IRepository<MockupImage>> Assets { get; }
    public Mock<IRepository<PromoVideo>> Videos { get; }
    public Mock<IRepository<PromoVideoScene>> Scenes { get; }
    public Mock<IRepository<MediaJob>> Jobs { get; }
    public Mock<IRepository<VideoTemplate>> Templates { get; }
    public Mock<IRepository<AiCharacterModel>> CharacterModels { get; }
    public Mock<IRepository<ExportPackage>> Exports { get; }
    public Mock<IRepository<ExportPackageItem>> Items { get; }
    public Mock<IWorkflowStateRepository> State { get; } = new();
    public Mock<IUnitOfWork> Unit { get; } = new();
    public Mock<IUnitOfWorkTransaction> Transaction { get; } = new();
    public Mock<IAiShotQuoteService> Quotes { get; } = new();
    public Mock<IListingContentService> ListingContent { get; } = new();
    public Mock<IMediaStorage> Storage { get; } = new();
    public Mock<ILocalExportStore> LocalExports { get; } = new();
    public Mock<IShopService> Shops { get; } = new();
    public Mock<IPrintifyService> Printify { get; } = new();
    public FakeListingStreamBuffer ListingStreams { get; } = new();
    public WorkflowCapabilityRegistry Capabilities { get; } = new();
    public WorkflowRuntime Runtime { get; }
    public WorkflowService WorkflowService { get; }
    public WorkflowRunService RunService { get; }
    public MediaJobService MediaService { get; }
    public MockupAssetService MockupService { get; }
    public VideoArtifactService ArtifactService { get; }

    /// <param name="clipPhase">When given, the runtime holds new AI render jobs in generating_clips while the API makes their scenes.</param>
    /// <param name="moderation">When given, the run service checks the seller's text of new video settings with it.</param>
    /// <param name="deferredRender">When given, Generate Video ends once the scenes are ready and the final video is rendered later, on demand.</param>
    public WorkflowTestData(AiClipPhaseSettings? clipPhase = null, APCS.Application.Abstractions.Moderation.IContentModerationService? moderation = null,
        DeferredRenderSettings? deferredRender = null, APCS.Application.Features.Entitlements.IPlanEntitlementService? runtimeEntitlements = null)
    {
        Workflows = Repository(WorkflowRows, x => x.Id);
        Runs = Repository(RunRows, x => x.Id);
        Runs.Setup(repository => repository.Query()).Returns(() => RunRows.AsQueryable().BuildMock());
        Nodes = Repository(NodeRows, x => x.Id);
        Nodes.Setup(repository => repository.Query()).Returns(() => NodeRows.AsQueryable().BuildMock());
        Products = Repository(ProductRows, x => x.Id);
        Assets = Repository(AssetRows, x => x.Id);
        Videos = Repository(VideoRows, x => x.Id);
        Scenes = Repository(SceneRows, x => x.Id);
        Jobs = Repository(JobRows, x => x.Id);
        Attempts = Repository(AttemptRows, x => x.Id);
        Attempts.Setup(repository => repository.Query()).Returns(() => AttemptRows.AsQueryable().BuildMock());
        Templates = Repository(TemplateRows, x => x.Id);
        CharacterModels = Repository(CharacterModelRows, x => x.Id);
        Exports = Repository(ExportRows, x => x.Id);
        Items = Repository(ItemRows, x => x.Id);
        State.Setup(x => x.LockWorkflowAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => WorkflowRows.SingleOrDefault(x => x.Id == id));
        State.Setup(x => x.LockRunAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => RunRows.SingleOrDefault(x => x.Id == id));
        State.Setup(x => x.LockJobAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => JobRows.SingleOrDefault(x => x.Id == id));
        State.Setup(x => x.LockMockupAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => AssetRows.SingleOrDefault(x => x.Id == id));
        // The single UPDATE of the repository, applied to the rows as the database would.
        State.Setup(x => x.RenewLeaseAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(),
                It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, Guid token, string stage, int progress, DateTime now, DateTime until, int threshold, CancellationToken _) =>
            {
                var job = JobRows.SingleOrDefault(x => x.Id == id);
                if (job is not { Status: "leased" } || job.LeaseToken != token || job.LeaseExpiresAt <= now ||
                    RunRows.SingleOrDefault(x => x.Id == job.WorkflowRunId) is not { } run || !MediaJobRunRules.Works(job.Kind, run.Status))
                    return null;
                var (previousStage, previousProgress) = (job.Stage, job.Progress);
                job.Progress = Math.Max(job.Progress, progress); job.Stage = stage; job.HeartbeatAt = now; job.LeaseExpiresAt = until;
                var write = previousStage != stage || job.Progress - previousProgress >= threshold;
                if (write && NodeRows.SingleOrDefault(x => x.Id == job.WorkflowNodeRunId) is { } node) { node.Progress = job.Progress; node.Stage = stage; }
                return new LeaseRenewal(run.Id, run.RunGroupId, stage, job.Progress, write, job.Kind == "export_zip" ? "export-zip" : "generate-video");
            });
        Unit.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Transaction.Object);
        Quotes.Setup(x => x.VerifyAsync(It.IsAny<WorkflowRun>(), It.IsAny<GenerateVideoConfig>(), It.IsAny<string?>(),
            It.IsAny<bool>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success());
        Quotes.Setup(x => x.VerifyBatchAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<PlannedVideo>>(), It.IsAny<string?>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success());
        EtsyIs(ShopConnectionStatuses.Connected);
        PrintifyIs(PrintifyStatuses.Connected);
        var current = new Mock<ICurrentUser>();
        current.SetupGet(x => x.UserId).Returns(Owner);
        Runtime = new(Nodes.Object, Products.Object, Assets.Object, Videos.Object, Scenes.Object, Templates.Object,
            Jobs.Object, Exports.Object, Items.Object, new(), ListingContent.Object, Time, Runs.Object,
            clipPhase: clipPhase is null ? null : Microsoft.Extensions.Options.Options.Create(clipPhase),
            deferredRender: deferredRender is null ? null : Microsoft.Extensions.Options.Options.Create(deferredRender),
            entitlements: runtimeEntitlements, runGroups: Repository(RunGroupRows, x => x.Id).Object);
        WorkflowService = new(current.Object, Workflows.Object, State.Object, Unit.Object, new(), Time);
        RunService = new(current.Object, Workflows.Object, Runs.Object, Nodes.Object, Products.Object, Videos.Object,
            Jobs.Object, State.Object, Unit.Object, new(Capabilities, new()), Runtime, new(), Capabilities, Quotes.Object, Time, TestEntitlements.AllowAll(),
            new(Shops.Object, Printify.Object), moderation: moderation,
            listingStreams: new(ListingStreams, current.Object, NullLogger<ListingStreamWriter>.Instance), attempts: Attempts.Object);
        MediaService = new(Jobs.Object, Nodes.Object, Assets.Object, Videos.Object, Scenes.Object, Exports.Object,
            Items.Object, State.Object, Unit.Object, Storage.Object, Runtime, Time, TestEntitlements.AllowAll(),
            localExports: LocalExports.Object);
        MockupService = new(current.Object, Products.Object, Assets.Object, State.Object, Unit.Object, Storage.Object, new(), new(), Time);
        ArtifactService = new(current.Object, Runs.Object, Videos.Object, Scenes.Object, Exports.Object, Nodes.Object, Jobs.Object, Storage.Object, Time, mockups: Assets.Object);
        foreach (var version in new[] { 1, 2 })
        foreach (var code in new[] { "product_showcase", "design_detail", "variant_showcase" })
            TemplateRows.Add(new() { Id = Guid.NewGuid(), Code = code, Name = code, Type = "product_showcase",
                Platform = "etsy", DurationSeconds = 12, AspectRatio = "9:16", Resolution = "1080x1920",
                EffectsConfig = version == 2
                    ? WorkflowJson.Write(new { description = "Template description", defaultTransition = "fade", defaultMotionPreset = "varied",
                        requirements = code switch { "design_detail" => new { minimumAssets = 1, requiresDetail = true, minimumVariants = 0 },
                            "variant_showcase" => new { minimumAssets = 2, requiresDetail = false, minimumVariants = 2 },
                            _ => new { minimumAssets = 1, requiresDetail = false, minimumVariants = 0 } } })
                    : "{}", IsSystemTemplate = true, IsActive = true, TemplateVersion = version });
    }

    public Product AddProduct(string type = "tshirt")
    {
        var product = new Product { Id = Guid.NewGuid(), UserId = Owner, BatchId = Guid.NewGuid(), ProductType = type };
        ProductRows.Add(product);
        return product;
    }

    public Workflow AddWorkflow(Product product, GenerateVideoConfig? config = null, string gateMode = "manual")
    {
        var workflow = new Workflow { Id = Guid.NewGuid(), UserId = Owner, Name = "Video workflow", Description = "",
            Revision = 4, SchemaVersion = 2, Definition = WorkflowJson.Write(Definition(product, config, gateMode)),
            CreatedAt = Now.UtcDateTime, UpdatedAt = Now.UtcDateTime };
        WorkflowRows.Add(workflow);
        return workflow;
    }

    /// <summary>Sets what the Shop page would show for the seller's Etsy connection.</summary>
    public void EtsyIs(string status) => Shops.Setup(x => x.GetMyShopAsync(It.IsAny<CancellationToken>()))
        .ReturnsAsync(Result.Success(new GetMyShopResponseDto(status, true, null, null, null, null)));

    /// <summary>Sets what the Shop page would show for the seller's Printify key.</summary>
    public void PrintifyIs(string status) => Printify.Setup(x => x.GetConnectionAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
        .ReturnsAsync(Result.Success(new PrintifyConnectionDto(status, null, null, null, null, null, 0)));

    /// <summary>A video workflow with Push to Printify off Mockup Approval and Publish to Etsy after Export ZIP.</summary>
    public Workflow AddPublishWorkflow(Product product)
    {
        var workflow = AddWorkflow(product);
        var definition = Definition(product);
        var printify = new WorkflowNode("publish-printify", "publish-printify", "Push to Printify", new(1400, 0), JsonSerializer.SerializeToElement(
            new { blueprintId = 6, printProviderId = 99, colors = new[] { "White" }, sizes = new[] { "M" }, targetProfit = 10 }));
        var etsy = new WorkflowNode("publish-etsy", "publish-etsy", "Publish to Etsy", new(1600, 0), JsonSerializer.SerializeToElement(
            new { listingType = "download", price = 4.99, taxonomyId = 2078 }));
        workflow.Definition = WorkflowJson.Write(definition with
        {
            Nodes = [.. definition.Nodes, printify, etsy],
            Edges = [.. definition.Edges, new("edge-printify", definition.Nodes.Single(x => x.Type == "approval-gate").Id, printify.Id),
                new("edge-etsy", definition.Nodes[^1].Id, etsy.Id)],
        });
        return workflow;
    }

    /// <summary>Product Input -> Apply mock-up -> Mockup Approval -> Push to Printify, without a video.</summary>
    public static WorkflowDefinition PublishWithoutVideoDefinition(Product product, string gateMode = "manual")
    {
        var video = Definition(product, gateMode: gateMode);
        var printify = new WorkflowNode("publish-printify", "publish-printify", "Push to Printify", new(600, 0),
            JsonSerializer.SerializeToElement(new { targetProfit = 10 }));
        WorkflowNode[] nodes = [.. video.Nodes.Where(x => WorkflowCapabilityRegistry.PublishPipeline.Contains(x.Type)), printify];
        return new(2, nodes, nodes.Skip(1).Select((node, i) => new WorkflowEdge("edge-" + i, nodes[i].Id, node.Id)).ToArray());
    }

    public Workflow AddPublishWithoutVideoWorkflow(Product product, string gateMode = "manual")
    {
        var workflow = AddWorkflow(product);
        workflow.Definition = WorkflowJson.Write(PublishWithoutVideoDefinition(product, gateMode));
        return workflow;
    }

    public WorkflowRun AddRun(Product product, string status = "running")
    {
        var workflow = AddWorkflow(product);
        var run = new WorkflowRun { Id = Guid.NewGuid(), WorkflowId = workflow.Id, ProductId = product.Id, Product = product, UserId = Owner,
            DefinitionSnapshot = workflow.Definition, WorkflowRevision = 4, Revision = 7, Status = status,
            IdempotencyKey = "existing", RequestHash = "existing", CreatedAt = Now.UtcDateTime, UpdatedAt = Now.UtcDateTime };
        RunRows.Add(run);
        foreach (var node in Definition(product).Nodes)
            NodeRows.Add(new() { Id = Guid.NewGuid(), WorkflowRunId = run.Id, NodeId = node.Id, NodeType = node.Type,
                Status = "pending", Attempt = 1, InputSnapshot = node.Config.GetRawText(), OutputSnapshot = "{}",
                CreatedAt = Now.UtcDateTime, UpdatedAt = Now.UtcDateTime });
        return run;
    }

    /// <summary>Adds a Listing Content step to a run that already has the video steps.</summary>
    public WorkflowNodeRun AddListingStep(WorkflowRun run, string status = "pending")
    {
        var step = new WorkflowNodeRun { Id = Guid.NewGuid(), WorkflowRunId = run.Id, NodeId = "listing", NodeType = "generate-listing",
            Status = status, Attempt = 1, InputSnapshot = "{}", OutputSnapshot = "{}", CreatedAt = Now.UtcDateTime, UpdatedAt = Now.UtcDateTime };
        NodeRows.Add(step);
        return step;
    }

    /// <summary>A run of Product Input -> Listing Content only.</summary>
    public WorkflowRun AddListingOnlyRun(Product product, string status = "running")
    {
        var config = JsonSerializer.SerializeToElement<object>(new ProductInputConfig(product.BatchId, product.Id), WorkflowJson.Options);
        var definition = new WorkflowDefinition(2,
            [new("input", "product-input", "Product input", new(0, 0), config), new("listing", "generate-listing", "Listing content", new(200, 0), JsonSerializer.SerializeToElement(new { }))],
            [new("edge", "input", "listing")]);
        var run = new WorkflowRun { Id = Guid.NewGuid(), WorkflowId = Guid.NewGuid(), ProductId = product.Id, UserId = Owner,
            DefinitionSnapshot = WorkflowJson.Write(definition), WorkflowRevision = 4, Revision = 7, Status = status,
            IdempotencyKey = "listing-only", RequestHash = "listing-only", CreatedAt = Now.UtcDateTime, UpdatedAt = Now.UtcDateTime };
        RunRows.Add(run);
        NodeRows.Add(new() { Id = Guid.NewGuid(), WorkflowRunId = run.Id, NodeId = "input", NodeType = "product-input", Status = "pending",
            Attempt = 1, InputSnapshot = "{}", OutputSnapshot = "{}", CreatedAt = Now.UtcDateTime, UpdatedAt = Now.UtcDateTime });
        AddListingStep(run);
        return run;
    }

    public void ListingSucceeds() => ListingContent
        .Setup(x => x.GetOrGenerateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>(), It.IsAny<IListingGenerationObserver?>()))
        .ReturnsAsync((Guid productId, CancellationToken _, IListingGenerationObserver? _) => Result.Success(
            new ListingContentResponseDto(productId, Guid.NewGuid(), "Vintage road trip tee", "A soft tee.", [], 1, "text-model", Now.UtcDateTime)));

    public void ListingFails(string message) => ListingContent
        .Setup(x => x.GetOrGenerateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>(), It.IsAny<IListingGenerationObserver?>()))
        .ReturnsAsync(Result.Failure<ListingContentResponseDto>(Error.Failure("ListingContent.ProviderBusy", message)));

    public MockupImage AddAsset(Product product, string role = "Hero")
    {
        var asset = Asset(product.Id, role);
        AssetRows.Add(asset);
        return asset;
    }

    public MediaJob AddJob(WorkflowRun run, string kind = "render")
    {
        var node = NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == (kind == "render" ? "generate-video" : "export-zip"));
        node.Status = "running";
        var job = new MediaJob { Id = Guid.NewGuid(), UserId = Owner, WorkflowRunId = run.Id, WorkflowNodeRunId = node.Id,
            Kind = kind, Status = "leased", LeaseToken = Guid.NewGuid(), LeaseExpiresAt = Now.AddMinutes(2).UtcDateTime,
            Attempt = 1, MaximumAttempts = 3, Payload = "{}", Progress = 40 };
        JobRows.Add(job);
        return job;
    }

    public static MockupImage Asset(Guid productId, string role = "Hero") => new() { Id = Guid.NewGuid(), ProductId = productId,
        Role = role, ArtworkGroupKey = "artwork-main", MetadataRevision = 3, ApprovedRevision = 3,
        ApprovalStatus = "approved", ContentHash = new string('a', 64), MockupWidthPx = 1080, MockupHeightPx = 1920,
        Regions = WorkflowJson.Write(new MockupRegions(new(.5, .5), new(.25, .2, .5, .6))),
        StorageKey = "private/mockup", StorageVersion = "1", SourceType = "uploaded" };

    public static WorkflowDefinition Definition(Product product, GenerateVideoConfig? config = null, string gateMode = "manual")
    {
        var nodes = WorkflowCapabilityRegistry.Pipeline.Select((type, i) => new WorkflowNode("node-" + i, type, type,
            new(i * 200, 0), JsonSerializer.SerializeToElement<object>(type switch
            {
                "product-input" => new ProductInputConfig(product.BatchId, product.Id),
                "apply-mockup" => new MockupConfig(),
                "generate-video" => config ?? new GenerateVideoConfig(),
                "approval-gate" => new ApprovalGateConfig(gateMode),
                _ => new { }
            }, WorkflowJson.Options))).ToArray();
        return new(2, nodes, nodes.Skip(1).Select((node, i) => new WorkflowEdge("edge-" + i, nodes[i].Id, node.Id)).ToArray());
    }

    public static string OutputKey(MediaJob job, string suffix) => $"workflow-media/{job.UserId}/{job.WorkflowRunId}/{job.Id}/{job.LeaseToken}/{suffix}";
    public static MediaQa Qa() => new("h264", "yuv420p", 1080, 1920, 30, 12, 1024 * 1024, false, true);

    internal static Mock<IRepository<T>> Repository<T>(List<T> rows, Func<T, Guid> idSelector) where T : class
    {
        var mock = new Mock<IRepository<T>>();
        mock.Setup(x => x.GetByIdAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((object id, CancellationToken _) => rows.SingleOrDefault(x => idSelector(x) == (Guid)id));
        mock.Setup(x => x.FindAsync(It.IsAny<Expression<Func<T, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<T, bool>> predicate, CancellationToken _) => (IReadOnlyList<T>)rows.Where(predicate.Compile()).ToArray());
        mock.Setup(x => x.AddAsync(It.IsAny<T>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Callback((T entity, bool _, CancellationToken _) => rows.Add(entity)).Returns(Task.CompletedTask);
        return mock;
    }
}
