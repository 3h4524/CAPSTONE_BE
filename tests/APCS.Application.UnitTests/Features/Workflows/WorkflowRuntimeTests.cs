using APCS.Application.Features.Workflows;
using APCS.Application.Features.BatchMockups.Common;
using APCS.Domain.Entities;
using FluentAssertions;

namespace APCS.Application.UnitTests.Features.Workflows;

[TestClass]
public sealed class WorkflowRuntimeTests
{
    [TestMethod]
    public async Task AdvanceAsync_NewRun_PausesBeforeMediaGenerationAtMockupGate()
    {
        var fixture = new WorkflowTestData();
        var run = fixture.AddRun(fixture.AddProduct());
        await fixture.Runtime.AdvanceAsync(run, default);
        run.Status.Should().Be("waiting_for_input");
        fixture.NodeRows.Take(2).Should().OnlyContain(x => x.Status == "succeeded");
        fixture.NodeRows.Single(x => x.NodeType == "approval-gate").Status.Should().Be("waiting_for_input");
        fixture.JobRows.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("running")]
    [DataRow("failed")]
    [DataRow("cancelled")]
    public async Task AdvanceAsync_NodeAlreadyActiveOrStopped_DoesNotAdvanceOrQueueJob(string status)
    {
        var fixture = new WorkflowTestData();
        var run = fixture.AddRun(fixture.AddProduct());
        fixture.NodeRows[0].Status = status;
        await fixture.Runtime.AdvanceAsync(run, default);
        fixture.NodeRows[0].Status.Should().Be(status);
        fixture.NodeRows.Skip(1).Should().OnlyContain(x => x.Status == "pending");
        fixture.JobRows.Should().BeEmpty();
    }

    [TestMethod]
    public async Task AdvanceAsync_MissingValidSource_ReturnsToWaitingForInput()
    {
        var fixture = new WorkflowTestData();
        var run = fixture.AddRun(fixture.AddProduct());
        foreach (var node in fixture.NodeRows.Take(3)) node.Status = "succeeded";
        await fixture.Runtime.AdvanceAsync(run, default);
        run.Status.Should().Be("waiting_for_input");
        var generate = fixture.NodeRows.Single(x => x.NodeType == "generate-video");
        generate.Status.Should().Be("waiting_for_input");
        generate.ErrorMessage.Should().Contain("Approve at least one mockup");
        fixture.VideoRows.Should().BeEmpty();
    }

    [TestMethod]
    public async Task ApprovedAssetsAsync_SelectionArtworkAndApproval_ExcludesAllIneligibleSources()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var run = fixture.AddRun(product);
        var hero = fixture.AddAsset(product);
        var otherGroup = fixture.AddAsset(product); otherGroup.ArtworkGroupKey = "other";
        var stale = fixture.AddAsset(product); stale.MetadataRevision++;
        var unselected = fixture.AddAsset(product);
        var deleted = fixture.AddAsset(product); deleted.DeletedAt = WorkflowTestData.Now.UtcDateTime;
        fixture.AddAsset(fixture.AddProduct());
        var selected = await fixture.Runtime.ApprovedAssetsAsync(run, new([hero.Id, otherGroup.Id, stale.Id, deleted.Id], "artwork-main"), default);
        selected.Select(x => x.Id).Should().Equal(hero.Id);
        selected.Should().NotContain(unselected);
    }

    [TestMethod]
    public async Task PlanAsync_ConfirmedPromptSnapshot_UsesTheSameCompiledStoryboardForRendering()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product);
        var run = fixture.AddRun(product);
        var config = new GenerateVideoConfig(Mode: "ai_shot", AiScenes: [new(MockupId: source.Id)]);
        var quoted = (await fixture.Runtime.PlanAsync(run, config, default)).Value;
        var generate = fixture.NodeRows.Single(item => item.WorkflowRunId == run.Id && item.NodeType == "generate-video");
        generate.OutputSnapshot = WorkflowJson.Write(new AiShotPromptSnapshot(WorkflowJson.Hash(WorkflowJson.Write(config)), quoted));

        var result = await fixture.Runtime.PlanAsync(run, config, default);

        result.IsSuccess.Should().BeTrue();
        result.Value.Fingerprint.Should().Be(quoted.Fingerprint);
        result.Value.Scenes.Single().CompiledPrompt.Should().Be(quoted.Scenes.Single().CompiledPrompt);
    }

    [TestMethod]
    public async Task ApprovedAssetsAsync_ArtworkGroupOfAnotherProduct_KeepsTheApprovedMockups()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var run = fixture.AddRun(product);
        var approved = fixture.AddAsset(product);
        var pending = fixture.AddAsset(product); pending.ApprovalStatus = "pending"; pending.ApprovedRevision = null;
        var selected = await fixture.Runtime.ApprovedAssetsAsync(run, new([], "group-saved-for-an-earlier-product"), default);
        selected.Select(x => x.Id).Should().Equal(approved.Id);
    }

    [TestMethod]
    public async Task PlanAsync_StandardGeneratedKeyframeOutsideApplySelection_IsUsedOnlyAfterCurrentApproval()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var run = fixture.AddRun(product);
        var source = fixture.AddAsset(product);
        var frame = WorkflowTestData.Asset(product.Id, "VideoScene");
        frame.SourceType = MockupSources.AiGenerated;
        frame.MetadataRevision = 1;
        frame.ContentHash = new string('b', 64);
        frame.ApprovalStatus = "pending";
        frame.ApprovedRevision = null;
        var aspect = VideoOutputFormats.Resolve(VideoOutputFormats.Default).AspectRatio;
        frame.Regions = AiStudioFrameIdentity.SerializeRegions(new(
            AiStudioFrameIdentity.Fingerprint(source, "none", aspect, templateCode: "cinematic_product_showcase"),
            source.Id, source.ContentHash!, source.MetadataRevision, "none", aspect, AiStudioFrameIdentity.PromptVersion,
            TemplateCode: "cinematic_product_showcase"));
        fixture.AssetRows.Add(frame);
        var startCrop = new Region(.1, .1, .8, .8);
        var endCrop = new Region(.2, .2, .6, .6);
        var config = new GenerateVideoConfig(Mode: "standard", Template: "product_showcase", TemplateVersion: 2,
            AssetSelection: "manual", SelectedMockupIds: [frame.Id], SceneOrder: [frame.Id],
            StandardScenes: [new(frame.Id, startCrop, endCrop)]);

        var pending = await fixture.Runtime.PlanAsync(run, config, default);
        pending.IsSuccess.Should().BeFalse();
        pending.Error.Code.Should().Be("WaitingForInput");

        frame.ApprovalStatus = "approved";
        frame.ApprovedRevision = frame.MetadataRevision;
        var approved = await fixture.Runtime.PlanAsync(run, config, default);

        approved.IsSuccess.Should().BeTrue();
        approved.Value.Scenes.Should().HaveCount(2).And.OnlyContain(scene => scene.MockupId == frame.Id);
        approved.Value.Scenes.Should().OnlyContain(scene => scene.Crop == startCrop && scene.EndCrop == endCrop);
    }

    [TestMethod]
    public async Task AdvanceAsync_ExportWithoutExactApproval_FailsWithoutPackage()
    {
        var fixture = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(fixture); run.Status = "running";
        fixture.NodeRows.Single(x => x.NodeType == "review-video").Status = "succeeded";
        await fixture.Runtime.AdvanceAsync(run, default);
        run.Status.Should().Be("failed");
        run.ErrorMessage.Should().Be("Export requires the exact approved video.");
        fixture.NodeRows.Single(x => x.NodeType == "export-zip").Status.Should().Be("failed");
        fixture.ExportRows.Should().BeEmpty();
        fixture.JobRows.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("fade", "fade")]
    [DataRow("swipe", "slide")]
    [DataRow("flash", "fade")]
    [DataRow("whip_pan", "slide")]
    [DataRow("blur", "fade")]
    public async Task AdvanceAsync_SceneWithATransitionTheColumnHasNoWordFor_IsSavedWithTheNearestWord(string transition, string saved)
    {
        // chk_scene_transition refuses "flash", "swipe", "whip_pan" and "blur": the scene must still be saved, with its own
        // transition kept in its configuration, which is what the render reads.
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var first = fixture.AddAsset(product);
        var second = fixture.AddAsset(product);
        var run = fixture.AddRun(product);
        foreach (var node in fixture.NodeRows.Where(x => x.NodeType is "product-input" or "apply-mockup" or "approval-gate")) node.Status = "succeeded";
        fixture.NodeRows.Single(x => x.NodeType == "generate-video").InputSnapshot = WorkflowJson.Write(new GenerateVideoConfig(Mode: "standard", DurationSeconds: 10,
            AiScenes:
            [
                new(MockupId: first.Id, Mode: "standard", DurationSeconds: 5, StandardMotionPreset: "zoom"),
                new(MockupId: second.Id, Mode: "standard", DurationSeconds: 5, StandardMotionPreset: "pan", TransitionIn: transition)
            ]));

        await fixture.Runtime.AdvanceAsync(run, default);

        var scenes = fixture.SceneRows.OrderBy(x => x.SceneOrder).ToArray();
        scenes.Should().HaveCount(2);
        scenes[1].TransitionEffect.Should().Be(saved);
        scenes.Should().OnlyContain(x => x.TransitionEffect == null || SceneTransitionColumn.Allowed.Contains(x.TransitionEffect));
        WorkflowJson.Read<ScenePlan>(scenes[1].SceneConfig).Transition.Should().Be(transition, "the render reads the scene's own transition");
    }

    [TestMethod]
    public async Task AdvanceAsync_ListingFailsInAVideoRun_LeavesItOnItsStepAndKeepsTheVideoGoing()
    {
        var fixture = new WorkflowTestData();
        var run = fixture.AddRun(fixture.AddProduct());
        var listing = fixture.AddListingStep(run);
        fixture.ListingFails("Gemini is overloaded right now.");

        await fixture.Runtime.AdvanceAsync(run, default);

        listing.Status.Should().Be("failed");
        listing.ErrorMessage.Should().Be("Gemini is overloaded right now.");
        listing.WorkflowNodeAttempts.Should().ContainSingle(attempt =>
            attempt.AttemptNumber == 1 && attempt.Trigger == "initial" && attempt.Status == "failed");
        // The video is made from the mock-ups, so it still reaches Mockup Approval.
        run.Status.Should().Be("waiting_for_input");
        run.ErrorMessage.Should().BeNull();
        fixture.NodeRows.Single(x => x.NodeType == "approval-gate").Status.Should().Be("waiting_for_input");
    }

    [TestMethod]
    public async Task AdvanceAsync_ListingFailsInAListingOnlyRun_FailsTheRun()
    {
        var fixture = new WorkflowTestData();
        var run = fixture.AddListingOnlyRun(fixture.AddProduct());
        fixture.ListingFails("Gemini returned an incomplete listing.");

        await fixture.Runtime.AdvanceAsync(run, default);

        run.Status.Should().Be("failed");
        run.ErrorMessage.Should().Be("Gemini returned an incomplete listing.");
        fixture.NodeRows.Single(x => x.NodeType == "generate-listing").Status.Should().Be("failed");
    }

    [TestMethod]
    public async Task AdvanceAsync_ListingAlreadyFailed_IsNotWrittenAgainByTheVideoSteps()
    {
        var fixture = new WorkflowTestData();
        var run = fixture.AddRun(fixture.AddProduct());
        fixture.AddListingStep(run, "failed");
        fixture.ListingSucceeds();

        await fixture.Runtime.AdvanceAsync(run, default);

        fixture.NodeRows.Single(x => x.NodeType == "generate-listing").Status.Should().Be("failed");
        fixture.ListingContent.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task RetryListingAsync_VideoRunWaitingAtTheGate_WritesTheListingAndTouchesNothingElse()
    {
        var fixture = new WorkflowTestData();
        var run = fixture.AddRun(fixture.AddProduct(), "waiting_for_input");
        foreach (var node in fixture.NodeRows.Take(2)) node.Status = "succeeded";
        var gate = fixture.NodeRows.Single(x => x.NodeType == "approval-gate"); gate.Status = "waiting_for_input";
        var listing = fixture.AddListingStep(run, "failed"); listing.ErrorMessage = "Gemini is overloaded right now.";
        fixture.ListingSucceeds();

        await fixture.Runtime.RetryListingAsync(run, fixture.NodeRows, default);

        listing.Status.Should().Be("succeeded");
        listing.Attempt.Should().Be(2);
        listing.WorkflowNodeAttempts.Should().ContainSingle(attempt =>
            attempt.AttemptNumber == 2 && attempt.Trigger == "manual_retry" && attempt.Status == "succeeded");
        listing.ErrorMessage.Should().BeNull();
        listing.OutputSnapshot.Should().Contain("Vintage road trip tee");
        run.Status.Should().Be("waiting_for_input");
        gate.Status.Should().Be("waiting_for_input");
        fixture.NodeRows.Single(x => x.NodeType == "generate-video").Status.Should().Be("pending");
        fixture.JobRows.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow(true, "completed")]
    [DataRow(false, "failed")]
    public async Task RetryListingAsync_ListingOnlyRun_EndsTheRunWithTheListing(bool succeeds, string expected)
    {
        var fixture = new WorkflowTestData();
        var run = fixture.AddListingOnlyRun(fixture.AddProduct(), "failed");
        run.ErrorMessage = "Gemini is overloaded right now.";
        fixture.NodeRows.Single(x => x.NodeType == "generate-listing").Status = "failed";
        if (succeeds) fixture.ListingSucceeds(); else fixture.ListingFails("Still overloaded.");

        await fixture.Runtime.RetryListingAsync(run, fixture.NodeRows, default);

        run.Status.Should().Be(expected);
        run.ErrorMessage.Should().Be(succeeds ? null : "Still overloaded.");
    }

    [TestMethod]
    [DataRow("failed", "pending", false)]
    [DataRow("submitting", "submitting", true)]
    [DataRow("stored", "stored", true)]
    public async Task AdvanceAsync_RetryOfAnAiVideo_SubmitsOnlyTheSceneGoogleAnsweredWithoutAClip(string before, string after, bool keepsOperation)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        fixture.AddAsset(product);
        var run = fixture.AddRun(product);
        foreach (var node in fixture.NodeRows.Take(3)) node.Status = "succeeded";
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 8, AiShotOptions: new(Coverage: "full_video"));
        var generate = fixture.NodeRows.Single(x => x.NodeType == "generate-video");
        generate.InputSnapshot = WorkflowJson.Write(config);
        var shot = new VideoStoryboardPlanner().Plan(product, fixture.AssetRows, config).Value.AiShots!.Single();
        // The job of the attempt that failed, with what it knew about the scene.
        fixture.JobRows.Add(new MediaJob { Id = Guid.NewGuid(), WorkflowRunId = run.Id, WorkflowNodeRunId = generate.Id, UserId = WorkflowTestData.Owner,
            Kind = "render", Status = "failed", MaximumAttempts = 3,
            Payload = WorkflowJson.Write(new AiRenderJobPayload(Guid.NewGuid(), new VideoStoryboardPlanner().Plan(product, fixture.AssetRows, config).Value,
                [new AiShotJobState(shot.SceneOrder, shot.Fingerprint, "models/veo/operations/old", Status: before, Failure: "Audio issue.")])) });

        await fixture.Runtime.AdvanceAsync(run, default);

        var state = WorkflowJson.Read<AiRenderJobPayload>(fixture.JobRows.Single().Payload).AiShotStates.Single();
        state.Status.Should().Be(after);
        state.OperationName.Should().Be(keepsOperation ? "models/veo/operations/old" : null);
        fixture.JobRows.Single().Status.Should().Be("queued");
    }

    [TestMethod]
    public async Task ResumeAsync_AiSubmissionInFlight_KeepsTheOriginalSubmissionInsteadOfFailingOrStartingAnother()
    {
        var fixture = new WorkflowTestData(clipPhase: new() { Enabled = true });
        var product = fixture.AddProduct();
        fixture.AddAsset(product);
        var run = fixture.AddRun(product);
        foreach (var node in fixture.NodeRows.Take(3)) node.Status = "succeeded";
        var generate = fixture.NodeRows.Single(x => x.NodeType == "generate-video");
        generate.InputSnapshot = WorkflowJson.Write(new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 8, AiShotOptions: new(Coverage: "full_video")));
        await fixture.Runtime.AdvanceAsync(run, default);
        var job = fixture.JobRows.Single();
        var original = WorkflowJson.Read<AiRenderJobPayload>(job.Payload);
        var sending = original.AiShotStates.Single() with { Status = "submitting", SubmissionId = Guid.NewGuid(), SubmissionStartedAt = WorkflowTestData.Now.UtcDateTime };
        job.Payload = WorkflowJson.Write(original with { AiShotStates = [sending] });
        (await fixture.RunService.ActionAsync(run.Id, new(run.Revision, "cancel"), default)).IsSuccess.Should().BeTrue();

        var result = await fixture.RunService.ActionAsync(run.Id, new(run.Revision, "resume"), default);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        run.Status.Should().Be("running");
        fixture.JobRows.Should().ContainSingle().Which.Id.Should().Be(job.Id);
        job.Status.Should().Be(AiClipPhase.JobStatus);
        var resumed = WorkflowJson.Read<AiRenderJobPayload>(job.Payload);
        resumed.VideoId.Should().Be(original.VideoId);
        resumed.AiShotStates.Single().Should().BeEquivalentTo(sending);
        var plan = AiClipPhasePlanner.Plan([new(job.Id, job.UserId, resumed.AiShotStates)], WorkflowTestData.Now.UtcDateTime, new());
        plan.Settlements.Should().BeEmpty();
        plan.Work.Should().BeEmpty();
    }

    [TestMethod]
    public async Task AdvanceAsync_AllCheckpointsSucceeded_CompletesAtControlledTime()
    {
        var fixture = new WorkflowTestData();
        var run = fixture.AddRun(fixture.AddProduct());
        foreach (var node in fixture.NodeRows) node.Status = "succeeded";
        await fixture.Runtime.AdvanceAsync(run, default);
        run.Status.Should().Be("completed");
        run.CompletedAt.Should().Be(WorkflowTestData.Now.UtcDateTime);
        fixture.JobRows.Should().BeEmpty();
    }
}
