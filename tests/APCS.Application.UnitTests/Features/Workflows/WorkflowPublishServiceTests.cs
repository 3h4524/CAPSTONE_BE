using System.Text.Json;
using APCS.Application.Abstractions.BackgroundJobs;
using APCS.Application.Features.Shops;
using APCS.Application.Features.Shops.Common;
using APCS.Application.Features.Shops.Dtos.Request;
using APCS.Application.Features.Shops.Dtos.Response;
using APCS.Application.Features.Workflows;
using APCS.Common.Models;
using APCS.Domain.Entities;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using MockQueryable.Moq;
using Moq;

namespace APCS.Application.UnitTests.Features.Workflows;

[TestClass]
public sealed class WorkflowPublishServiceTests
{
    private readonly WorkflowTestData fixture = new();
    private readonly Mock<IWorkflowPublishQueue> queue = new();
    private readonly Mock<IPrintifyService> printify = new();
    private readonly Mock<IEtsyPublishingService> etsy = new();
    private readonly Mock<IInstagramPublishingService> instagram = new();
    private readonly Mock<IListingPace> pace = new();
    private readonly Mock<IPrintifyMockupMatcher> matcher = new();
    private readonly Mock<ISellerSecrets> secrets = new();
    private readonly Guid designId = Guid.NewGuid();
    private readonly Guid mockupId = Guid.NewGuid();
    private WorkflowRuntime runtime = null!;
    private WorkflowRun run = null!;
    private ListingPaceReservations? reservations;

    private static readonly object PrintifySettings = new { blueprintId = 6, blueprintTitle = "Softstyle Tee", printProviderId = 99, colors = new[] { "White" }, sizes = new[] { "S", "M" }, targetProfit = 10 };
    private static readonly object PrintifyOnlySettings = new { blueprintId = 6, printProviderId = 99,
        colors = new[] { "White" }, sizes = new[] { "S", "M" }, publishToEtsy = false };
    private static readonly object EtsySettings = new { listingType = "download", price = 4.99, taxonomyId = 2078, taxonomyPath = "Craft Supplies" };

    /// <summary>A video run whose package is exported, followed by the given publish steps (all pending).</summary>
    private WorkflowPublishService Create(params (string Type, object Config)[] steps)
    {
        var product = fixture.AddProduct();
        run = fixture.AddRun(product);
        foreach (var node in fixture.NodeRows) node.Status = "succeeded";
        var definition = WorkflowJson.Read<WorkflowDefinition>(run.DefinitionSnapshot);
        var publishNodes = steps.Select((step, i) => new WorkflowNode("publish-" + i, step.Type, step.Type, new(), JsonSerializer.SerializeToElement(step.Config))).ToArray();
        run.DefinitionSnapshot = WorkflowJson.Write(definition with { Nodes = definition.Nodes.Concat(publishNodes).ToArray() });
        foreach (var node in publishNodes)
            fixture.NodeRows.Add(new WorkflowNodeRun
            {
                Id = Guid.NewGuid(), WorkflowRunId = run.Id, NodeId = node.Id, NodeType = node.Type, Status = "pending", Attempt = 1,
                InputSnapshot = node.Config.GetRawText(), OutputSnapshot = "{}", CreatedAt = WorkflowTestData.Now.UtcDateTime, UpdatedAt = WorkflowTestData.Now.UtcDateTime,
            });
        foreach (var node in fixture.NodeRows) node.WorkflowRun = run;
        fixture.Nodes.Setup(x => x.Query()).Returns(() => fixture.NodeRows.AsQueryable().BuildMock());

        runtime = new WorkflowRuntime(fixture.Nodes.Object, fixture.Products.Object, fixture.Assets.Object, fixture.Videos.Object, fixture.Scenes.Object,
            fixture.Templates.Object, fixture.Jobs.Object, fixture.Exports.Object, fixture.Items.Object, new(), fixture.ListingContent.Object, fixture.Time, fixture.Runs.Object,
            publishQueue: queue.Object);

        printify.Setup(x => x.GetDraftAsync(run.ProductId, It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success(new PrintifyDraftResponseDto(
            run.ProductId, "Cat tee", new PrintifyConnectionDto("connected", 777, "APCSCo", "etsy", "key", null, 0), "Cat Tee", "A soft tee.", ["cat"], [],
            [new ShopDesignDto(designId, "https://cdn.test/d.png", 4500, 5400, "png", 3, true)],
            [new EtsyDraftMockupDto(mockupId, "https://cdn.test/m.png", 1080, 1080)],
            new PrintifyProductSettingsDto(null, null, null, null, [], [], 24.99m), [], true)));
        secrets.Setup(x => x.UnreadableAsync(run.UserId, It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>(), It.IsAny<bool>())).ReturnsAsync((string?)null);
        printify.Setup(x => x.GetCatalogAsync(6, 99, It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success(new PrintifyCatalogDto(6, 99,
            [new(101, "White / S", "White", "S"), new(102, "White / M", "White", "M"), new(103, "Black / S", "Black", "S")],
            ["White", "Black"], ["S", "M"], ["front"], 4.75m, 2.40m)));
        printify.Setup(x => x.CreateProductAsync(run.ProductId, It.IsAny<CreatePrintifyProductRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(Product("created")));
        printify.Setup(x => x.PublishAsync(run.ProductId, "p-1", It.IsAny<PublishPrintifyProductRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(Product("publishing")));
        printify.Setup(x => x.SyncAsync(run.ProductId, "p-1", It.IsAny<SyncPrintifyProductRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(Product("publishing")));

        return new WorkflowPublishService(fixture.Nodes.Object, fixture.Runs.Object, fixture.State.Object, fixture.Unit.Object, runtime,
            printify.Object, etsy.Object, instagram.Object, fixture.Time, NullLogger<WorkflowPublishService>.Instance, fixture.Attempts.Object, pace.Object, matcher.Object,
            reservations: reservations, secrets: secrets.Object);
    }

    private PrintifyProductDto Product(string state, string? listingId = null) => new(run.ProductId, "p-1", "Cat Tee", state, listingId,
        listingId is null ? null : $"https://www.etsy.com/listing/{listingId}",
        [new(101, "White / S", 10.10m, 24.99m, true, 3.28m, 11.61m), new(102, "White / M", 10.10m, 24.99m, true, 3.28m, 11.61m)],
        4.75m, false, listingId is null ? 0 : 1, []);

    private WorkflowNodeRun Step(string type) => fixture.NodeRows.Single(x => x.NodeType == type);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task ProcessAsync_FailedThenCancelledAndResumed_PreservesBothAttempts()
    {
        var ct = TestContext.CancellationToken;
        var service = Create(("publish-printify", PrintifySettings));
        printify.SetupSequence(x => x.CreateProductAsync(run.ProductId, It.IsAny<CreatePrintifyProductRequestDto>(), ct))
            .ReturnsAsync(Result.Failure<PrintifyProductDto>(Error.Failure("shop.printify_rejected", "Printify rejected the product.")))
            .ReturnsAsync(Result.Success(Product("created")));
        printify.Setup(x => x.SyncAsync(run.ProductId, "p-1", It.IsAny<SyncPrintifyProductRequestDto>(), ct))
            .ReturnsAsync(Result.Success(Product("published", "4455")));
        await runtime.AdvanceAsync(run, ct);
        var node = Step("publish-printify");
        await service.ProcessAsync(node.Id, ct);
        node.Status.Should().Be("failed");

        var cancelled = await fixture.RunService.ActionAsync(run.Id, new(run.Revision, "cancel"), ct);
        cancelled.IsSuccess.Should().BeTrue();
        var resumed = await fixture.RunService.ActionAsync(run.Id, new(run.Revision, "resume"), ct);
        resumed.IsSuccess.Should().BeTrue(resumed.IsFailure ? resumed.Error.Message : null);
        node.Attempt.Should().Be(2);

        (await service.ProcessAsync(node.Id, ct)).Should().BeNull();
        node.Status.Should().Be("succeeded");
        var history = fixture.AttemptRows.Where(row => row.WorkflowNodeRunId == node.Id).OrderBy(row => row.AttemptNumber).ToArray();
        history.Should().HaveCount(2);
        history[0].AttemptNumber.Should().Be(1);
        history[0].Status.Should().Be("failed");
        history[0].ErrorSummary.Should().Be("Printify rejected the product.");
        history[1].AttemptNumber.Should().Be(2);
        history[1].Status.Should().Be("succeeded");
        history[1].Trigger.Should().Be("manual_retry");
        history[1].ErrorCode.Should().BeNull();
        history[1].ErrorSummary.Should().BeNull();
        run.Status.Should().Be("completed");
        (await service.ProcessAsync(node.Id, ct)).Should().BeNull();
        fixture.AttemptRows.Should().HaveCount(2);
        printify.Verify(x => x.CreateProductAsync(run.ProductId, It.IsAny<CreatePrintifyProductRequestDto>(), ct), Times.Exactly(2));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ProcessAsync_ExistingAttempt_UpdatesItWithoutInserting(bool succeeds)
    {
        var ct = TestContext.CancellationToken;
        var service = Create(("publish-printify", PrintifySettings));
        await runtime.AdvanceAsync(run, ct);
        var node = Step("publish-printify");
        var requestedAt = fixture.Time.GetUtcNow().UtcDateTime.AddMinutes(-5);
        var existing = new WorkflowNodeAttempt { Id = Guid.NewGuid(), WorkflowNodeRunId = node.Id, AttemptNumber = 1,
            Status = "failed", Trigger = "initial", RequestedAt = requestedAt, StartedAt = requestedAt,
            FinishedAt = requestedAt.AddSeconds(20), FailureStage = "old-stage", ErrorCode = "OLD_ERROR", ErrorSummary = "Old failure" };
        var other = new WorkflowNodeAttempt { Id = Guid.NewGuid(), WorkflowNodeRunId = Guid.NewGuid(), AttemptNumber = 1,
            Status = "failed", Trigger = "initial", RequestedAt = requestedAt, ErrorCode = "OTHER_ERROR" };
        fixture.AttemptRows.AddRange([existing, other]);
        if (succeeds)
            printify.Setup(x => x.SyncAsync(run.ProductId, "p-1", It.IsAny<SyncPrintifyProductRequestDto>(), ct))
                .ReturnsAsync(Result.Success(Product("published", "4455")));
        else
            printify.Setup(x => x.CreateProductAsync(run.ProductId, It.IsAny<CreatePrintifyProductRequestDto>(), ct))
                .ReturnsAsync(Result.Failure<PrintifyProductDto>(Error.Failure("shop.printify_rejected", "Still rejected.")));

        (await service.ProcessAsync(node.Id, ct)).Should().BeNull();

        node.Status.Should().Be(succeeds ? "succeeded" : "failed");
        existing.Status.Should().Be(node.Status);
        existing.RequestedAt.Should().Be(requestedAt);
        existing.StartedAt.Should().Be(requestedAt);
        existing.FinishedAt.Should().Be(fixture.Time.GetUtcNow().UtcDateTime);
        existing.FailureStage.Should().Be(succeeds ? null : "queued");
        existing.ErrorCode.Should().Be(succeeds ? null : "PUBLISH_FAILED");
        existing.ErrorSummary.Should().Be(succeeds ? null : "Still rejected.");
        other.Status.Should().Be("failed");
        other.ErrorCode.Should().Be("OTHER_ERROR");
        fixture.AttemptRows.Should().HaveCount(2);
        fixture.Attempts.Verify(x => x.AddAsync(It.IsAny<WorkflowNodeAttempt>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.Transaction.Verify(x => x.CommitAsync(ct), Times.Once);
        (await service.ProcessAsync(node.Id, ct)).Should().BeNull();
        printify.Verify(x => x.CreateProductAsync(run.ProductId, It.IsAny<CreatePrintifyProductRequestDto>(), ct), Times.Once);
    }

    [TestMethod]
    public async Task ProcessAsync_LatePublishReplyAfterResume_DoesNotCompleteTheNewAttempt()
    {
        var ct = TestContext.CancellationToken;
        var service = Create(("publish-printify", PrintifyOnlySettings));
        await runtime.AdvanceAsync(run, ct);
        var node = Step("publish-printify");
        printify.Setup(x => x.CreateProductAsync(run.ProductId, It.IsAny<CreatePrintifyProductRequestDto>(), ct))
            .Returns(async () =>
            {
                var cancelled = await fixture.RunService.ActionAsync(run.Id, new(run.Revision, "cancel"), ct);
                cancelled.IsSuccess.Should().BeTrue();
                var resumed = await fixture.RunService.ActionAsync(run.Id, new(run.Revision, "resume"), ct);
                resumed.IsSuccess.Should().BeTrue();
                return Result.Success(Product("created"));
            });

        (await service.ProcessAsync(node.Id, ct)).Should().BeNull();

        node.Attempt.Should().Be(2);
        node.Status.Should().Be("running");
        WorkflowJson.Read<PublishNodeState>(node.OutputSnapshot).Stage.Should().Be("queued");
        fixture.AttemptRows.Should().BeEmpty();
        printify.Verify(x => x.PublishAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<PublishPrintifyProductRequestDto>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    // Push to Printify runs on its own beside the line, so Publish to Etsy does not wait for it.
    [TestMethod]
    public async Task AdvanceAsync_PackageExported_QueuesPrintifyAndEtsyEachOnItsOwn()
    {
        Create(("publish-printify", PrintifySettings), ("publish-etsy", EtsySettings));

        await runtime.AdvanceAsync(run, default);

        Step("publish-printify").Status.Should().Be("running");
        Step("publish-etsy").Status.Should().Be("running");
        run.Status.Should().Be("running");
        queue.Verify(x => x.Enqueue(Step("publish-printify").Id, null), Times.Once);
        queue.Verify(x => x.Enqueue(Step("publish-etsy").Id, null), Times.Once);
    }

    // Another server may advance the run and leave its publish step here, so the worker keeps looking while one is to come.
    [TestMethod]
    public async Task AnyAheadAsync_ARecentRunWithAPublishStepToStart_IsTrueUntilTheRunStopsOrGoesQuiet()
    {
        var service = Create(("publish-instagram", new { caption = "Hello" }));
        run.Status = "running";
        run.UpdatedAt = WorkflowTestData.Now.UtcDateTime;

        (await service.AnyAheadAsync(TimeSpan.FromHours(2), default)).Should().BeTrue();

        run.UpdatedAt = WorkflowTestData.Now.UtcDateTime.AddHours(-3);
        (await service.AnyAheadAsync(TimeSpan.FromHours(2), default)).Should().BeFalse("a run untouched for hours must not keep the database awake");

        run.UpdatedAt = WorkflowTestData.Now.UtcDateTime;
        run.Status = "cancelled";
        (await service.AnyAheadAsync(TimeSpan.FromHours(2), default)).Should().BeFalse();

        run.Status = "running";
        Step("publish-instagram").Status = "running";
        (await service.AnyAheadAsync(TimeSpan.FromHours(2), default)).Should().BeFalse("a running step is found by UnfinishedAsync");
    }

    // Servers sharing the database each look for unfinished steps; one that cannot read the seller's key leaves the step alone.
    [TestMethod]
    public async Task ProcessAsync_TheSellersKeyCannotBeReadHere_LeavesTheStepToTheServerThatStartedIt()
    {
        var service = Create(("publish-printify", PrintifySettings));
        secrets.Setup(x => x.UnreadableAsync(run.UserId, true, It.IsAny<bool>(), It.IsAny<CancellationToken>(), It.IsAny<bool>())).ReturnsAsync(SellerSecrets.PrintifyKey);
        await runtime.AdvanceAsync(run, default);
        fixture.Time.Advance(TimeSpan.FromMinutes(10));

        var wait = await service.ProcessAsync(Step("publish-printify").Id, default);

        wait.Should().BeNull();
        Step("publish-printify").Status.Should().Be("running");
        Step("publish-printify").ErrorMessage.Should().BeNull();
        printify.Verify(x => x.GetDraftAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        printify.Verify(x => x.CreateProductAsync(It.IsAny<Guid>(), It.IsAny<CreatePrintifyProductRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task ProcessAsync_NoServerCouldReadTheSellersKeyForLong_FailsTheStepSayingWhatToDo()
    {
        var service = Create(("publish-printify", PrintifySettings));
        secrets.Setup(x => x.UnreadableAsync(run.UserId, true, It.IsAny<bool>(), It.IsAny<CancellationToken>(), It.IsAny<bool>())).ReturnsAsync(SellerSecrets.PrintifyKey);
        await runtime.AdvanceAsync(run, default);
        fixture.Time.Advance(WorkflowPublishService.UnreadableKeysGrace + TimeSpan.FromMinutes(1));

        await service.ProcessAsync(Step("publish-printify").Id, default);

        Step("publish-printify").Status.Should().Be("failed");
        Step("publish-printify").ErrorMessage.Should().Be("Push to Printify: your Printify API key was saved on another server and cannot be read here. "
            + "Enter the key again on the API Keys page, then retry this step.");
        printify.Verify(x => x.CreateProductAsync(It.IsAny<Guid>(), It.IsAny<CreatePrintifyProductRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // Printify failing does not stop the video: only its step fails while the video part is still at work.
    [TestMethod]
    public async Task ProcessAsync_PrintifyFailsWhileTheVideoRenders_LeavesTheVideoGoing()
    {
        var service = Create(("publish-printify", PrintifySettings));
        printify.Setup(x => x.CreateProductAsync(run.ProductId, It.IsAny<CreatePrintifyProductRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<PrintifyProductDto>(Error.Failure("shop.printify_rejected", "Printify did not accept it.")));
        await runtime.AdvanceAsync(run, default);
        var generate = Step("generate-video");
        generate.Status = "running";

        await service.ProcessAsync(Step("publish-printify").Id, default);

        Step("publish-printify").Status.Should().Be("failed");
        generate.Status.Should().Be("running");
        run.Status.Should().Be("running");
    }

    // A video that failed does not stop Printify: it carries on and publishes the design and its mock-ups.
    [TestMethod]
    public async Task ProcessAsync_VideoFailed_PrintifyStillPublishes()
    {
        var service = Create(("publish-printify", PrintifySettings));
        await runtime.AdvanceAsync(run, default);
        Step("generate-video").Status = "failed";
        run.Status = "failed";

        var wait = await service.ProcessAsync(Step("publish-printify").Id, default);

        wait.Should().Be(WorkflowPublishService.PollEvery);
        printify.Verify(x => x.CreateProductAsync(run.ProductId, It.IsAny<CreatePrintifyProductRequestDto>(), It.IsAny<CancellationToken>()), Times.Once);
        run.Status.Should().Be("failed", "the video's failure is still the run's to retry");
    }

    [TestMethod]
    public async Task ProcessAsync_PrintifyWhileTheVideoWaitsForReview_IsStillWorkedOn()
    {
        var service = Create(("publish-printify", PrintifySettings));
        await runtime.AdvanceAsync(run, default);
        run.Status = "waiting_for_review";

        (await service.ProcessAsync(Step("publish-printify").Id, default)).Should().Be(WorkflowPublishService.PollEvery);
        run.Status.Should().Be("waiting_for_review");
    }

    [TestMethod]
    public async Task RetryAction_OnlyPrintifyFailed_RunsItAgainWithoutTouchingTheVideo()
    {
        Create(("publish-printify", PrintifySettings));
        var printifyStep = Step("publish-printify");
        printifyStep.Status = "failed"; printifyStep.ErrorMessage = "Printify was down.";
        var review = Step("review-video");
        review.Status = "waiting_for_review";
        run.Status = "waiting_for_review";

        var result = await fixture.RunService.ActionAsync(run.Id, new(run.Revision, "retry"), default);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        printifyStep.Status.Should().Be("running");
        printifyStep.Attempt.Should().Be(2);
        run.Status.Should().Be("waiting_for_review");
    }

    [TestMethod]
    public async Task ProcessAsync_Printify_PricesEachVariantForTheTargetProfit_AndWaitsForEtsy()
    {
        var service = Create(("publish-printify", PrintifySettings));
        await runtime.AdvanceAsync(run, default);

        var wait = await service.ProcessAsync(Step("publish-printify").Id, default);

        wait.Should().Be(WorkflowPublishService.PollEvery);
        printify.Verify(x => x.CreateProductAsync(run.ProductId, It.Is<CreatePrintifyProductRequestDto>(request =>
            request.DesignId == designId && request.VariantIds.SequenceEqual(new long[] { 101, 102 }) && request.PlacementMockupId == null), It.IsAny<CancellationToken>()), Times.Once);
        var expected = PrintifyPricing.PriceForProfit(10.10m, 4.75m, 10m);
        printify.Verify(x => x.PublishAsync(run.ProductId, "p-1", It.Is<PublishPrintifyProductRequestDto>(request =>
            request.Prices.All(price => price.Price == expected)), It.IsAny<CancellationToken>()), Times.Once);
        Step("publish-printify").Status.Should().Be("running");
        WorkflowJson.Read<PublishNodeState>(Step("publish-printify").OutputSnapshot).Stage.Should().Be("publishing");
    }

    [TestMethod]
    public async Task ProcessAsync_Printify_OnceOnEtsy_AddsTheMockupsAndCompletesTheRun()
    {
        var service = Create(("publish-printify", PrintifySettings));
        await runtime.AdvanceAsync(run, default);
        await service.ProcessAsync(Step("publish-printify").Id, default);
        printify.Setup(x => x.SyncAsync(run.ProductId, "p-1", It.IsAny<SyncPrintifyProductRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(Product("published", "4455")));

        var wait = await service.ProcessAsync(Step("publish-printify").Id, default);

        wait.Should().BeNull();
        printify.Verify(x => x.SyncAsync(run.ProductId, "p-1", It.Is<SyncPrintifyProductRequestDto>(media => media.MockupIds.Contains(mockupId)), It.IsAny<CancellationToken>()));
        Step("publish-printify").Status.Should().Be("succeeded");
        WorkflowJson.Read<PublishNodeState>(Step("publish-printify").OutputSnapshot).EtsyUrl.Should().Be("https://www.etsy.com/listing/4455");
        run.Status.Should().Be("completed");
    }

    [TestMethod]
    public async Task ProcessAsync_Printify_TooLongWithoutAListing_FailsTheStep()
    {
        var service = Create(("publish-printify", PrintifySettings));
        await runtime.AdvanceAsync(run, default);
        await service.ProcessAsync(Step("publish-printify").Id, default);
        fixture.Time.Advance(WorkflowPublishService.GiveUpAfter + TimeSpan.FromMinutes(1));

        (await service.ProcessAsync(Step("publish-printify").Id, default)).Should().BeNull();

        Step("publish-printify").Status.Should().Be("failed");
        run.Status.Should().Be("failed");
        run.ErrorMessage.Should().Contain("15 minutes");
    }

    [TestMethod]
    public async Task ProcessAsync_PrintifyRefuses_FailsTheRunWithItsReason()
    {
        var service = Create(("publish-printify", PrintifySettings));
        printify.Setup(x => x.CreateProductAsync(run.ProductId, It.IsAny<CreatePrintifyProductRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<PrintifyProductDto>(Error.Failure("shop.printify_rejected", "Printify did not accept it: Image has low quality")));
        await runtime.AdvanceAsync(run, default);

        await service.ProcessAsync(Step("publish-printify").Id, default);

        Step("publish-printify").Status.Should().Be("failed");
        run.ErrorMessage.Should().Contain("Image has low quality");
    }

    [TestMethod]
    public async Task ProcessAsync_TheShopReachedItsListingPace_WaitsWithoutSendingAnything()
    {
        var service = Create(("publish-printify", PrintifySettings));
        var retryAt = WorkflowTestData.Now.UtcDateTime.AddMinutes(40);
        pace.Setup(x => x.CheckAsync(run.UserId, It.IsAny<CancellationToken>())).ReturnsAsync(new ListingPaceDecision(false, retryAt, "pace"));
        await runtime.AdvanceAsync(run, default);

        var wait = await service.ProcessAsync(Step("publish-printify").Id, default);

        wait.Should().Be(TimeSpan.FromMinutes(40));
        Step("publish-printify").Status.Should().Be("running");
        Step("publish-printify").Stage.Should().Contain("listing pace");
        printify.Verify(x => x.CreateProductAsync(It.IsAny<Guid>(), It.IsAny<CreatePrintifyProductRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task ProcessAsync_AnotherListingOfTheSellerOnItsWay_CountsItAndFreesItsOwnPlaceOnceSent()
    {
        reservations = new ListingPaceReservations();
        var service = Create(("publish-printify", PrintifySettings));
        var (_, other) = await reservations.ReserveAsync(run.UserId, _ => Task.FromResult(ListingPaceDecision.Go), default);
        pace.Setup(x => x.CheckAsync(run.UserId, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(ListingPaceDecision.Go);
        await runtime.AdvanceAsync(run, default);

        await service.ProcessAsync(Step("publish-printify").Id, default);

        pace.Verify(x => x.CheckAsync(run.UserId, 1, It.IsAny<CancellationToken>()), Times.Once);
        printify.Verify(x => x.PublishAsync(run.ProductId, "p-1", It.IsAny<PublishPrintifyProductRequestDto>(), It.IsAny<CancellationToken>()), Times.Once);
        reservations.Going(run.UserId).Should().Be(1, "only the other listing is still on its way");
        other!.Dispose();
    }

    [TestMethod]
    public async Task ProcessAsync_KeptBackByListingsOnTheirWay_WaitsWithoutSendingAnything()
    {
        reservations = new ListingPaceReservations();
        var service = Create(("publish-printify", PrintifySettings));
        var retryAt = WorkflowTestData.Now.UtcDateTime.AddMinutes(1);
        pace.Setup(x => x.CheckAsync(run.UserId, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ListingPaceDecision(false, retryAt, "pace"));
        await runtime.AdvanceAsync(run, default);

        var wait = await service.ProcessAsync(Step("publish-printify").Id, default);

        wait.Should().Be(TimeSpan.FromMinutes(1));
        Step("publish-printify").Stage.Should().Contain("listing pace");
        printify.Verify(x => x.CreateProductAsync(It.IsAny<Guid>(), It.IsAny<CreatePrintifyProductRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
        reservations.Going(run.UserId).Should().Be(0);
    }

    [TestMethod]
    public async Task ProcessAsync_AnotherStepOfTheSameProduct_WaitsUntilTheFirstMadeIt()
    {
        var service = Create(("publish-printify", PrintifySettings));
        pace.Setup(x => x.CheckAsync(run.UserId, It.IsAny<CancellationToken>())).ReturnsAsync(ListingPaceDecision.Go);
        await runtime.AdvanceAsync(run, default);
        var making = new TaskCompletionSource();
        var made = new TaskCompletionSource<Result<PrintifyProductDto>>();
        printify.Setup(x => x.CreateProductAsync(run.ProductId, It.IsAny<CreatePrintifyProductRequestDto>(), It.IsAny<CancellationToken>()))
            .Returns(() => { making.TrySetResult(); return made.Task; });

        var first = service.ProcessAsync(Step("publish-printify").Id, default);
        await making.Task;
        var second = service.ProcessAsync(Step("publish-printify").Id, default);
        second.IsCompleted.Should().BeFalse("the product is still being made");
        made.SetResult(Result.Success(Product("created")));
        await Task.WhenAll(first, second);

        printify.Verify(x => x.CreateProductAsync(It.IsAny<Guid>(), It.IsAny<CreatePrintifyProductRequestDto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task ProcessAsync_PrintifyOnly_DoesNotWaitForTheShopsListingPace()
    {
        var service = Create(("publish-printify", new { blueprintId = 6, blueprintTitle = "Softstyle Tee", printProviderId = 99,
            colors = new[] { "White" }, sizes = new[] { "S", "M" }, targetProfit = 10, publishToEtsy = false }));
        pace.Setup(x => x.CheckAsync(run.UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListingPaceDecision(false, WorkflowTestData.Now.UtcDateTime.AddMinutes(40), "pace"));
        await runtime.AdvanceAsync(run, default);

        await service.ProcessAsync(Step("publish-printify").Id, default);

        Step("publish-printify").Stage.Should().NotContain("listing pace");
        pace.Verify(x => x.CheckAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        printify.Verify(x => x.CreateProductAsync(It.IsAny<Guid>(), It.IsAny<CreatePrintifyProductRequestDto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task ProcessAsync_StoppedWhilePrintifyMadeTheProduct_RecordsTheProductMade()
    {
        var service = Create(("publish-printify", new { blueprintId = 6, blueprintTitle = "Softstyle Tee", printProviderId = 99,
            colors = new[] { "White" }, sizes = new[] { "S", "M" }, targetProfit = 10, publishToEtsy = false }));
        await runtime.AdvanceAsync(run, default);
        // The seller presses Stop while Printify is making the product.
        printify.Setup(x => x.CreateProductAsync(run.ProductId, It.IsAny<CreatePrintifyProductRequestDto>(), It.IsAny<CancellationToken>()))
            .Callback(() => { run.Status = "cancelled"; Step("publish-printify").Status = "cancelled"; })
            .ReturnsAsync(Result.Success(Product("created")));

        await service.ProcessAsync(Step("publish-printify").Id, default);

        Step("publish-printify").Status.Should().Be("succeeded");
        run.Status.Should().Be("cancelled");
    }

    private void DraftWithoutListing(string description = "A soft tee.") =>
        printify.Setup(x => x.GetDraftAsync(run.ProductId, It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success(new PrintifyDraftResponseDto(
            run.ProductId, "Cat tee", new PrintifyConnectionDto("connected", 777, "APCSCo", "etsy", "key", null, 0), "Cat tee", description, [], [],
            [new ShopDesignDto(designId, "https://cdn.test/d.png", 4500, 5400, "png", 3, true)],
            [new EtsyDraftMockupDto(mockupId, "https://cdn.test/m.png", 1080, 1080)],
            new PrintifyProductSettingsDto(null, null, null, null, [], [], 24.99m), [], true, HasListingContent: false)));

    [TestMethod]
    public async Task ProcessAsync_NoListingContent_StopsOnPrintifyAndSaysWhy()
    {
        var service = Create(("publish-printify", PrintifySettings));
        DraftWithoutListing();
        await runtime.AdvanceAsync(run, default);

        (await service.ProcessAsync(Step("publish-printify").Id, default)).Should().BeNull();

        printify.Verify(x => x.CreateProductAsync(run.ProductId, It.Is<CreatePrintifyProductRequestDto>(request => request.KeepExistingText), It.IsAny<CancellationToken>()), Times.Once);
        printify.Verify(x => x.PublishAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<PublishPrintifyProductRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
        Step("publish-printify").Status.Should().Be("succeeded");
        PublishNodeState.WarningsIn(Step("publish-printify").OutputSnapshot).Should().Contain(WorkflowPublishService.NoListingWarning);
    }

    [TestMethod]
    public async Task ProcessAsync_NoListingAndNoDescription_SendsTheProductNameAsTheDescription()
    {
        var service = Create(("publish-printify", PrintifySettings));
        DraftWithoutListing(description: "");
        await runtime.AdvanceAsync(run, default);

        await service.ProcessAsync(Step("publish-printify").Id, default);

        printify.Verify(x => x.CreateProductAsync(run.ProductId, It.Is<CreatePrintifyProductRequestDto>(request => request.Description == "Cat tee"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task ProcessAsync_TheRunsListingFailed_DoesNotPublishAnOlderListing()
    {
        var service = Create(("publish-printify", PrintifySettings));
        fixture.NodeRows.Add(new WorkflowNodeRun
        {
            Id = Guid.NewGuid(), WorkflowRunId = run.Id, WorkflowRun = run, NodeId = "listing", NodeType = "generate-listing", Status = "failed", Attempt = 1,
            InputSnapshot = "{}", OutputSnapshot = "{}", CreatedAt = WorkflowTestData.Now.UtcDateTime, UpdatedAt = WorkflowTestData.Now.UtcDateTime,
        });
        await runtime.AdvanceAsync(run, default);

        await service.ProcessAsync(Step("publish-printify").Id, default);

        printify.Verify(x => x.PublishAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<PublishPrintifyProductRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
        Step("publish-printify").Status.Should().Be("succeeded");
    }

    [TestMethod]
    public async Task ProcessAsync_NoListingContent_DoesNotWaitForTheShopsListingPace()
    {
        var service = Create(("publish-printify", PrintifySettings));
        DraftWithoutListing();
        pace.Setup(x => x.CheckAsync(run.UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListingPaceDecision(false, WorkflowTestData.Now.UtcDateTime.AddMinutes(40), "pace"));
        await runtime.AdvanceAsync(run, default);

        await service.ProcessAsync(Step("publish-printify").Id, default);

        Step("publish-printify").Status.Should().Be("succeeded");
        printify.Verify(x => x.CreateProductAsync(run.ProductId, It.IsAny<CreatePrintifyProductRequestDto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    private void EtsyDraftWith(params EtsyDraftMockupDto[] mockups) =>
        etsy.Setup(x => x.GetDraftAsync(run.ProductId, It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success(new EtsyDraftResponseDto(
            run.ProductId, "Cat tee", ShopConnectionStatuses.Connected, "APCSCo", "USD", "Cat Tee", "A tee.", ["cat"], [], mockups, null,
            new EtsyListingSettingsDto(null, 999, null, null, "physical", "i_did", "made_to_order", null, null, []), [], [], [], [], [])));

    private static readonly object PhysicalSettings = new
    {
        listingType = "physical", price = 24.99, taxonomyId = 482, taxonomyPath = "T-shirts", shippingProfileId = 55, madeBy = "partner", productionPartnerIds = new[] { 7L },
    };

    [TestMethod]
    public async Task ProcessAsync_EtsyPhysical_OpensOnAPhotoNotMadeWithAi_AndNamesThePartner()
    {
        var service = Create(("publish-etsy", PhysicalSettings));
        var real = Guid.NewGuid();
        EtsyDraftWith(new EtsyDraftMockupDto(mockupId, "https://cdn.test/ai.png", 1080, 1080, AiMade: true), new EtsyDraftMockupDto(real, "https://cdn.test/m.png", 1080, 1080));
        etsy.Setup(x => x.PublishDraftAsync(run.ProductId, It.IsAny<PublishEtsyDraftRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new PublishEtsyDraftResponseDto("987", "https://www.etsy.com/your/shops/me/listing-editor/edit/987", 2, false, false, [], 0)));
        await runtime.AdvanceAsync(run, default);

        await service.ProcessAsync(Step("publish-etsy").Id, default);

        etsy.Verify(x => x.PublishDraftAsync(run.ProductId, It.Is<PublishEtsyDraftRequestDto>(request =>
            request.MockupIds.SequenceEqual(new[] { real, mockupId }) && request.ProductionPartnerIds.SequenceEqual(new long[] { 7 })),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task ProcessAsync_EtsyPhysicalWithOnlyAiPhotos_FailsTheStep()
    {
        var service = Create(("publish-etsy", PhysicalSettings));
        EtsyDraftWith(new EtsyDraftMockupDto(mockupId, "https://cdn.test/ai.png", 1080, 1080, AiMade: true));
        await runtime.AdvanceAsync(run, default);

        await service.ProcessAsync(Step("publish-etsy").Id, default);

        Step("publish-etsy").Status.Should().Be("failed");
        Step("publish-etsy").ErrorMessage.Should().Contain("made with AI");
        etsy.Verify(x => x.PublishDraftAsync(It.IsAny<Guid>(), It.IsAny<PublishEtsyDraftRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public void EtsyPublishConfig_APhysicalItem_MustSayWhoMakesIt_AndNameThePartner()
    {
        var physical = new EtsyPublishConfig("physical", 24.99m, 999, 2078, null, "i_did", "made_to_order", 55, true);

        physical.Problem().Should().Contain("who makes this item");
        (physical with { MadeBy = "partner" }).Problem().Should().Contain("production partner");
        (physical with { MadeBy = "partner", ProductionPartnerIds = [7] }).Problem().Should().BeNull();
        (physical with { MadeBy = "partner", ProductionPartnerIds = [7] }).Partners.Should().Equal(7);
        (physical with { MadeBy = "me", ProductionPartnerIds = [7] }).Partners.Should().BeEmpty();
        // A download is made by no one.
        (physical with { ListingType = "download", ShippingProfileId = null }).Problem().Should().BeNull();
    }

    [TestMethod]
    public async Task ProcessAsync_EtsyDigital_SendsTheDesignFiles_AndCompletesTheRun()
    {
        var service = Create(("publish-etsy", EtsySettings));
        etsy.Setup(x => x.GetDraftAsync(run.ProductId, It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success(new EtsyDraftResponseDto(
            run.ProductId, "Cat tee", ShopConnectionStatuses.Connected, "APCSCo", "USD", "Cat PNG", "A file.", ["cat"], [],
            [new EtsyDraftMockupDto(mockupId, "https://cdn.test/m.png", 1080, 1080)], null,
            new EtsyListingSettingsDto(null, 999, null, null, "download", "i_did", "made_to_order", null, null, []), [], [], [], [],
            [new ShopDesignDto(designId, "https://cdn.test/d.png", 4500, 5400, "png", 3, true)])));
        etsy.Setup(x => x.PublishDraftAsync(run.ProductId, It.IsAny<PublishEtsyDraftRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new PublishEtsyDraftResponseDto("987", "https://www.etsy.com/your/shops/me/listing-editor/edit/987", 1, false, false, [], 1)));
        await runtime.AdvanceAsync(run, default);

        (await service.ProcessAsync(Step("publish-etsy").Id, default)).Should().BeNull();

        etsy.Verify(x => x.PublishDraftAsync(run.ProductId, It.Is<PublishEtsyDraftRequestDto>(request =>
            request.Type == "download" && request.Price == 4.99m && request.DesignIds!.Single() == designId && request.ShippingProfileId == null),
            It.IsAny<CancellationToken>()), Times.Once);
        Step("publish-etsy").Status.Should().Be("succeeded");
        run.Status.Should().Be("completed");
    }

    private EtsyDraftResponseDto InstagramDraft(int mockups, string? videoUrl) => new(
        run?.ProductId ?? Guid.Empty, "Cat tee", ShopConnectionStatuses.Connected, "APCSCo", "USD", "Cat Tee", "A tee.", ["cat"], [],
        Enumerable.Range(1, mockups).Select(i => new EtsyDraftMockupDto(Guid.NewGuid(), $"https://cdn.test/m{i}.png", 1080, 1080)).ToArray(),
        videoUrl is null ? null : new EtsyDraftVideoDto(Guid.NewGuid(), 15, null, videoUrl),
        new EtsyListingSettingsDto(null, 999, null, null, "physical", "i_did", "made_to_order", null, null, []), [], [], [], [], []);

    [TestMethod]
    public void InstagramMediaOf_PutsEveryMockupThenTheVideoLast()
    {
        var (media, warnings) = WorkflowPublishService.InstagramMediaOf(InstagramDraft(3, "https://cdn.test/v.mp4"), includeVideo: true);

        media.Select(item => item.Url).Should().Equal("https://cdn.test/m1.png", "https://cdn.test/m2.png", "https://cdn.test/m3.png", "https://cdn.test/v.mp4");
        media.Select(item => item.IsVideo).Should().Equal(false, false, false, true);
        warnings.Should().BeEmpty();
    }

    [TestMethod]
    public void InstagramMediaOf_WithoutTheVideo_SendsOnlyTheMockups()
    {
        var (media, _) = WorkflowPublishService.InstagramMediaOf(InstagramDraft(2, "https://cdn.test/v.mp4"), includeVideo: false);

        media.Should().HaveCount(2).And.OnlyContain(item => !item.IsVideo);
    }

    [TestMethod]
    public void InstagramMediaOf_MoreThanAPostHolds_KeepsTenItemsAndSaysSo()
    {
        var (media, warnings) = WorkflowPublishService.InstagramMediaOf(InstagramDraft(12, "https://cdn.test/v.mp4"), includeVideo: true);

        media.Should().HaveCount(10);
        media[^1].IsVideo.Should().BeTrue();
        warnings.Should().ContainSingle().Which.Should().Contain("3 of the 12");
    }

    [TestMethod]
    public async Task ProcessAsync_Instagram_PublishesAllMockupsAndTheVideoInOnePost()
    {
        var service = Create(("publish-instagram", new { caption = "Hello", includeVideo = true }));
        etsy.Setup(x => x.GetDraftAsync(run.ProductId, It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success(InstagramDraft(2, "https://cdn.test/v.mp4")));
        instagram.Setup(x => x.PublishAsync(run.UserId, It.IsAny<IReadOnlyList<InstagramMedia>>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new InstagramPublishResponse("ig-1", "https://instagram.com/p/ig-1")));
        await runtime.AdvanceAsync(run, default);

        await service.ProcessAsync(Step("publish-instagram").Id, default);

        instagram.Verify(x => x.PublishAsync(run.UserId, It.Is<IReadOnlyList<InstagramMedia>>(media => media.Count == 3 && media[2].IsVideo),
            "Hello", It.IsAny<CancellationToken>()), Times.Once);
        Step("publish-instagram").Status.Should().Be("succeeded");
    }

    [TestMethod]
    public async Task ProcessAsync_Instagram_DoesNotWaitForTheShopsListingPace()
    {
        var service = Create(("publish-instagram", new { caption = "Hello", includeVideo = false }));
        pace.Setup(x => x.CheckAsync(run.UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListingPaceDecision(false, WorkflowTestData.Now.UtcDateTime.AddMinutes(40), "pace"));
        etsy.Setup(x => x.GetDraftAsync(run.ProductId, It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success(InstagramDraft(2, null)));
        instagram.Setup(x => x.PublishAsync(run.UserId, It.IsAny<IReadOnlyList<InstagramMedia>>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new InstagramPublishResponse("ig-1", "https://instagram.com/p/ig-1")));
        await runtime.AdvanceAsync(run, default);

        await service.ProcessAsync(Step("publish-instagram").Id, default);

        Step("publish-instagram").Status.Should().Be("succeeded");
        pace.Verify(x => x.CheckAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        secrets.Verify(x => x.UnreadableAsync(run.UserId, false, false, It.IsAny<CancellationToken>(), true), Times.Once);
    }

    [TestMethod]
    public async Task ProcessAsync_RunCancelledMeanwhile_WritesNothing()
    {
        var service = Create(("publish-printify", PrintifySettings));
        await runtime.AdvanceAsync(run, default);
        run.Status = "cancelled";

        (await service.ProcessAsync(Step("publish-printify").Id, default)).Should().BeNull();

        printify.Verify(x => x.CreateProductAsync(It.IsAny<Guid>(), It.IsAny<CreatePrintifyProductRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task RetryAction_FailedPublishStep_RunsOnlyThatStepAgain()
    {
        var service = Create(("publish-printify", PrintifySettings));
        var step = Step("publish-printify");
        step.Status = "failed";
        run.Status = "failed";
        run.ErrorMessage = "Printify did not accept it.";

        var result = await fixture.RunService.ActionAsync(run.Id, new RunActionRequest(run.Revision, "retry"), default);

        result.IsSuccess.Should().BeTrue();
        step.Status.Should().Be("running");
        step.Attempt.Should().Be(2);
        run.Status.Should().Be("running");
        fixture.NodeRows.Single(x => x.NodeType == "generate-video").Status.Should().Be("succeeded");
    }

    [TestMethod]
    public void PriceForProfit_LeavesAtLeastTheTargetAfterFees()
    {
        var price = PrintifyPricing.PriceForProfit(10.10m, 4.75m, 10m);

        price.Should().Be(23.99m);
        PrintifyPricing.EstimatedProfit(price, 10.10m, 4.75m).Should().BeGreaterThanOrEqualTo(10m);
    }

    /// <summary>Sets the run's Apply mock-up node to the given Printify products, by product type.</summary>
    private void MockupFor(Dictionary<string, object> products)
    {
        var definition = WorkflowJson.Read<WorkflowDefinition>(run.DefinitionSnapshot);
        var config = JsonSerializer.SerializeToElement(new { printifyProducts = products });
        var nodes = definition.Nodes.Any(node => node.Type == "apply-mockup")
            ? definition.Nodes.Select(node => node.Type == "apply-mockup" ? node with { Config = config } : node).ToArray()
            : definition.Nodes.Append(new WorkflowNode("mockup", "apply-mockup", "Apply mock-up", new(), config)).ToArray();
        run.DefinitionSnapshot = WorkflowJson.Write(definition with { Nodes = nodes });
    }

    [TestMethod]
    public async Task ProcessAsync_ApplyMockupChoseThePrintifyProduct_CreatesThatProductInItsPrintArea()
    {
        var service = Create(("publish-printify", new { targetProfit = 10 }));
        MockupFor(new()
        {
            ["tshirt"] = new { blueprintId = 6, blueprintTitle = "Softstyle Tee", printProviderId = 99, colors = new[] { "Black" }, sizes = new[] { "S" }, position = "front" },
        });
        await runtime.AdvanceAsync(run, default);

        await service.ProcessAsync(Step("publish-printify").Id, default);

        printify.Verify(x => x.CreateProductAsync(run.ProductId, It.Is<CreatePrintifyProductRequestDto>(request =>
            request.BlueprintId == 6 && request.PrintProviderId == 99 && request.VariantIds.SequenceEqual(new long[] { 103 }) && request.Position == "front"
            // The print follows the listing's first mock-up, and the listing opens on Printify's photo of the garment.
            && request.PlacementMockupId == mockupId),
            It.IsAny<CancellationToken>()), Times.Once);
        printify.Verify(x => x.SyncAsync(run.ProductId, "p-1", It.Is<SyncPrintifyProductRequestDto>(media => media.AfterPrintifyPhoto), It.IsAny<CancellationToken>()));
    }

    [TestMethod]
    public async Task ProcessAsync_ApplyMockupChoseThePrintifyProduct_TheSellerCanLeadWithTheirMockup()
    {
        var service = Create(("publish-printify", new { targetProfit = 10, leadPhoto = "apcs" }));
        MockupFor(new()
        {
            ["tshirt"] = new { blueprintId = 6, blueprintTitle = "Softstyle Tee", printProviderId = 99, colors = new[] { "Black" }, sizes = new[] { "S" } },
        });
        await runtime.AdvanceAsync(run, default);

        await service.ProcessAsync(Step("publish-printify").Id, default);

        printify.Verify(x => x.SyncAsync(run.ProductId, "p-1", It.Is<SyncPrintifyProductRequestDto>(media => !media.AfterPrintifyPhoto), It.IsAny<CancellationToken>()));
    }

    [TestMethod]
    public async Task ProcessAsync_ApplyMockupHasNoPrintifyProductForTheType_FailsTheStepNamingIt()
    {
        var service = Create(("publish-printify", PrintifySettings));
        MockupFor(new()
        {
            ["mug"] = new { blueprintId = 68, printProviderId = 1, colors = new[] { "White" }, sizes = new[] { "11oz" } },
        });
        await runtime.AdvanceAsync(run, default);

        await service.ProcessAsync(Step("publish-printify").Id, default);

        Step("publish-printify").Status.Should().Be("failed");
        Step("publish-printify").ErrorMessage.Should().Contain("tshirt");
        printify.Verify(x => x.CreateProductAsync(It.IsAny<Guid>(), It.IsAny<CreatePrintifyProductRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task ProcessAsync_Printify_ProductReadFromTheMockups_IsMadeAsTheyShow()
    {
        var service = Create(("publish-printify", new { source = "mockup", targetProfit = 10 }));
        matcher.Setup(x => x.MatchAsync(run.ProductId, It.IsAny<PrintifyPublishConfig>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success<PrintifyMockupMatch?>(new PrintifyMockupMatch(
                new PrintifyProductSetup(6, "Softstyle Tee", 99, "Monster Digital", ["White"], ["S", "M"], "front"), "Softstyle Tee",
                ["No Printify color is set for #123456; left out."])));
        await runtime.AdvanceAsync(run, default);

        await service.ProcessAsync(Step("publish-printify").Id, default);

        printify.Verify(x => x.CreateProductAsync(run.ProductId, It.Is<CreatePrintifyProductRequestDto>(request =>
            request.BlueprintId == 6 && request.PrintProviderId == 99 && request.VariantIds.SequenceEqual(new long[] { 101, 102 })
            && request.PlacementMockupId == mockupId), It.IsAny<CancellationToken>()), Times.Once);
        var state = WorkflowJson.Read<PublishNodeState>(Step("publish-printify").OutputSnapshot);
        state.MadeAs.Should().Be("Softstyle Tee by Monster Digital in White (S, M)");
        state.Warnings.Should().Contain("No Printify color is set for #123456; left out.");
        state.MockupsAfterPrintify.Should().BeTrue();
    }

    [TestMethod]
    public async Task ProcessAsync_Printify_TheSellersOwnTemplatesWithoutAProduct_FailsAndAsksForOne()
    {
        var service = Create(("publish-printify", new { targetProfit = 10 }));
        matcher.Setup(x => x.MatchAsync(run.ProductId, It.IsAny<PrintifyPublishConfig>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success<PrintifyMockupMatch?>(null));
        await runtime.AdvanceAsync(run, default);

        await service.ProcessAsync(Step("publish-printify").Id, default);

        Step("publish-printify").Status.Should().Be("failed");
        Step("publish-printify").ErrorMessage.Should().Contain("none of the approved mock-ups uses a Printify template");
        printify.Verify(x => x.CreateProductAsync(It.IsAny<Guid>(), It.IsAny<CreatePrintifyProductRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task ProcessAsync_Printify_ManualSource_DoesNotReadTheMockups()
    {
        var service = Create(("publish-printify", new { source = "manual", blueprintId = 6, blueprintTitle = "Softstyle Tee", printProviderId = 99,
            colors = new[] { "White" }, sizes = new[] { "S" }, targetProfit = 10 }));
        await runtime.AdvanceAsync(run, default);

        await service.ProcessAsync(Step("publish-printify").Id, default);

        matcher.Verify(x => x.MatchAsync(It.IsAny<Guid>(), It.IsAny<PrintifyPublishConfig>(), It.IsAny<CancellationToken>()), Times.Never);
        printify.Verify(x => x.CreateProductAsync(run.ProductId, It.Is<CreatePrintifyProductRequestDto>(request =>
            request.VariantIds.SequenceEqual(new long[] { 101 })), It.IsAny<CancellationToken>()), Times.Once);
    }
}
