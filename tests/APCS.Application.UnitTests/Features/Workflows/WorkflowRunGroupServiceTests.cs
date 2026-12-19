using System.Text.Json;
using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.BackgroundJobs;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Features.BatchMockups;
using APCS.Application.Features.BatchMockups.Common;
using APCS.Application.Features.BatchMockups.Dtos.Response;
using APCS.Application.Features.Entitlements;
using APCS.Application.Features.Workflows;
using APCS.Application.UnitTests.TestSupport;
using APCS.Common.Models;
using APCS.Domain.Entities;
using FluentAssertions;
using Moq;

namespace APCS.Application.UnitTests.Features.Workflows;

[TestClass]
public sealed class WorkflowRunGroupServiceTests
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task StartAsync_StandardScenes_WaitsForTheDesignsToBeChosen()
    {
        var data = new RunGroupTestData();
        var workflow = data.AddWorkflow();

        var result = await data.Service.StartAsync(workflow.Id, new(4, "group-1"), default);

        result.IsSuccess.Should().BeTrue();
        result.Value.Status.Should().Be("waiting_for_targets");
        data.GroupRows.Should().ContainSingle().Which.BatchId.Should().Be(data.BatchId);
        data.Base.RunRows.Should().BeEmpty();
        data.Entitlements.AllowancesRequested.Should().Contain((UsageAllowances.FullRuns, 1));
    }

    [TestMethod]
    public async Task StartAsync_SameKeyTwice_ReturnsTheSameGroup()
    {
        var data = new RunGroupTestData();
        var workflow = data.AddWorkflow();
        var first = await data.Service.StartAsync(workflow.Id, new(4, "same"), default);
        var second = await data.Service.StartAsync(workflow.Id, new(4, "same"), default);
        second.Value.Id.Should().Be(first.Value.Id);
        data.GroupRows.Should().ContainSingle();
    }

    [TestMethod]
    public async Task StartAsync_AiScenes_MakeAVideoForEveryDesign()
    {
        var data = new RunGroupTestData();
        var workflow = data.AddWorkflow(data.AiConfig());

        var result = await data.Service.StartAsync(workflow.Id, new(4, "ai"), default);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        data.GroupRows.Should().ContainSingle();
    }


    [TestMethod]
    public async Task GetAsync_WaitingGroup_ListsEveryDesignWithItsScenesResolved()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        var other = data.AddProduct("Birth Month Blooms");
        var (design, mockups) = data.AddDesign(other, 1, approved: true);
        data.AddDesign(other, 2, approved: false);

        var result = (await data.Service.GetAsync(group.Id, default)).Value;

        result.Targets.Should().HaveCount(3);
        var target = result.Targets.Single(x => x.ArtworkGroupKey == design.Id.ToString());
        target.DesignLabel.Should().Be("Design 1");
        target.Selected.Should().BeTrue();
        target.Scenes.Select(x => x.MockupId).Should().Equal(mockups[0].Id, mockups[1].Id);
        result.Targets.Single(x => x.ProductId == other.Id && x.DesignLabel == "Design 2").Selected.Should().BeFalse();
        result.SelectedCount.Should().Be(2);
    }

    [TestMethod]
    public async Task GetAsync_ProductWithAnApprovedDesign_ListsOnlyThatDesignsMockups()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        var other = data.AddProduct("Birth Month Blooms");
        var (earlier, _) = data.AddDesign(other, 1, approved: true);
        var (chosen, _) = data.AddDesign(other, 2, approved: false);
        earlier.ApprovalStatus = "rejected";

        var result = (await data.Service.GetAsync(group.Id, default)).Value;

        result.Targets.Where(x => x.ProductId == other.Id).Should().ContainSingle()
            .Which.ArtworkGroupKey.Should().Be(chosen.Id.ToString());
    }

    [TestMethod]
    public async Task ConfirmAsync_ApprovedDesigns_CreatesOneQueuedRunEachPastMockupApproval()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        var other = data.AddProduct("Birth Month Blooms");
        var (design, mockups) = data.AddDesign(other, 0, approved: true);

        var result = await data.Service.ConfirmAsync(group.Id, new(1), default);

        result.IsSuccess.Should().BeTrue();
        result.Value.Status.Should().Be("running");
        data.Base.RunRows.Should().HaveCount(2).And.OnlyContain(run => run.Status == "queued" && run.RunGroupId == group.Id);
        var run = data.Base.RunRows.Single(x => x.ProductId == other.Id);
        run.ArtworkGroupKey.Should().Be(design.Id.ToString());
        var steps = data.Base.NodeRows.Where(x => x.WorkflowRunId == run.Id).ToArray();
        steps.Single(x => x.NodeType == "approval-gate").Status.Should().Be("succeeded");
        steps.Single(x => x.NodeType == "generate-video").Status.Should().Be("pending");
        var generate = WorkflowJson.Read<GenerateVideoConfig>(steps.Single(x => x.NodeType == "generate-video").InputSnapshot);
        generate.AiScenes!.Select(x => x.MockupId).Should().Equal(mockups[0].Id, mockups[1].Id);
        var definition = WorkflowJson.Read<WorkflowDefinition>(run.DefinitionSnapshot);
        WorkflowJson.Config<ProductInputConfig>(definition.Nodes.Single(x => x.Type == "product-input")).ProductId.Should().Be(other.Id);
        WorkflowJson.Config<MockupConfig>(definition.Nodes.Single(x => x.Type == "apply-mockup")).ArtworkGroupKey.Should().Be(design.Id.ToString());
        data.Entitlements.AllowancesRequested.Should().Contain((UsageAllowances.Videos, 2));
        data.Planner.Verify(x => x.Signal(), Times.Once);
        data.Notifier.Verify(x => x.GroupChangedAsync(group.Id, It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    [TestMethod]
    public async Task ConfirmAsync_ScenesSavedWhileWaiting_AreTheOnesUsed()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        var workflow = data.Base.WorkflowRows.Single(x => x.Id == group.WorkflowId);
        var changed = data.SharedConfig() with { DurationSeconds = 5, AiScenes = [data.SharedConfig().AiScenes![1]] };
        workflow.Definition = WorkflowJson.Write(WorkflowTestData.Definition(data.Preview, changed));
        workflow.Revision = 5;

        (await data.Service.ConfirmAsync(group.Id, new(1), default)).IsSuccess.Should().BeTrue();

        var run = data.Base.RunRows.Single();
        var generate = WorkflowJson.Read<GenerateVideoConfig>(data.Base.NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == "generate-video").InputSnapshot);
        generate.AiScenes.Should().ContainSingle().Which.MockupId.Should().Be(data.PreviewMockups[1].Id);
    }

    [TestMethod]
    public async Task ConfirmAsync_AiVideos_ConfirmWhatEveryDesignCostsTogether()
    {
        var data = new RunGroupTestData();
        var workflow = data.AddWorkflow(data.AiConfig());
        var group = (await data.Service.StartAsync(workflow.Id, new(4, "ai"), default)).Value;
        data.AddDesign(data.AddProduct("Birth Month Blooms"), 0, approved: true);

        var result = await data.Service.ConfirmAsync(group.Id, new(1, "quote-token"), default);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        data.Base.Quotes.Verify(x => x.VerifyBatchAsync(group.Id,
            It.Is<IReadOnlyList<PlannedVideo>>(plans => plans.Count == 2 && plans.All(plan => plan.Config.Mode == "ai_shot")),
            "quote-token", It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task ConfirmAsync_AiCostNotConfirmed_MakesNoVideo()
    {
        var data = new RunGroupTestData();
        var workflow = data.AddWorkflow(data.AiConfig());
        var group = (await data.Service.StartAsync(workflow.Id, new(4, "ai"), default)).Value;
        data.Base.Quotes.Setup(x => x.VerifyBatchAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<PlannedVideo>>(), It.IsAny<string?>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(Result.Failure(Error.Validation("Confirm what the AI videos of this run cost before starting them.")));

        var result = await data.Service.ConfirmAsync(group.Id, new(1), default);

        result.IsFailure.Should().BeTrue();
        data.Base.RunRows.Should().BeEmpty();
        data.GroupRows.Single().Status.Should().Be("waiting_for_targets");
    }

    [TestMethod]
    public async Task QuoteAiAsync_WaitingGroup_QuotesEveryDesignWithTheRunItWouldGet()
    {
        var data = new RunGroupTestData();
        var workflow = data.AddWorkflow(data.AiConfig());
        var group = (await data.Service.StartAsync(workflow.Id, new(4, "ai"), default)).Value;
        data.Base.Quotes.Setup(x => x.QuoteBatchAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<PlannedVideo>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new AiShotQuoteResponse("token", 1.2m, 2, WorkflowTestData.Now.AddMinutes(10), "MiniMax-H3-Lite", "Estimate")));

        var result = await data.Service.QuoteAiAsync(group.Id, new(1), default);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        result.Value.EstimatedCostUsd.Should().Be(1.2m);
        data.Base.Quotes.Verify(x => x.QuoteBatchAsync(group.Id, It.Is<IReadOnlyList<PlannedVideo>>(plans =>
            plans.Single().Run.ProductId == data.Preview.Id && plans.Single().Label.Contains("DAVIES")), It.IsAny<CancellationToken>()), Times.Once);
        data.Base.RunRows.Should().BeEmpty();
    }

    [TestMethod]
    public async Task ConfirmAsync_NoApprovedDesign_WaitsForApproval()
    {
        var data = new RunGroupTestData(previewApproved: false);
        var group = await data.StartAsync();
        var result = await data.Service.ConfirmAsync(group.Id, new(1), default);
        result.Error.Code.Should().Be("WaitingForInput");
        data.Base.RunRows.Should().BeEmpty();
    }

    [TestMethod]
    public async Task ConfirmAsync_MoreDesignsThanTheLimit_IsRefused()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        var product = data.AddProduct("Many designs");
        for (var index = 0; index < WorkflowRunGroupService.MaximumTargets; index++) data.AddDesign(product, index, approved: true);

        var result = await data.Service.ConfirmAsync(group.Id, new(1), default);

        result.Error.Message.Should().Contain($"at most {WorkflowRunGroupService.MaximumTargets}");
        data.Base.RunRows.Should().BeEmpty();
    }

    [TestMethod]
    public async Task ConfirmAsync_VideosUsedUp_CreatesNoRun()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        data.Entitlements.AllowancesUsedUp.Add(UsageAllowances.Videos);

        var result = await data.Service.ConfirmAsync(group.Id, new(1), default);

        result.IsFailure.Should().BeTrue();
        data.Base.RunRows.Should().BeEmpty();
        data.GroupRows.Single().Status.Should().Be("waiting_for_targets");
    }

    [TestMethod]
    public async Task ConfirmAsync_StaleRevision_IsRefused()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        (await data.Service.ConfirmAsync(group.Id, new(9), default)).Error.Code.Should().Be("StaleRevision");
    }

    [TestMethod]
    public async Task UpdateOverrideAsync_PickedImage_IsUsedByThatDesignsRun()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        var picked = data.PreviewMockups[1];

        var updated = await data.Service.UpdateOverrideAsync(group.Id,
            new(1, data.Preview.Id, data.PreviewDesign.Id.ToString(), [new SceneMockupOverride(0, picked.Id)]), default);
        updated.Value.Targets.Single().HasOverride.Should().BeTrue();
        updated.Value.Targets.Single().Scenes[0].Overridden.Should().BeTrue();

        (await data.Service.ConfirmAsync(group.Id, new(2), default)).IsSuccess.Should().BeTrue();
        var run = data.Base.RunRows.Single();
        var generate = WorkflowJson.Read<GenerateVideoConfig>(data.Base.NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == "generate-video").InputSnapshot);
        generate.AiScenes![0].MockupId.Should().Be(picked.Id);
    }

    [TestMethod]
    public async Task UpdateOverrideAsync_ImageOfAnotherDesign_IsRefused()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        var other = data.AddProduct("Other");
        var (_, foreign) = data.AddDesign(other, 0, approved: true);

        var result = await data.Service.UpdateOverrideAsync(group.Id,
            new(1, data.Preview.Id, data.PreviewDesign.Id.ToString(), [new SceneMockupOverride(0, foreign[0].Id)]), default);

        result.IsFailure.Should().BeTrue();
        data.GroupRows.Single().TargetOverrides.Should().Be("{}");
    }

    [TestMethod]
    public async Task UpdateConfigAsync_StoppedAtMockupApproval_SavesForTheDesignAndResumesWithIt()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        var stopped = (await data.Service.CancelAsync(group.Id, new(group.Revision), default)).Value;
        var own = data.SharedConfig() with { OutputFormat = "square" };

        var saved = await data.Service.UpdateConfigAsync(group.Id,
            new(stopped.Revision, data.Preview.Id, data.PreviewDesign.Id.ToString(), own), default);

        saved.IsSuccess.Should().BeTrue(saved.IsFailure ? saved.Error.Message : null);
        saved.Value.Status.Should().Be("cancelled");
        saved.Value.Targets.Single().Config!.OutputFormat.Should().Be("square");
        data.Base.RunRows.Should().BeEmpty();
        var resumed = (await data.Service.ResumeAsync(group.Id, new(saved.Value.Revision), default)).Value;
        var confirmed = await data.Service.ConfirmAsync(group.Id, new(resumed.Revision), default);
        confirmed.IsSuccess.Should().BeTrue(confirmed.IsFailure ? confirmed.Error.Message : null);
        WorkflowJson.Read<GenerateVideoConfig>(data.Base.NodeRows.Single(x => x.NodeType == "generate-video").InputSnapshot)
            .OutputFormat.Should().Be("square");
    }

    [TestMethod]
    public async Task UpdateConfigAsync_DesignAlreadyHasARun_DoesNotSilentlyStoreAnUnusedOverride()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        await data.Service.ConfirmAsync(group.Id, new(group.Revision), default);
        // Automatic approval can leave a group waiting for other designs while this design has started.
        var stored = data.GroupRows.Single(); stored.Status = "waiting_for_targets";
        var before = stored.TargetOverrides;

        var result = await data.Service.UpdateConfigAsync(group.Id,
            new(stored.Revision, data.Preview.Id, data.PreviewDesign.Id.ToString(), data.SharedConfig() with { OutputFormat = "square" }), default);

        result.Error.Code.Should().Be("TargetsConfirmed");
        stored.TargetOverrides.Should().Be(before);
    }

    [TestMethod]
    public async Task UpdateConfigAsync_OwnSettings_AreTheOnesThatDesignsRunUses()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        var own = data.SharedConfig() with { DurationSeconds = 6, OutputFormat = "square", AiScenes = [data.SharedConfig().AiScenes![1] with { DurationSeconds = 6 }] };

        var updated = await data.Service.UpdateConfigAsync(group.Id, new(1, data.Preview.Id, data.PreviewDesign.Id.ToString(), own), default);

        var target = updated.Value.Targets.Single();
        target.HasOwnConfig.Should().BeTrue();
        target.Config!.DurationSeconds.Should().Be(6);
        target.Scenes.Should().ContainSingle().Which.MockupId.Should().Be(data.PreviewMockups[1].Id);
        (await data.Service.ConfirmAsync(group.Id, new(2), default)).IsSuccess.Should().BeTrue();
        var run = data.Base.RunRows.Single();
        var generate = WorkflowJson.Read<GenerateVideoConfig>(data.Base.NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == "generate-video").InputSnapshot);
        generate.DurationSeconds.Should().Be(6);
        generate.OutputFormat.Should().Be("square");
        generate.AiScenes.Should().ContainSingle().Which.MockupId.Should().Be(data.PreviewMockups[1].Id);
    }

    [TestMethod]
    public async Task UpdateConfigAsync_OwnSettingsWithBlockedSceneText_AreRefusedAndNotKept()
    {
        var moderation = new Mock<APCS.Application.Abstractions.Moderation.IContentModerationService>();
        moderation.Setup(x => x.CheckTextAsync(It.IsAny<IReadOnlyList<APCS.Application.Abstractions.Moderation.ModerationText>>(),
                It.IsAny<APCS.Application.Abstractions.Moderation.ModerationContext>(), It.IsAny<CancellationToken>(), false))
            .ReturnsAsync(new APCS.Application.Abstractions.Moderation.ModerationVerdict(APCS.Application.Abstractions.Moderation.ModerationDecision.Block,
                [new(APCS.Application.Abstractions.Moderation.ModerationCategories.ViolenceGore, APCS.Application.Abstractions.Moderation.ModerationSeverity.High, "scene 1 custom prompt")],
                APCS.Application.Abstractions.Moderation.ModerationDeciders.Gemini));
        var data = new RunGroupTestData(moderation: moderation.Object);
        var group = await data.StartAsync();
        var own = data.SharedConfig() with { AiScenes = [data.SharedConfig().AiScenes![0] with { CustomPrompt = "something violent" }] };

        var result = await data.Service.UpdateConfigAsync(group.Id, new(1, data.Preview.Id, data.PreviewDesign.Id.ToString(), own), default);

        result.Error.Code.Should().Be("ContentPolicyViolation");
        data.GroupRows.Single().TargetOverrides.Should().Be("{}");
    }

    [TestMethod]
    public async Task UpdateConfigAsync_Null_PutsTheDesignBackOnTheSharedSettingsAndKeepsItsScenePicks()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        var key = data.PreviewDesign.Id.ToString();
        await data.Service.UpdateOverrideAsync(group.Id, new(1, data.Preview.Id, key, [new SceneMockupOverride(0, data.PreviewMockups[1].Id)]), default);
        await data.Service.UpdateConfigAsync(group.Id, new(2, data.Preview.Id, key, data.SharedConfig() with { DurationSeconds = 6, AiScenes = [data.SharedConfig().AiScenes![0] with { DurationSeconds = 6 }] }), default);

        var reset = await data.Service.UpdateConfigAsync(group.Id, new(3, data.Preview.Id, key, null), default);

        var target = reset.Value.Targets.Single();
        target.HasOwnConfig.Should().BeFalse();
        target.Config.Should().BeNull();
        target.HasOverride.Should().BeTrue();
        target.Scenes.Should().HaveCount(2);
    }

    [TestMethod]
    public async Task UpdateOverrideAsync_ScenePick_KeepsTheDesignsOwnSettings()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        var key = data.PreviewDesign.Id.ToString();
        await data.Service.UpdateConfigAsync(group.Id, new(1, data.Preview.Id, key, data.SharedConfig() with { DurationSeconds = 7 }), default);

        var updated = await data.Service.UpdateOverrideAsync(group.Id, new(2, data.Preview.Id, key, [new SceneMockupOverride(0, data.PreviewMockups[1].Id)]), default);

        updated.Value.Targets.Single().Config!.DurationSeconds.Should().Be(7);
    }

    [TestMethod]
    public async Task UpdateConfigAsync_AiScene_IsStoredForTheDesign()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();

        var result = await data.Service.UpdateConfigAsync(group.Id, new(1, data.Preview.Id, data.PreviewDesign.Id.ToString(), data.AiConfig()), default);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        result.Value.Targets.Single().Config!.Mode.Should().Be("ai_shot");
    }

    [TestMethod]
    public async Task UpdateConfigAsync_SettingsOfOneProductOnly_AreRefused()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        // The legacy single-shot settings (no scene list) name one product's image.
        var legacy = data.AiConfig() with { AiScenes = null };

        var result = await data.Service.UpdateConfigAsync(group.Id, new(1, data.Preview.Id, data.PreviewDesign.Id.ToString(), legacy), default);

        result.IsFailure.Should().BeTrue();
        data.GroupRows.Single().TargetOverrides.Should().Be("{}");
    }

    [TestMethod]
    public async Task UpdateConfigAsync_AfterTheVideosStarted_IsRefused()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        await data.Service.ConfirmAsync(group.Id, new(1), default);

        var result = await data.Service.UpdateConfigAsync(group.Id, new(2, data.Preview.Id, data.PreviewDesign.Id.ToString(), data.SharedConfig()), default);

        result.Error.Code.Should().Be("TargetsConfirmed");
    }

    [TestMethod]
    public async Task GetAsync_StartedGroup_GivesEachDesignTheSettingsItsRunRendersWith()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        await data.Service.ConfirmAsync(group.Id, new(1), default);

        var started = await data.Service.GetAsync(group.Id, default);

        var target = started.Value.Targets.Single();
        target.Config.Should().NotBeNull();
        target.Config!.AiScenes!.Select(scene => scene.MockupId).Should().Equal(data.PreviewMockups[0].Id, data.PreviewMockups[1].Id);
        target.HasOwnConfig.Should().BeFalse();
    }

    [TestMethod]
    public async Task StartAsync_AutoMockupApproval_ApprovesTheWaitingMockupsAndStartsTheVideos()
    {
        var data = new RunGroupTestData(previewApproved: false);

        var group = await data.StartAsync(gateMode: "auto");

        group.Status.Should().Be("running");
        data.PreviewMockups.Should().OnlyContain(x => x.ApprovalStatus == "approved" && x.ApprovedRevision == x.MetadataRevision);
        data.Base.RunRows.Should().ContainSingle().Which.Status.Should().Be("queued");
    }

    [TestMethod]
    public async Task StartAsync_AutoMockupApproval_LeavesARejectedMockupRejected()
    {
        var data = new RunGroupTestData(previewApproved: false);
        data.PreviewMockups[1].ApprovalStatus = "rejected";

        var group = await data.StartAsync(gateMode: "auto");

        group.Status.Should().Be("running");
        data.PreviewMockups[0].ApprovalStatus.Should().Be("approved");
        data.PreviewMockups[1].ApprovalStatus.Should().Be("rejected");
    }

    [TestMethod]
    public async Task StartAsync_AutoMockupApprovalThatCannotStart_WaitsAtMockupApprovalWithTheMockupsApproved()
    {
        var data = new RunGroupTestData(previewApproved: false);
        for (var index = 0; index < WorkflowRunGroupService.MaximumTargets; index++) data.AddDesign(data.Preview, index + 2, approved: false);

        var group = await data.StartAsync(gateMode: "auto");

        group.Status.Should().Be("waiting_for_targets");
        data.Base.RunRows.Should().BeEmpty();
        data.PreviewMockups.Should().OnlyContain(x => x.ApprovalStatus == "approved");
        // The seller is told why nothing started, and it is kept for when the run is opened again.
        group.Notice.Should().Contain("at most");
        data.GroupRows.Single().ErrorMessage.Should().Be(group.Notice);
    }

    [TestMethod]
    public async Task StartAsync_AutoMockupApprovalThatStarts_HasNothingToSay()
    {
        var data = new RunGroupTestData(previewApproved: false);

        var group = await data.StartAsync(gateMode: "auto");

        group.Status.Should().Be("running");
        group.Notice.Should().BeNull();
    }

    [TestMethod]
    public async Task StartAsync_AutoApprovalLeavesOutTheDesignThatCannotBeMade_AndStartsTheOthers()
    {
        var data = new RunGroupTestData(previewApproved: false);
        data.AddSystemModel();
        data.ModelPhotosSucceed();
        data.QuotesCost(3.20m);
        // A mug has no model photo of the library to dress, so its scenes with a person cannot start.
        var mug = data.AddProduct("Mug");
        mug.ProductType = "mug";
        data.AddDesign(mug, 1, approved: false);
        var workflow = data.AddWorkflow(data.PersonConfig(), gateMode: "auto");

        var group = (await data.Service.StartAsync(workflow.Id, new(4, "left-out"), default)).Value;

        group.Status.Should().Be("running");
        data.Base.RunRows.Should().ContainSingle().Which.ProductId.Should().Be(data.Preview.Id);
        group.Notice.Should().StartWith("Left out of the run: Mug").And.Contain("model photo");
        group.Targets.Should().ContainSingle().Which.ProductName.Should().Be("DAVIES T-Shirt");
    }

    [TestMethod]
    public async Task StartAsync_AutoApprovalWhenNoDesignCanBeMade_WaitsWithEveryReason()
    {
        var data = new RunGroupTestData(previewApproved: false);
        var workflow = data.AddWorkflow(data.PersonConfig(), gateMode: "auto");

        var group = (await data.Service.StartAsync(workflow.Id, new(4, "none"), default)).Value;

        group.Status.Should().Be("waiting_for_targets");
        data.Base.RunRows.Should().BeEmpty();
        group.Notice.Should().Contain("DAVIES T-Shirt").And.Contain("model photo");
    }

    [TestMethod]
    public async Task StartAsync_ScenesWithAPersonInTheBackground_AnswersAtOnceAndMakesTheModelPhotosAfterwards()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true);
        data.AddSystemModel();
        data.ModelPhotosSucceed();
        data.QuotesCost(3.20m);
        var workflow = data.AddWorkflow(data.PersonConfig(), gateMode: "auto");

        var group = (await data.Service.StartAsync(workflow.Id, new(4, "later"), default)).Value;

        // Pressing Run costs the seller no wait for the image provider: nothing is made yet, and the run says it is getting ready.
        group.Status.Should().Be("waiting_for_targets");
        group.Preparing.Should().BeTrue();
        group.Notice.Should().BeNull();
        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        data.StartQueue!.Requests.Should().ContainSingle().Which.Should().Be(
            new RunGroupStartRequest(group.Id, WorkflowTestData.Owner, AutoApprove: true));

        await data.Service.PrepareAsync(group.Id, autoApprove: true, default);

        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(data.Preview.Id, data.PreviewMockups[0].Id, It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
        data.Base.RunRows.Should().ContainSingle();
        data.GroupRows.Single().Status.Should().Be("running");
        data.StartQueue.IsPending(group.Id).Should().BeFalse();
        data.Notifier.Verify(x => x.GroupChangedAsync(group.Id, It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    [TestMethod]
    public async Task StartAsync_AutoApprovalInTheBackground_AnswersAtOnceAndStartsTheVideosAfterwards()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true);
        data.QuotesCost(3.20m);
        var workflow = data.AddWorkflow(data.AiConfig(), gateMode: "auto");

        var group = (await data.Service.StartAsync(workflow.Id, new(4, "auto"), default)).Value;

        // Quoting the AI scenes plans every design's storyboard: Run does not wait for it.
        group.Status.Should().Be("waiting_for_targets");
        group.Preparing.Should().BeTrue();
        data.Base.Quotes.Verify(x => x.QuoteBatchAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<PlannedVideo>>(), It.IsAny<CancellationToken>()), Times.Never);

        await data.Service.PrepareAsync(group.Id, autoApprove: true, default);

        data.GroupRows.Single().Status.Should().Be("running");
        data.Base.RunRows.Should().ContainSingle();
    }

    [TestMethod]
    public async Task StartAsync_ManualApprovalWithoutAPerson_StoresTheMockupsInTheBackgroundAndWaitsForTheSeller()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true);
        var workflow = data.AddWorkflow(data.AiConfig());

        var group = (await data.Service.StartAsync(workflow.Id, new(4, "manual"), TestContext.CancellationToken)).Value;

        // Storing the mock-ups takes Cloudinary seconds for each, so Run answers at once and they appear as they are stored.
        group.Status.Should().Be("waiting_for_targets");
        group.Preparing.Should().BeTrue();
        data.StartQueue!.Requests.Should().ContainSingle().Which.AutoApprove.Should().BeFalse();
        data.Imports.Verify(x => x.ImportAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);

        await data.Service.PrepareAsync(group.Id, autoApprove: false, TestContext.CancellationToken);

        data.Imports.Verify(x => x.ImportAsync(data.Preview.Id, It.IsAny<CancellationToken>()), Times.Once);
        data.GroupRows.Single().Status.Should().Be("waiting_for_targets");
        data.Base.RunRows.Should().BeEmpty();
    }

    [TestMethod]
    public async Task PrepareAsync_InOneScope_StoresTheMockupsBeforeMakingTheModelPhotos()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true);
        data.AddSystemModel();
        var steps = new List<string>();
        data.Imports.Setup(x => x.ImportAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback(() => steps.Add("store")).ReturnsAsync(Result.Success(new ImportGeneratedMockupsResponse(0, 0, [])));
        data.Lifestyle.Setup(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid productId, Guid garmentId, Guid _, CancellationToken _) => { steps.Add("photo"); return data.MakePhoto(productId, garmentId); });
        var group = (await data.Service.StartAsync(data.AddWorkflow(data.PersonConfig()).Id, new(4, "one-scope"), TestContext.CancellationToken)).Value;

        await data.Service.PrepareAsync(group.Id, autoApprove: false, TestContext.CancellationToken);

        // Without a scope for each piece, nothing may share this scope's database context, so they take turns.
        steps.Should().Equal("store", "photo");
    }

    [TestMethod]
    public async Task PrepareAsync_WithScopes_StoresTheMockupsWhileTheModelPhotosAreMade()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true, scopes: true);
        data.AddSystemModel();
        data.QuotesCost(3.20m);
        var storing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dressing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Each waits for the other to have started: taking turns would time out instead of finishing.
        data.Imports.Setup(x => x.ImportAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(async (Guid _, CancellationToken token) =>
            {
                storing.TrySetResult();
                await dressing.Task.WaitAsync(Soon, token);
                return Result.Success(new ImportGeneratedMockupsResponse(0, 0, []));
            });
        data.Lifestyle.Setup(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(async (Guid productId, Guid garmentId, Guid _, CancellationToken token) =>
            {
                dressing.TrySetResult();
                await storing.Task.WaitAsync(Soon, token);
                return data.MakePhoto(productId, garmentId);
            });
        var group = (await data.Service.StartAsync(data.AddWorkflow(data.PersonConfig(), gateMode: "auto").Id, new(4, "side-by-side"),
            TestContext.CancellationToken)).Value;

        await data.Service.PrepareAsync(group.Id, autoApprove: true, TestContext.CancellationToken).WaitAsync(Soon * 2, TestContext.CancellationToken);

        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(data.Preview.Id, data.PreviewMockups[0].Id, It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
        // Approving and starting the videos is done in scopes of their own, as the owner: storing, the photo, starting the
        // product once both are done, then letting the group go on.
        data.Scopes!.ActedAs.Should().HaveCount(4).And.OnlyContain(x => x == WorkflowTestData.Owner);
        data.GroupRows.Single().Status.Should().Be("running");
        data.Base.RunRows.Should().ContainSingle();
    }

    [TestMethod]
    [DataRow(true, 6, DisplayName = "Platform keys: as many as the key page allows")]
    [DataRow(false, WorkflowRunGroupService.ModelPhotoConcurrency, DisplayName = "The Seller's own key: four")]
    public async Task PrepareAsync_ManyModelPhotos_MakesAsManyAtOnceAsTheKeysAllow(bool platformKeys, int expected)
    {
        // Six products, one design each, every one needing its model photo; the platform's one key takes six at a time.
        var pool = new FakeSystemApiKeyPool("ideogram", ("key-a", 100)) { PerKey = 6 };
        var data = new RunGroupTestData(previewApproved: false, background: true, scopes: true, systemKeys: platformKeys ? pool : null);
        data.AddSystemModel();
        data.QuotesCost(3.20m);
        for (var i = 1; i <= 5; i++) data.AddDesign(data.AddProduct($"Tee {i}"), 1, approved: false);
        var (inFlight, most) = (0, 0);
        var sync = new object();
        var crowded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        data.Lifestyle.Setup(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(async (Guid productId, Guid garmentId, Guid _, CancellationToken token) =>
            {
                lock (sync)
                {
                    most = Math.Max(most, ++inFlight);
                    if (inFlight >= 6) crowded.TrySetResult();
                }
                // Each photo waits until all six are being made, or a moment: one held to fewer never gets there.
                await Task.WhenAny(crowded.Task, Task.Delay(TimeSpan.FromMilliseconds(300), token));
                lock (sync) inFlight--;
                return data.MakePhoto(productId, garmentId);
            });
        var group = (await data.Service.StartAsync(data.AddWorkflow(data.PersonConfig(), gateMode: "auto").Id, new(4, "photos-at-once"),
            TestContext.CancellationToken)).Value;

        await data.Service.PrepareAsync(group.Id, autoApprove: true, TestContext.CancellationToken).WaitAsync(Soon * 2, TestContext.CancellationToken);

        most.Should().Be(expected);
        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Exactly(6));
    }

    [TestMethod]
    public async Task PrepareAsync_AutoWithAModelPhotoThatFails_StartsTheRunAndSaysWhy()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true, scopes: true);
        data.AddSystemModel();
        data.QuotesCost(3.20m);
        var kids = data.AddProduct("Kids Tee");
        data.AddDesign(kids, 1, approved: false);
        data.Lifestyle.Setup(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid productId, Guid garmentId, Guid _, CancellationToken _) => productId == kids.Id
                ? Result.Failure<MockupResponse>(Error.Failure("LifestyleGenerationFailed", "Ideogram could not generate the lifestyle image. Try again."))
                : data.MakePhoto(productId, garmentId));
        var group = (await data.Service.StartAsync(data.AddWorkflow(data.PersonConfig(), gateMode: "auto").Id, new(4, "photo-fails"),
            TestContext.CancellationToken)).Value;

        await data.Service.PrepareAsync(group.Id, autoApprove: true, TestContext.CancellationToken).WaitAsync(Soon * 2, TestContext.CancellationToken);

        var finished = data.GroupRows.Single();
        finished.Status.Should().Be("running");
        // Its scenes show a person, so the kids tee is left out; the seller is also told why its model photo is missing.
        data.Base.RunRows.Should().ContainSingle().Which.ProductId.Should().Be(data.Preview.Id);
        finished.ErrorMessage.Should().StartWith("Left out of the run: Kids Tee")
            .And.Contain("Kids Tee · Design 1: its model photo could not be made. Ideogram could not generate");
    }

    [TestMethod]
    public async Task PrepareAsync_AutoWithScopes_StartsAProductsRunWhileAnotherProductIsStillBeingMadeReady()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true, scopes: true);
        data.AddSystemModel();
        data.QuotesCost(3.20m);
        var kids = data.AddProduct("Kids Tee");
        data.AddDesign(kids, 1, approved: false);
        // Passed through to the service, telling when the first product's runs have started.
        var previewStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scoped = new Mock<IWorkflowRunGroupService>();
        scoped.Setup(x => x.StartReadyProductAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(async (Guid groupId, Guid productId, CancellationToken token) =>
            {
                await data.Service.StartReadyProductAsync(groupId, productId, token);
                if (productId == data.Preview.Id) previewStarted.TrySetResult();
            });
        scoped.Setup(x => x.FinishPreparingAsync(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .Returns((Guid groupId, bool auto, IReadOnlyList<string> problems, CancellationToken token) =>
                data.Service.FinishPreparingAsync(groupId, auto, problems, token));
        data.Scopes!.Services[typeof(IWorkflowRunGroupService)] = scoped.Object;
        Guid[]? runsMeanwhile = null;
        string? statusMeanwhile = null;
        data.Lifestyle.Setup(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(async (Guid productId, Guid garmentId, Guid _, CancellationToken token) =>
            {
                if (productId == kids.Id)
                {
                    // The kids tee's model photo takes long: the other product does not wait for it.
                    await previewStarted.Task.WaitAsync(Soon, token);
                    runsMeanwhile = data.Base.RunRows.Select(x => x.ProductId).ToArray();
                    statusMeanwhile = data.GroupRows.Single().Status;
                }
                return data.MakePhoto(productId, garmentId);
            });
        var group = (await data.Service.StartAsync(data.AddWorkflow(data.PersonConfig(), gateMode: "auto").Id, new(4, "product-by-product"),
            TestContext.CancellationToken)).Value;

        await data.Service.PrepareAsync(group.Id, autoApprove: true, TestContext.CancellationToken).WaitAsync(Soon * 2, TestContext.CancellationToken);

        runsMeanwhile.Should().Equal(data.Preview.Id);
        // Its export may not go before the kids tee's run exists, so the group waits at Mockup Approval until then.
        statusMeanwhile.Should().Be("waiting_for_targets");
        var finished = data.GroupRows.Single();
        finished.Status.Should().Be("running");
        finished.ErrorMessage.Should().BeNull();
        data.Base.RunRows.Select(x => x.ProductId).Should().BeEquivalentTo([data.Preview.Id, kids.Id]);
        data.Base.RunRows.Select(x => x.IdempotencyKey).Should().OnlyHaveUniqueItems();
        data.Base.RunRows.Should().OnlyContain(x => x.Status == "queued");
    }

    [TestMethod]
    public async Task StartAsync_WhileTheDesignsAreBeingMade_FollowsThem()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true, scopes: true);
        var job = data.DesignJob(data.Preview);

        var result = await data.Service.StartAsync(data.AddWorkflow(gateMode: "auto").Id, new(4, "early", job.Id), TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        data.StartQueue!.Requests.Should().ContainSingle().Which.AutoApprove.Should().BeTrue();
    }

    [TestMethod]
    [DataRow("manual", true)]
    [DataRow("auto", false)]
    public async Task StartAsync_WhileTheDesignsAreBeingMade_RefusedWhenItCannotFollowThem(string gateMode, bool mockupsAllowed)
    {
        var data = new RunGroupTestData(previewApproved: false, background: true, scopes: true);
        var job = data.DesignJob(data.Preview);
        data.JobMockups.Setup(x => x.CanMakeAsDesignsFinishAsync(job.Id, WorkflowRunGroupService.MaximumTargets, It.IsAny<CancellationToken>())).ReturnsAsync(mockupsAllowed);

        var result = await data.Service.StartAsync(data.AddWorkflow(gateMode: gateMode).Id, new(4, "early", job.Id), TestContext.CancellationToken);

        result.Error.Code.Should().Be("DesignsNotReady");
        data.GroupRows.Should().BeEmpty();
    }

    [TestMethod]
    public async Task StartAsync_AgainWhileTheDesignsAreBeingMade_ReturnsTheRunThatFollowsThem()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true, scopes: true);
        var job = data.DesignJob(data.Preview);
        var workflow = data.AddWorkflow(gateMode: "auto");
        var first = await data.Service.StartAsync(workflow.Id, new(4, "one", job.Id), TestContext.CancellationToken);

        var second = await data.Service.StartAsync(workflow.Id, new(4, "two", job.Id), TestContext.CancellationToken);

        second.Value.Id.Should().Be(first.Value.Id);
        data.GroupRows.Should().ContainSingle();
    }

    [TestMethod]
    public async Task PrepareAsync_StartedWithItsDesigns_StartsAProductsRunWhileAnotherDesignIsStillBeingMade()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true, scopes: true);
        data.AddSystemModel();
        data.QuotesCost(3.20m);
        data.ModelPhotosSucceed();
        var kids = data.AddProduct("Kids Tee");
        var job = data.DesignJob(data.Preview, kids);
        var group = (await data.Service.StartAsync(data.AddWorkflow(data.PersonConfig(), gateMode: "auto").Id, new(4, "with-designs", job.Id),
            TestContext.CancellationToken)).Value;
        var preparing = data.Service.PrepareAsync(group.Id, autoApprove: true, TestContext.CancellationToken);

        data.DesignDone(job, data.Preview);
        await data.AdvanceUntilAsync(() => data.Base.RunRows.Count > 0);
        data.Base.RunRows.Should().ContainSingle().Which.ProductId.Should().Be(data.Preview.Id);
        job.Status.Should().Be("running", "the kids tee's design is still being made");
        data.GroupRows.Single().Status.Should().Be("waiting_for_targets");

        data.AddDesign(kids, 1, approved: false);
        data.DesignDone(job, kids);
        job.Status = "completed";
        await data.AdvanceUntilAsync(() => preparing.IsCompleted);
        await preparing;

        data.GroupRows.Single().Status.Should().Be("running");
        data.Base.RunRows.Select(x => x.ProductId).Should().BeEquivalentTo([data.Preview.Id, kids.Id]);
        data.Base.RunRows.Select(x => x.IdempotencyKey).Should().OnlyHaveUniqueItems();
        foreach (var product in new[] { data.Preview, kids })
        {
            data.Lifestyle.Verify(x => x.GenerateForVideoAsync(product.Id, It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
            data.Imports.Verify(x => x.ImportAsync(product.Id, It.IsAny<CancellationToken>()), Times.Once);
        }
    }

    [TestMethod]
    public async Task PrepareAsync_StartedWithItsDesigns_TriesAFailedModelPhotoOnceOnly()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true, scopes: true);
        data.AddSystemModel();
        data.QuotesCost(3.20m);
        data.Lifestyle.Setup(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<MockupResponse>(Error.Validation("Ideogram refused.")));
        var job = data.DesignJob(data.Preview);
        var group = (await data.Service.StartAsync(data.AddWorkflow(data.PersonConfig(), gateMode: "auto").Id, new(4, "photo-fails", job.Id),
            TestContext.CancellationToken)).Value;
        var preparing = data.Service.PrepareAsync(group.Id, autoApprove: true, TestContext.CancellationToken);
        data.DesignDone(job, data.Preview);
        job.Status = "completed";

        await data.AdvanceUntilAsync(() => preparing.IsCompleted);
        await preparing;

        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
        data.GroupRows.Single().ErrorMessage.Should().Contain("Ideogram refused.");
    }

    [TestMethod]
    public async Task PrepareAsync_StartedWithItsDesigns_MockupsRefusedMeanwhile_StartsThemOnceTheDesignsAreDone()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true, scopes: true);
        var job = data.DesignJob(data.Preview);
        data.JobMockups.Setup(x => x.GenerateForFinishedDesignsAsync(job.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<GenerateAllMockupsResultDto>(Error.Validation("Not now.")));
        var group = (await data.Service.StartAsync(data.AddWorkflow(gateMode: "auto").Id, new(4, "refused", job.Id), TestContext.CancellationToken)).Value;
        var preparing = data.Service.PrepareAsync(group.Id, autoApprove: true, TestContext.CancellationToken);
        data.DesignDone(job, data.Preview);
        job.Status = "completed";

        await data.AdvanceUntilAsync(() => preparing.IsCompleted);
        await preparing;

        data.GroupRows.Single().Status.Should().Be("running");
        data.Base.RunRows.Should().ContainSingle();
    }

    [TestMethod]
    public async Task PrepareAsync_StoppedWhileTheDesignsAreBeingMade_MakesNothingMore()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true, scopes: true);
        data.AddSystemModel();
        var job = data.DesignJob(data.Preview);
        var group = (await data.Service.StartAsync(data.AddWorkflow(data.PersonConfig(), gateMode: "auto").Id, new(4, "stopped", job.Id),
            TestContext.CancellationToken)).Value;
        var preparing = data.Service.PrepareAsync(group.Id, autoApprove: true, TestContext.CancellationToken);
        (await data.Service.CancelAsync(group.Id, new(1), TestContext.CancellationToken)).IsSuccess.Should().BeTrue();
        data.DesignDone(job, data.Preview);

        await data.AdvanceUntilAsync(() => preparing.IsCompleted);
        await preparing;

        data.GroupRows.Single().Status.Should().Be("cancelled");
        data.Base.RunRows.Should().BeEmpty();
        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task PrepareAsync_NoDesignCouldBeMade_WaitsAndSaysWhyInsteadOfRunningOnOlderMockups()
    {
        var data = new RunGroupTestData(previewApproved: true, background: true, scopes: true);
        var job = data.DesignJob(data.Preview);
        var group = (await data.Service.StartAsync(data.AddWorkflow(gateMode: "auto").Id, new(4, "failed", job.Id), TestContext.CancellationToken)).Value;
        var preparing = data.Service.PrepareAsync(group.Id, autoApprove: true, TestContext.CancellationToken);
        data.DesignDone(job, data.Preview, "failed");
        job.Status = "failed";

        await data.AdvanceUntilAsync(() => preparing.IsCompleted);
        await preparing;

        data.Base.RunRows.Should().BeEmpty();
        data.GroupRows.Single().Status.Should().Be("waiting_for_targets");
        data.GroupRows.Single().ErrorMessage.Should().Contain("None of the designs could be made");
        data.StartQueue!.IsPending(group.Id).Should().BeFalse();
    }

    [TestMethod]
    public async Task ConfirmAsync_WhileTheDesignsAreBeingMade_IsRefusedSoNoProductIsLeftOut()
    {
        var data = new RunGroupTestData(background: true, scopes: true);
        var job = data.DesignJob(data.Preview, data.AddProduct("Kids Tee"));
        var group = (await data.Service.StartAsync(data.AddWorkflow(gateMode: "auto").Id, new(4, "continue", job.Id), TestContext.CancellationToken)).Value;

        var result = await data.Service.ConfirmAsync(group.Id, new(1), TestContext.CancellationToken);

        result.Error.Code.Should().Be("DesignsNotReady");
        data.Base.RunRows.Should().BeEmpty();
    }

    [TestMethod]
    public async Task PrepareAsync_AutoWithMoreDesignsThanOneRunMakes_StartsNoneOfThemAndSaysWhy()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true, scopes: true);
        for (var index = 0; index < WorkflowRunGroupService.MaximumTargets; index++)
            data.AddDesign(data.AddProduct($"Tee {index}"), 1, approved: false);
        var group = (await data.Service.StartAsync(data.AddWorkflow(gateMode: "auto").Id, new(4, "too-many"), TestContext.CancellationToken)).Value;

        await data.Service.PrepareAsync(group.Id, autoApprove: true, TestContext.CancellationToken);

        // As when every product was made ready first: none of them starts, rather than the first ten ready.
        data.Base.RunRows.Should().BeEmpty();
        data.GroupRows.Single().Status.Should().Be("waiting_for_targets");
        data.GroupRows.Single().ErrorMessage.Should().Contain("at most");
    }

    [TestMethod]
    public async Task ConfirmAsync_SomeProductsStartedOnTheirOwn_StartsOnlyTheOthersAndTheGroupGoesOn()
    {
        var data = new RunGroupTestData();
        var kids = data.AddProduct("Kids Tee");
        data.AddDesign(kids, 1, approved: true);
        var group = await data.StartAsync();
        await data.Service.StartReadyProductAsync(group.Id, data.Preview.Id, TestContext.CancellationToken);
        data.Base.RunRows.Should().ContainSingle().Which.ProductId.Should().Be(data.Preview.Id);
        data.GroupRows.Single().Status.Should().Be("waiting_for_targets");

        // The API restarted before the kids tee started: Continue starts it, and only it.
        var result = await data.Service.ConfirmAsync(group.Id, new(data.GroupRows.Single().Revision), TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        data.Base.RunRows.Select(x => x.ProductId).Should().BeEquivalentTo([data.Preview.Id, kids.Id]);
        data.Base.RunRows.Select(x => x.IdempotencyKey).Should().OnlyHaveUniqueItems();
        result.Value.Status.Should().Be("running");
        result.Value.Targets.Should().HaveCount(2).And.OnlyContain(x => x.RunId != null);
    }

    [TestMethod]
    public async Task ExportOfARunWhoseGroupIsStillStartingItsRuns_WaitsUntilTheGroupGoesOn()
    {
        var data = new RunGroupTestData();
        var (group, first, second) = await GroupAtReviewAsync(data, "approved", "approved");
        foreach (var run in new[] { first, second })
        {
            data.Base.NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == "review-video").Status = "succeeded";
            run.Status = "running";
        }
        group.Status = "waiting_for_targets";

        await data.Base.Runtime.AdvanceAsync(first, TestContext.CancellationToken);

        // Another product's run may still be added: the package is not made yet.
        data.Base.JobRows.Should().NotContain(x => x.Kind == "export_zip");
        data.Base.NodeRows.Single(x => x.WorkflowRunId == first.Id && x.NodeType == "export-zip").Status.Should().Be("pending");

        group.Status = "running";
        await data.Base.Runtime.AdvanceAsync(first, TestContext.CancellationToken);

        data.Base.JobRows.Should().ContainSingle(x => x.Kind == "export_zip").Which.WorkflowRunId.Should().Be(first.Id);
    }

    [TestMethod]
    public async Task PrepareAsync_WithScopes_MakesTheModelPhotosOfSeveralDesignsAtTheSameTime()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true, scopes: true);
        data.AddSystemModel();
        foreach (var name in new[] { "Kids Tee", "Vintage Tee" }) data.AddDesign(data.AddProduct(name), 0, approved: false);
        var gate = new object();
        var running = 0;
        var peak = 0;
        var allIn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        data.Lifestyle.Setup(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(async (Guid productId, Guid garmentId, Guid _, CancellationToken token) =>
            {
                lock (gate) { peak = Math.Max(peak, ++running); if (running == 3) allIn.TrySetResult(); }
                await allIn.Task.WaitAsync(Soon, token);
                lock (gate) running--;
                return data.MakePhoto(productId, garmentId);
            });
        var group = (await data.Service.StartAsync(data.AddWorkflow(data.PersonConfig()).Id, new(4, "three-designs"), TestContext.CancellationToken)).Value;

        await data.Service.PrepareAsync(group.Id, autoApprove: false, TestContext.CancellationToken).WaitAsync(Soon * 2, TestContext.CancellationToken);

        // One design after another made the seller wait about 30 s for each; now the three are made together.
        peak.Should().Be(3);
        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
        data.GroupRows.Single().ErrorMessage.Should().BeNull();
    }

    [TestMethod]
    public async Task PrepareAsync_WithScopes_DesignWhoseMockupsAreNotStoredYet_IsDressedFromItsCompositeLink()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true, scopes: true);
        data.AddSystemModel();
        data.ModelPhotosSucceed();
        var (_, kidsMockups) = data.AddDesign(data.AddProduct("Kids Tee"), 0, approved: false);
        foreach (var mockup in kidsMockups)
        {
            mockup.ContentHash = null;
            mockup.MockupImageUrl = $"https://res.cloudinary.com/demo/image/upload/l_design/{mockup.Id:N}.png";
        }
        var group = (await data.Service.StartAsync(data.AddWorkflow(data.PersonConfig()).Id, new(4, "unstored"), TestContext.CancellationToken)).Value;

        await data.Service.PrepareAsync(group.Id, autoApprove: false, TestContext.CancellationToken);

        // Its photo does not wait for the mock-ups to be stored: the composite link is worn.
        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(kidsMockups[0].ProductId, kidsMockups[0].Id, It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
        data.Imports.Verify(x => x.ImportAsync(kidsMockups[0].ProductId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task GetAsync_ManualApprovalWhileTheModelPhotosAreMade_ShowsThemPendingThenReadyOneByOne()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true);
        data.AddSystemModel();
        data.ModelPhotosSucceed();
        var workflow = data.AddWorkflow(data.PersonConfig());

        var started = (await data.Service.StartAsync(workflow.Id, new(4, "manual-photos"), default)).Value;

        // The mock-ups are there to review at once; the design's card stands in for the photo that is still being made.
        started.Preparing.Should().BeTrue();
        started.Targets.Should().ContainSingle().Which.ModelPhoto.Should().Be(ModelPhotoStates.Pending);
        started.Targets[0].MockupCount.Should().Be(2);

        await data.Service.PrepareAsync(started.Id, autoApprove: false, default);

        var made = (await data.Service.GetAsync(started.Id, default)).Value;
        made.Preparing.Should().BeFalse();
        made.Targets.Should().ContainSingle().Which.ModelPhoto.Should().Be(ModelPhotoStates.Ready);
        made.Targets[0].MockupCount.Should().Be(3);
        made.Status.Should().Be("waiting_for_targets");
        // Told when the photo was made, so the card is swapped without waiting for the rest of the run.
        data.Notifier.Verify(x => x.GroupChangedAsync(started.Id, It.IsAny<CancellationToken>()), Times.AtLeast(2));
    }

    [TestMethod]
    public async Task GetAsync_ModelPhotoNothingIsMaking_IsMissingSoContinueTriesAgain()
    {
        var data = new RunGroupTestData(previewApproved: false);
        data.AddSystemModel();
        data.Lifestyle
            .Setup(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<MockupResponse>(Error.Failure("Ideogram.Busy", "Ideogram is busy.")));
        var started = (await data.Service.StartAsync(data.AddWorkflow(data.PersonConfig()).Id, new(4, "busy-photo"), default)).Value;

        started.Preparing.Should().BeFalse();
        started.Targets.Should().ContainSingle().Which.ModelPhoto.Should().Be(ModelPhotoStates.Missing);
    }

    [TestMethod]
    public async Task GetAsync_ScenesWithoutAPerson_HaveNoModelPhotoToWaitFor()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true);
        var started = (await data.Service.StartAsync(data.AddWorkflow(data.AiConfig()).Id, new(4, "no-person"), default)).Value;

        started.Targets.Should().ContainSingle().Which.ModelPhoto.Should().BeNull();
    }

    [TestMethod]
    public async Task StartAsync_ModelPhotoChosenOnApplyMockup_DressesItInEachDesignOnce()
    {
        var data = new RunGroupTestData(previewApproved: false);
        var mine = data.AddOwnModel();
        data.ModelPhotosSucceed();
        var other = data.AddProduct("Birth Month Blooms");
        var (_, otherMockups) = data.AddDesign(other, 1, approved: false);
        // The video shows no person: the photos are made because Apply mock-up asks for them.
        var workflow = data.AddWorkflow();
        RunGroupTestData.ChooseModelPhotos(workflow, new Dictionary<string, Guid> { ["tshirt"] = mine.Id });

        var started = await data.Service.StartAsync(workflow.Id, new(4, "chosen-photo"), default);

        started.IsSuccess.Should().BeTrue(started.IsFailure ? started.Error.Message : null);
        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(data.Preview.Id, data.PreviewMockups[0].Id, mine.Id, It.IsAny<CancellationToken>()), Times.Once);
        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(other.Id, otherMockups[0].Id, mine.Id, It.IsAny<CancellationToken>()), Times.Once);
        started.Value.Targets.Should().HaveCount(2).And.OnlyContain(x => x.ModelPhoto == ModelPhotoStates.Ready);
        started.Value.Notice.Should().BeNull();

        // Continue finds every design photographed: nothing is paid for twice.
        await data.Service.ConfirmAsync(started.Value.Id, new(1), default);
        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [TestMethod]
    public async Task StartAsync_ModelPhotoChosenForAnotherProductType_LeavesTheDesignWithoutOne()
    {
        var data = new RunGroupTestData(previewApproved: false);
        var mine = data.AddOwnModel();
        data.ModelPhotosSucceed();
        var mug = data.AddProduct("Mug");
        mug.ProductType = "mug";
        data.AddDesign(mug, 1, approved: false);
        var workflow = data.AddWorkflow();
        RunGroupTestData.ChooseModelPhotos(workflow, new Dictionary<string, Guid> { ["tshirt"] = mine.Id });

        var started = (await data.Service.StartAsync(workflow.Id, new(4, "tshirt-only"), default)).Value;

        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(mug.Id, It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        started.Targets.Single(x => x.ProductId == mug.Id).ModelPhoto.Should().BeNull();
        started.Targets.Single(x => x.ProductId == data.Preview.Id).ModelPhoto.Should().Be(ModelPhotoStates.Ready);
    }

    [TestMethod]
    public async Task StartAsync_ModelPhotoChosenForAMug_MakesNoneAndSaysNothing()
    {
        var data = new RunGroupTestData(previewApproved: false);
        var mine = data.AddOwnModel();
        data.ModelPhotosSucceed();
        data.Preview.ProductType = "mug";
        var workflow = data.AddWorkflow();
        RunGroupTestData.ChooseModelPhotos(workflow, new Dictionary<string, Guid> { ["mug"] = mine.Id });

        var started = (await data.Service.StartAsync(workflow.Id, new(4, "mug-photo"), TestContext.CancellationToken)).Value;

        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        started.Targets.Should().ContainSingle().Which.ModelPhoto.Should().BeNull();
        started.Notice.Should().BeNull();
    }

    [TestMethod]
    public async Task StartAsync_ScenesWithAPersonOfAToteBag_DressesTheSystemsTshirtModel()
    {
        var data = new RunGroupTestData(previewApproved: false);
        var model = data.AddSystemModel();
        data.ModelPhotosSucceed();
        data.Preview.ProductType = "tote_bag";
        var workflow = data.AddWorkflow(data.PersonConfig());

        (await data.Service.StartAsync(workflow.Id, new(4, "tote-person"), TestContext.CancellationToken)).IsSuccess.Should().BeTrue();

        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(data.Preview.Id, data.PreviewMockups[0].Id, model.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task StartAsync_ModelPhotoChosenWithoutAVideo_IsMadeForTheMockupApproval()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true);
        var mine = data.AddOwnModel();
        data.ModelPhotosSucceed();
        var workflow = data.AddWorkflow();
        workflow.Definition = WorkflowJson.Write(WorkflowTestData.PublishWithoutVideoDefinition(data.Preview));
        RunGroupTestData.ChooseModelPhotos(workflow, new Dictionary<string, Guid> { ["tshirt"] = mine.Id });

        var started = (await data.Service.StartAsync(workflow.Id, new(4, "no-video-photo"), default)).Value;
        started.Targets.Should().ContainSingle().Which.ModelPhoto.Should().Be(ModelPhotoStates.Pending);

        await data.Service.PrepareAsync(started.Id, autoApprove: false, default);

        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(data.Preview.Id, data.PreviewMockups[0].Id, mine.Id, It.IsAny<CancellationToken>()), Times.Once);
        (await data.Service.GetAsync(started.Id, default)).Value.Targets.Should().ContainSingle().Which.ModelPhoto.Should().Be(ModelPhotoStates.Ready);
    }

    [TestMethod]
    public async Task StartAsync_ScenesWithAPersonAndAChosenModelPhoto_DressesTheChosenOne()
    {
        var data = new RunGroupTestData(previewApproved: false);
        data.AddSystemModel();
        var mine = data.AddOwnModel();
        data.ModelPhotosSucceed();
        var workflow = data.AddWorkflow(data.PersonConfig());
        RunGroupTestData.ChooseModelPhotos(workflow, new Dictionary<string, Guid> { ["tshirt"] = mine.Id });

        (await data.Service.StartAsync(workflow.Id, new(4, "person-chosen"), default)).IsSuccess.Should().BeTrue();

        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(data.Preview.Id, It.IsAny<Guid>(), mine.Id, It.IsAny<CancellationToken>()), Times.Once);
        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task StartAsync_ModelPhotoChosenOnAPlanWithoutLifestyleImages_IsRefusedBeforeAnythingStarts()
    {
        var data = new RunGroupTestData(previewApproved: false, entitlements: TestEntitlements.Plan());
        var mine = data.AddOwnModel();
        var workflow = data.AddWorkflow();
        workflow.Definition = WorkflowJson.Write(WorkflowTestData.PublishWithoutVideoDefinition(data.Preview));
        RunGroupTestData.ChooseModelPhotos(workflow, new Dictionary<string, Guid> { ["tshirt"] = mine.Id });

        var started = await data.Service.StartAsync(workflow.Id, new(4, "locked"), default);

        started.IsFailure.Should().BeTrue();
        data.GroupRows.Should().BeEmpty();
        data.Lifestyle.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task StartAsync_ChosenModelPhotoNoLongerAvailable_IsRefusedBeforeAnythingStarts()
    {
        var data = new RunGroupTestData(previewApproved: false);
        var gone = data.AddOwnModel();
        gone.IsActive = false;
        var someoneElses = data.AddSystemModel("Theirs");
        someoneElses.UserId = Guid.NewGuid();
        var workflow = data.AddWorkflow();

        foreach (var id in new[] { gone.Id, someoneElses.Id })
        {
            RunGroupTestData.ChooseModelPhotos(workflow, new Dictionary<string, Guid> { ["tshirt"] = id });
            var started = await data.Service.StartAsync(workflow.Id, new(4, $"gone-{id}"), default);

            started.IsFailure.Should().BeTrue();
            started.Error.Message.Should().Contain("no longer available");
        }
        data.GroupRows.Should().BeEmpty();
    }

    [TestMethod]
    public async Task StartAsync_ModelPhotoChoiceWithoutAPhoto_IsInvalid()
    {
        var data = new RunGroupTestData(previewApproved: false);
        var workflow = data.AddWorkflow();
        RunGroupTestData.ChooseModelPhotos(workflow, new Dictionary<string, Guid> { ["tshirt"] = Guid.Empty });

        var started = await data.Service.StartAsync(workflow.Id, new(4, "empty-choice"), default);

        started.IsFailure.Should().BeTrue();
        started.Error.Type.Should().Be(ErrorType.Validation);
        data.GroupRows.Should().BeEmpty();
    }

    [TestMethod]
    public async Task ConfirmAsync_WhileTheBackgroundIsMakingTheModelPhotos_DoesNotAskTheImageProviderAgain()
    {
        var data = new RunGroupTestData(background: true);
        data.AddSystemModel();
        data.ModelPhotosSucceed();
        var started = (await data.Service.StartAsync(data.AddWorkflow(data.PersonConfig()).Id, new(4, "double"), default)).Value;

        await data.Service.ConfirmAsync(started.Id, new(started.Revision), default);

        // A second attempt for a photo the worker is making would be paid twice.
        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task PrepareAsync_GroupCancelledMeanwhile_MakesNothing()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true);
        data.AddSystemModel();
        data.ModelPhotosSucceed();
        var workflow = data.AddWorkflow(data.PersonConfig(), gateMode: "auto");
        var group = (await data.Service.StartAsync(workflow.Id, new(4, "cancelled"), default)).Value;
        data.GroupRows.Single().Status = "cancelled";

        await data.Service.PrepareAsync(group.Id, autoApprove: true, default);

        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        data.Base.RunRows.Should().BeEmpty();
    }

    [TestMethod]
    public async Task StartAsync_ManualMockupApproval_WaitsForTheSeller()
    {
        var data = new RunGroupTestData(previewApproved: false);

        var group = await data.StartAsync();

        group.Status.Should().Be("waiting_for_targets");
        data.PreviewMockups.Should().OnlyContain(x => x.ApprovalStatus == "pending");
    }

    [TestMethod]
    public async Task CancelAsync_ConfirmedGroup_CancelsEveryUnfinishedRun()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        await data.Service.ConfirmAsync(group.Id, new(1), default);

        var result = await data.Service.CancelAsync(group.Id, new(2), default);

        result.Value.Status.Should().Be("cancelled");
        data.Base.RunRows.Should().OnlyContain(run => run.Status == "cancelled");
    }

    [TestMethod]
    public async Task PlannerAdvanceNextAsync_QueuedRun_PlansItAsTheOwnerAndQueuesTheRender()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        await data.Service.ConfirmAsync(group.Id, new(1), default);
        Guid? actingAs = null;

        var advanced = await data.GroupPlanner.AdvanceNextAsync(owner => actingAs = owner, default);

        advanced.Should().BeTrue();
        actingAs.Should().Be(WorkflowTestData.Owner);
        var run = data.Base.RunRows.Single();
        run.Status.Should().Be("running");
        data.Base.JobRows.Should().ContainSingle(job => job.WorkflowRunId == run.Id && job.Kind == "render");
        (await data.GroupPlanner.AdvanceNextAsync(_ => { }, default)).Should().BeFalse();
    }

    private static WorkflowNodeRun Step(RunGroupTestData data, WorkflowRun run, string type) =>
        data.Base.NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == type);

    private static WorkflowNodeRun AddPrintifyStep(RunGroupTestData data, WorkflowRun run)
    {
        var step = new WorkflowNodeRun { Id = Guid.NewGuid(), WorkflowRunId = run.Id, NodeId = "printify", NodeType = "publish-printify",
            Status = "pending", Attempt = 1, InputSnapshot = "{}", OutputSnapshot = "{}", CreatedAt = WorkflowTestData.Now.UtcDateTime,
            UpdatedAt = WorkflowTestData.Now.UtcDateTime };
        data.Base.NodeRows.Add(step);
        return step;
    }

    /// <summary>A confirmed group with AI scenes: one child run, queued for the planner.</summary>
    private static async Task<(RunGroupTestData Data, WorkflowRun Run)> QueuedAiRunAsync()
    {
        var data = new RunGroupTestData();
        data.QuotesCost(3.20m);
        var group = (await data.Service.StartAsync(data.AddWorkflow(data.AiConfig()).Id, new(4, "ai"), default)).Value;
        (await data.Service.ConfirmAsync(group.Id, new(group.Revision), default)).IsSuccess.Should().BeTrue();
        return (data, data.Base.RunRows.Single());
    }

    [TestMethod]
    public async Task PlannerClaimNextAsync_AiScenes_ShowsTheVideoWorkingAtOnceAndLeavesThePromptsForLater()
    {
        var (data, run) = await QueuedAiRunAsync();
        var printify = AddPrintifyStep(data, run);

        var claim = await data.GroupPlanner.ClaimNextAsync(_ => { }, default);

        claim.Should().Be(new GroupRunClaim(run.Id, WorkflowTestData.Owner, PreparesPrompts: true, WritesListing: false));
        // No longer grey on the canvas: the run and its video step are working, while nothing has asked Gemini yet.
        run.Status.Should().Be("running");
        var generate = Step(data, run, "generate-video");
        (generate.Status, generate.Stage).Should().Be(("running", WorkflowRuntime.PreparingPromptsStage));
        data.Base.JobRows.Should().NotContain(job => job.WorkflowRunId == run.Id);
        // Push to Printify does not wait for the video.
        printify.Status.Should().Be("running");
        (await data.GroupPlanner.ClaimNextAsync(_ => { }, default)).Should().BeNull("a run being prepared is not taken twice");
    }

    [TestMethod]
    public async Task PlannerPreparePromptsAsync_PromptsWritten_KeepsThemAndSendsTheClips()
    {
        var (data, run) = await QueuedAiRunAsync();
        var claim = (await data.GroupPlanner.ClaimNextAsync(_ => { }, default))!;

        await data.GroupPlanner.PreparePromptsAsync(claim, _ => { }, default);

        data.Base.JobRows.Should().ContainSingle(job => job.WorkflowRunId == run.Id && job.Kind == "render");
        var generate = Step(data, run, "generate-video");
        generate.Stage.Should().NotBe(WorkflowRuntime.PreparingPromptsStage);
        WorkflowJson.Read<VideoPointer>(generate.OutputSnapshot).VideoId.Should().NotBeEmpty();
        run.Status.Should().Be("running");
    }

    [TestMethod]
    public async Task PlannerPreparePromptsAsync_RunCancelledMeanwhile_SendsNothing()
    {
        var (data, run) = await QueuedAiRunAsync();
        var claim = (await data.GroupPlanner.ClaimNextAsync(_ => { }, default))!;
        run.Status = "cancelled";

        await data.GroupPlanner.PreparePromptsAsync(claim, _ => { }, default);

        data.Base.JobRows.Should().NotContain(job => job.WorkflowRunId == run.Id);
        run.Status.Should().Be("cancelled");
    }

    [TestMethod]
    public async Task PlannerClaimNextAsync_StandardScenes_QueuesTheRenderAtOnceAsBefore()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        await data.Service.ConfirmAsync(group.Id, new(1), default);

        var claim = await data.GroupPlanner.ClaimNextAsync(_ => { }, default);

        claim!.PreparesPrompts.Should().BeFalse();
        data.Base.JobRows.Should().ContainSingle(job => job.Kind == "render");
    }

    [TestMethod]
    public async Task GetAsync_DesignWritingItsListing_ReportsTheListingStepForTheCanvas()
    {
        var data = new RunGroupTestData();
        data.Base.ListingSucceeds();
        var group = await data.StartAsync();
        await data.Service.ConfirmAsync(group.Id, new(1), default);
        var run = data.Base.RunRows.Single();
        data.Base.AddListingStep(run);
        var claim = (await data.GroupPlanner.ClaimNextAsync(_ => { }, default))!;

        var writing = (await data.Service.GetAsync(group.Id, default)).Value.Targets.Single().Listing;
        await data.GroupPlanner.WriteListingAsync(claim, _ => { }, default);
        var written = (await data.Service.GetAsync(group.Id, default)).Value.Targets.Single().Listing;

        writing.Should().NotBeNull();
        (writing!.Status, writing.Stage).Should().Be(("running", WorkflowRuntime.WritingListingStage));
        written!.Status.Should().Be("succeeded");
    }

    [TestMethod]
    public async Task PlannerWriteListingAsync_RunWithAVideo_SendsTheVideoFirstAndHoldsPrintifyUntilTheListingIsWritten()
    {
        var data = new RunGroupTestData();
        data.Base.ListingSucceeds();
        var group = await data.StartAsync();
        await data.Service.ConfirmAsync(group.Id, new(1), default);
        var run = data.Base.RunRows.Single();
        var listing = data.Base.AddListingStep(run);
        var printify = AddPrintifyStep(data, run);

        var claim = (await data.GroupPlanner.ClaimNextAsync(_ => { }, default))!;

        // The video went ahead; the listing waits its turn, and so does Printify, which takes its title and description.
        claim.WritesListing.Should().BeTrue();
        data.Base.JobRows.Should().ContainSingle(job => job.Kind == "render");
        (listing.Status, listing.Stage).Should().Be(("running", WorkflowRuntime.WritingListingStage));
        printify.Status.Should().Be("pending");
        data.Base.ListingContent.Verify(x => x.GetOrGenerateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>(),
            It.IsAny<APCS.Application.Features.ListingContent.Common.IListingGenerationObserver?>()), Times.Never);

        Guid? actingAs = null;
        await data.GroupPlanner.WriteListingAsync(claim, owner => actingAs = owner, default);

        actingAs.Should().Be(WorkflowTestData.Owner);
        listing.Status.Should().Be("succeeded");
        printify.Status.Should().Be("running");
    }

    [TestMethod]
    [DataRow("waiting_for_review")]
    [DataRow("waiting_for_input")]
    public async Task PlannerWriteListingAsync_RunWaitsForTheSeller_StartsPrintifyWithoutAdvancingTheVideo(string waiting)
    {
        var data = new RunGroupTestData();
        data.Base.ListingSucceeds();
        var group = await data.StartAsync();
        await data.Service.ConfirmAsync(group.Id, new(1), default);
        var run = data.Base.RunRows.Single();
        data.Base.AddListingStep(run);
        var printify = AddPrintifyStep(data, run);
        var claim = (await data.GroupPlanner.ClaimNextAsync(_ => { }, default))!;
        // The video went on to wait for the seller before the listing was written: with the final render deferred (the
        // default), Standard scenes end Generate Video at once.
        run.Status = waiting;
        var review = Step(data, run, "review-video");
        var reviewStatus = review.Status;

        await data.GroupPlanner.WriteListingAsync(claim, _ => { }, default);

        printify.Status.Should().Be("running", "Push to Printify waited only for the listing, not for the video");
        run.Status.Should().Be(waiting);
        review.Status.Should().Be(reviewStatus);
    }

    [TestMethod]
    [DataRow(false, true)]
    [DataRow(true, true)]
    [DataRow(false, false)]
    [DataRow(true, false)]
    public async Task PlannerWriteListingAsync_VideoFails_RecordsTheIndependentListingResult(bool failsBeforeWriting, bool listingSucceeds)
    {
        var (data, run) = await QueuedAiRunAsync();
        var listing = data.Base.AddListingStep(run);
        var printify = AddPrintifyStep(data, run);
        var claim = (await data.GroupPlanner.ClaimNextAsync(_ => { }, default))!;
        await data.GroupPlanner.PreparePromptsAsync(claim, _ => { }, default);
        var video = Step(data, run, "generate-video");
        var response = new APCS.Application.Features.ListingContent.Dtos.ListingContentResponseDto(
            run.ProductId, Guid.NewGuid(), "Saved listing for this design", "Saved description", [], 3, "text-model", WorkflowTestData.Now.UtcDateTime);
        if (failsBeforeWriting) await data.Base.Runtime.FailAsync(run, video.Id, "Video failed independently", default);
        data.Base.ListingContent.Setup(x => x.GetOrGenerateAsync(run.ProductId, It.IsAny<CancellationToken>(),
            It.IsAny<APCS.Application.Features.ListingContent.Common.IListingGenerationObserver?>()))
            .Returns(async () =>
            {
                if (!failsBeforeWriting) await data.Base.Runtime.FailAsync(run, video.Id, "Video failed independently", default);
                return listingSucceeds ? Result.Success(response)
                    : Result.Failure<APCS.Application.Features.ListingContent.Dtos.ListingContentResponseDto>(Error.Failure("ListingFailed", "Listing provider failed"));
            });
        var notifier = new Mock<IWorkflowRunNotifier>();
        var planner = new RunGroupPlanner(data.Base.State.Object, data.Base.Unit.Object, data.Base.Runtime, data.Base.Time, notifier.Object);
        var jobId = data.Base.JobRows.Single().Id;

        await planner.WriteListingAsync(claim, _ => { }, default);

        listing.Status.Should().Be(listingSucceeds ? "succeeded" : "failed");
        listing.Stage.Should().Be(listingSucceeds ? "Generated" : null);
        listing.Progress.Should().Be(listingSucceeds ? 100 : 0);
        if (listingSucceeds)
            WorkflowJson.Read<APCS.Application.Features.ListingContent.Dtos.ListingContentResponseDto>(listing.OutputSnapshot).Should().BeEquivalentTo(response);
        else listing.ErrorMessage.Should().Be("Listing provider failed");
        run.Status.Should().Be("failed");
        run.ErrorMessage.Should().Be("Video failed independently");
        video.Status.Should().Be("failed");
        printify.Status.Should().Be("pending");
        Step(data, run, "export-zip").Status.Should().Be("pending");
        data.Base.JobRows.Should().ContainSingle().Which.Id.Should().Be(jobId);
        notifier.Verify(x => x.RunChangedAsync(run, It.IsAny<CancellationToken>()), Times.Once);
        data.Base.ListingContent.Verify(x => x.GetOrGenerateAsync(run.ProductId, It.IsAny<CancellationToken>(),
            It.IsAny<APCS.Application.Features.ListingContent.Common.IListingGenerationObserver?>()), Times.Once);
        var target = (await data.Service.GetAsync(run.RunGroupId!.Value, default)).Value.Targets.Single();
        target.Listing!.Status.Should().Be(listing.Status);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task PlannerWriteListingAsync_ExplicitCancel_DoesNotOverwriteTheStoppedListing(bool cancelsDuringWriting)
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        await data.Service.ConfirmAsync(group.Id, new(group.Revision), default);
        var run = data.Base.RunRows.Single();
        var listing = data.Base.AddListingStep(run);
        var claim = (await data.GroupPlanner.ClaimNextAsync(_ => { }, default))!;
        if (cancelsDuringWriting)
            data.Base.ListingContent.Setup(x => x.GetOrGenerateAsync(run.ProductId, It.IsAny<CancellationToken>(),
                It.IsAny<APCS.Application.Features.ListingContent.Common.IListingGenerationObserver?>()))
                .Returns(async () =>
                {
                    await data.Service.CancelAsync(group.Id, new(data.GroupRows.Single().Revision), default);
                    return Result.Success(new APCS.Application.Features.ListingContent.Dtos.ListingContentResponseDto(
                        run.ProductId, Guid.NewGuid(), "Late listing", "Late content", [], 1, "text-model", WorkflowTestData.Now.UtcDateTime));
                });
        else await data.Service.CancelAsync(group.Id, new(data.GroupRows.Single().Revision), default);

        await data.GroupPlanner.WriteListingAsync(claim, _ => { }, default);

        run.Status.Should().Be("cancelled");
        listing.Status.Should().Be("cancelled");
        listing.OutputSnapshot.Should().Be("{}");
        data.Base.ListingContent.Verify(x => x.GetOrGenerateAsync(run.ProductId, It.IsAny<CancellationToken>(),
            It.IsAny<APCS.Application.Features.ListingContent.Common.IListingGenerationObserver?>()), cancelsDuringWriting ? Times.Once() : Times.Never());
    }

    [TestMethod]
    public async Task PlannerAdvanceNextAsync_AiScenesAndAListing_DoesEveryPartInOneGo()
    {
        var (data, run) = await QueuedAiRunAsync();
        data.Base.ListingSucceeds();
        data.Base.AddListingStep(run);

        (await data.GroupPlanner.AdvanceNextAsync(_ => { }, default)).Should().BeTrue();

        data.Base.JobRows.Should().ContainSingle(job => job.WorkflowRunId == run.Id && job.Kind == "render");
        Step(data, run, "generate-listing").Status.Should().Be("succeeded");
    }

    [TestMethod]
    public async Task RerenderOfAChildRun_SettingsOfThePreviewProduct_AreRewrittenForItsDesign()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        var other = data.AddProduct("Other");
        var (_, mockups) = data.AddDesign(other, 0, approved: true);
        await data.Service.ConfirmAsync(group.Id, new(1), default);
        var run = data.Base.RunRows.Single(x => x.ProductId == other.Id);
        run.Status = "failed";

        var result = await data.RunService.ActionAsync(run.Id, new(run.Revision, "retry", Config: data.SharedConfig()), default);

        result.IsSuccess.Should().BeTrue();
        var generate = WorkflowJson.Read<GenerateVideoConfig>(data.Base.NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == "generate-video").InputSnapshot);
        generate.AiScenes!.Select(x => x.MockupId).Should().Equal(mockups[0].Id, mockups[1].Id);
    }

    [TestMethod]
    public async Task StartAsync_ScenesWithAPerson_IdeogramMakesOneModelPhotoPerDesignFromItsHeroAndTheSystemModel()
    {
        var data = new RunGroupTestData();
        var model = data.AddSystemModel();
        data.ModelPhotosSucceed();
        var workflow = data.AddWorkflow(data.PersonConfig());

        (await data.Service.StartAsync(workflow.Id, new(4, "person"), default)).IsSuccess.Should().BeTrue();

        // Both scenes show a person; one image is made and both use it.
        data.PersonConfig().AiScenes.Should().HaveCountGreaterThan(1);
        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(data.Preview.Id, data.PreviewMockups[0].Id, model.Id, It.IsAny<CancellationToken>()), Times.Once);
        data.Base.AssetRows.Should().ContainSingle(x => x.Role == ModelPhotoMockupService.Role).Which.ApprovalStatus.Should().Be("pending");
    }

    [TestMethod]
    public async Task StartAsync_ScenesWithAPerson_MakeTheModelPhotoWithoutASecondConfirmation()
    {
        var data = new RunGroupTestData();
        data.AddSystemModel();
        data.ModelPhotosSucceed();

        // The model photo is in the cost shown when the seller pressed Run: nothing else has to be sent for it.
        (await data.Service.StartAsync(data.AddWorkflow(data.PersonConfig()).Id, new(4, "shown-at-run"), default)).IsSuccess.Should().BeTrue();

        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task StartAsync_ModelPhotoThatCannotBeMade_SaysWhyAndContinueTriesAgain()
    {
        var data = new RunGroupTestData();
        data.AddSystemModel();
        data.Lifestyle
            .Setup(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<MockupResponse>(Error.Failure("Ideogram.Busy", "Ideogram is busy.")));
        var group = (await data.Service.StartAsync(data.AddWorkflow(data.PersonConfig()).Id, new(4, "busy"), default)).Value;

        group.Notice.Should().Contain("DAVIES T-Shirt").And.Contain("Ideogram is busy.");

        data.ModelPhotosSucceed();
        await data.Service.ConfirmAsync(group.Id, new(group.Revision), default);

        data.Base.AssetRows.Should().ContainSingle(x => x.Role == ModelPhotoMockupService.Role);
    }

    [TestMethod]
    public async Task StartAsync_ScenesWithoutAPerson_MakeNoModelPhoto()
    {
        var data = new RunGroupTestData();
        data.AddSystemModel();
        data.ModelPhotosSucceed();

        (await data.Service.StartAsync(data.AddWorkflow(data.AiConfig()).Id, new(4, "ai"), default)).IsSuccess.Should().BeTrue();

        data.Lifestyle.Verify(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task StartAsync_DesignWithAModelPhotoAlready_GetsNoSecondOne()
    {
        var data = new RunGroupTestData();
        data.AddSystemModel();
        data.ModelPhotosSucceed();
        var workflow = data.AddWorkflow(data.PersonConfig());
        await data.Service.StartAsync(workflow.Id, new(4, "first"), default);

        await data.Service.StartAsync(workflow.Id, new(4, "second"), default);

        data.Base.AssetRows.Count(x => x.Role == ModelPhotoMockupService.Role).Should().Be(1);
    }

    [TestMethod]
    public async Task StartAsync_AutoApprovalWithScenesWithAPerson_StartsTheVideosWithTheirModelPhoto()
    {
        var data = new RunGroupTestData(previewApproved: false);
        data.AddSystemModel();
        data.ModelPhotosSucceed();
        var workflow = data.AddWorkflow(data.PersonConfig(), gateMode: "auto");

        var group = (await data.Service.StartAsync(workflow.Id, new(4, "person-auto"), default)).Value;

        group.Status.Should().Be("running");
        data.Base.AssetRows.Single(x => x.Role == ModelPhotoMockupService.Role).ApprovalStatus.Should().Be("approved");
        data.Base.RunRows.Should().ContainSingle();
    }

    [TestMethod]
    public async Task StartAsync_AutoApprovalWithAiScenes_StartsTheVideosWithoutASecondConfirmation()
    {
        var data = new RunGroupTestData(previewApproved: false);
        var workflow = data.AddWorkflow(data.AiConfig(), gateMode: "auto");

        var group = (await data.Service.StartAsync(workflow.Id, new(4, "ai-auto"), default)).Value;

        group.Status.Should().Be("running");
        group.Notice.Should().BeNull();
        data.Base.RunRows.Should().ContainSingle();
        data.Base.Quotes.Verify(x => x.QuoteBatchAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<PlannedVideo>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task ResumeAsync_StoppedGroup_QueuesItsStoppedRunsAgainFromWhereTheyStopped()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        await data.Service.ConfirmAsync(group.Id, new(1), default);
        await data.GroupPlanner.AdvanceNextAsync(_ => { }, default);
        var stopped = (await data.Service.CancelAsync(group.Id, new(2), default)).Value;
        var run = data.Base.RunRows.Single();
        var video = data.Base.VideoRows.Single(x => x.WorkflowRunId == run.Id);
        video.Status.Should().Be("failed", "a video the stop left unfinished is not counted against the plan");

        var resumed = await data.Service.ResumeAsync(group.Id, new(stopped.Revision), default);

        resumed.IsSuccess.Should().BeTrue(resumed.IsFailure ? resumed.Error.Message : null);
        resumed.Value.Status.Should().Be("running");
        run.Status.Should().Be("queued");
        var steps = data.Base.NodeRows.Where(x => x.WorkflowRunId == run.Id).ToArray();
        steps.Should().NotContain(x => x.Status == "cancelled");
        steps.Single(x => x.NodeType == "approval-gate").Status.Should().Be("succeeded");

        (await data.GroupPlanner.AdvanceNextAsync(_ => { }, default)).Should().BeTrue();
        // Nothing changed, so the video is made again under the version the stop left unfinished.
        data.Base.VideoRows.Where(x => x.WorkflowRunId == run.Id).Should().ContainSingle().Which.Status.Should().Be("queued");
    }

    [TestMethod]
    [DataRow("standard")]
    [DataRow("ai_shot")]
    public async Task ResumeAsync_SavedModeAfterCancel_UsesEachRunsSavedSettingsAndAllowance(string savedMode)
    {
        var data = new RunGroupTestData();
        var original = savedMode == "standard" ? data.AiConfig() : data.SharedConfig();
        var workflow = data.AddWorkflow(original);
        var group = (await data.Service.StartAsync(workflow.Id, new(4, "switch-mode"), default)).Value;
        await data.Service.ConfirmAsync(group.Id, new(group.Revision), default);
        var stopped = (await data.Service.CancelAsync(group.Id, new(data.GroupRows.Single().Revision), default)).Value;
        var run = data.Base.RunRows.Single();
        var config = savedMode == "standard" ? data.SharedConfig() : data.AiConfig();
        var saved = await data.RunService.ActionAsync(run.Id, new(run.Revision, "save_config", Config: config), default);
        saved.IsSuccess.Should().BeTrue(saved.IsFailure ? saved.Error.Message : null);
        data.Entitlements.AllowancesRequested.Clear();

        var result = await data.Service.ResumeAsync(group.Id, new(stopped.Revision), default);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        result.Value.Targets.Single().Config!.Mode.Should().Be(savedMode);
        data.Base.RunRows.Should().ContainSingle().Which.Id.Should().Be(run.Id);
        WorkflowJson.Config<GenerateVideoConfig>(WorkflowJson.Read<WorkflowDefinition>(workflow.Definition).Nodes.Single(x => x.Type == "generate-video"))
            .Mode.Should().Be(original.Mode, "resuming must not replace the workflow's defaults");
        if (savedMode == "standard") data.Entitlements.AllowancesRequested.Should().Contain((UsageAllowances.Videos, 1));
        else data.Entitlements.AllowancesRequested.Should().NotContain(x => x.Code == UsageAllowances.Videos);
        (await data.GroupPlanner.AdvanceNextAsync(_ => { }, default)).Should().BeTrue();
        var rendered = WorkflowJson.Read<GenerateVideoConfig>(data.Base.NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == "generate-video").InputSnapshot);
        rendered.Mode.Should().Be(savedMode);
        rendered.AiScenes!.Select(x => x.Mode).Should().OnlyContain(mode => mode == (savedMode == "standard" ? "standard" : "ai"));
        if (savedMode == "standard")
        {
            data.Base.VideoRows.Single(x => x.WorkflowRunId == run.Id).Mode.Should().Be("standard");
            var board = WorkflowJson.Read<RenderJobPayload>(data.Base.JobRows.Single(x => x.WorkflowRunId == run.Id).Payload).Storyboard;
            board.Mode.Should().Be("standard");
            board.AiShots.Should().BeNullOrEmpty();
            board.Scenes.Should().OnlyContain(scene => scene.GenerationStrategy != "ai_shot");
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ResumeAsync_AiChangedToPhotoMotion_EnforcesTheSavedModesLimitsBeforeReopening(bool dailyCap)
    {
        var data = new RunGroupTestData();
        var group = (await data.Service.StartAsync(data.AddWorkflow(data.AiConfig()).Id, new(4, "photo-limits"), default)).Value;
        await data.Service.ConfirmAsync(group.Id, new(group.Revision), default);
        var stopped = (await data.Service.CancelAsync(group.Id, new(data.GroupRows.Single().Revision), default)).Value;
        var run = data.Base.RunRows.Single();
        (await data.RunService.ActionAsync(run.Id, new(run.Revision, "save_config", Config: data.SharedConfig()), default)).IsSuccess.Should().BeTrue();
        if (dailyCap) data.Entitlements.CapsReached[PlanFeatures.DailyVideoCap] = true;
        else data.Entitlements.AllowancesUsedUp.Add(UsageAllowances.Videos);

        var result = await data.Service.ResumeAsync(group.Id, new(stopped.Revision), default);

        result.IsFailure.Should().BeTrue();
        data.GroupRows.Single().Status.Should().Be("cancelled");
        run.Status.Should().Be("cancelled");
        data.Base.NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == "generate-video").Status.Should().Be("cancelled");
        data.Base.JobRows.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ResumeAsync_DesignModes_CountsOnlyPhotoMotionAndPreservesEachDesignsSettings(bool allPhotoMotion)
    {
        var data = new RunGroupTestData();
        var other = data.AddProduct("Another Tee");
        data.AddDesign(other, 1, approved: true);
        var group = (await data.Service.StartAsync(data.AddWorkflow(data.AiConfig()).Id, new(4, "mixed-modes"), default)).Value;
        await data.Service.ConfirmAsync(group.Id, new(group.Revision), default);
        var stopped = (await data.Service.CancelAsync(group.Id, new(data.GroupRows.Single().Revision), default)).Value;
        var changed = data.Base.RunRows.Single(x => x.ProductId == data.Preview.Id);
        (await data.RunService.ActionAsync(changed.Id, new(changed.Revision, "save_config", Config: data.SharedConfig()), default)).IsSuccess.Should().BeTrue();
        if (allPhotoMotion)
        {
            var otherRun = data.Base.RunRows.Single(x => x.ProductId == other.Id);
            (await data.RunService.ActionAsync(otherRun.Id, new(otherRun.Revision, "save_config", Config: data.SharedConfig()), default)).IsSuccess.Should().BeTrue();
        }
        data.Entitlements.AllowancesRequested.Clear();

        var result = await data.Service.ResumeAsync(group.Id, new(stopped.Revision), default);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        result.Value.Targets.Single(x => x.ProductId == data.Preview.Id).Config!.Mode.Should().Be("standard");
        result.Value.Targets.Single(x => x.ProductId == other.Id).Config!.Mode.Should().Be(allPhotoMotion ? "standard" : "ai_shot");
        data.Entitlements.AllowancesRequested.Where(x => x.Code == UsageAllowances.Videos).Should().Equal((UsageAllowances.Videos, allPhotoMotion ? 2 : 1));
        data.Base.RunRows.Should().HaveCount(2).And.OnlyContain(x => x.Status == "queued");
    }

    [TestMethod]
    public async Task ResumeAsync_GroupStoppedAtMockupApproval_WaitsThereAgain()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        var stopped = (await data.Service.CancelAsync(group.Id, new(group.Revision), default)).Value;

        var resumed = await data.Service.ResumeAsync(group.Id, new(stopped.Revision), default);

        resumed.Value.Status.Should().Be("waiting_for_targets");
    }

    [TestMethod]
    public async Task ResumeAsync_StoppedWhileItsDesignsStartedOneByOne_WaitsAtMockupApprovalSoTheOthersStillStart()
    {
        var data = new RunGroupTestData();
        var kids = data.AddProduct("Kids Tee");
        data.AddDesign(kids, 1, approved: true);
        var group = await data.StartAsync();
        await data.Service.StartReadyProductAsync(group.Id, data.Preview.Id, TestContext.CancellationToken);
        var started = data.Base.RunRows.Single();

        // Stopped before the kids tee was ready.
        var stopped = (await data.Service.CancelAsync(group.Id, new(data.GroupRows.Single().Revision), TestContext.CancellationToken)).Value;
        started.Status.Should().Be("cancelled");
        data.GroupRows.Single().CompletedAt.Should().BeNull();

        var resumed = await data.Service.ResumeAsync(group.Id, new(stopped.Revision), TestContext.CancellationToken);

        resumed.IsSuccess.Should().BeTrue(resumed.IsFailure ? resumed.Error.Message : null);
        resumed.Value.Status.Should().Be("waiting_for_targets");
        started.Status.Should().Be("queued");
        // Continue starts the kids tee, and only it.
        var confirmed = await data.Service.ConfirmAsync(group.Id, new(resumed.Value.Revision), TestContext.CancellationToken);
        confirmed.Value.Status.Should().Be("running");
        data.Base.RunRows.Select(x => x.ProductId).Should().BeEquivalentTo([data.Preview.Id, kids.Id]);
    }

    [TestMethod]
    public async Task ResumeAsync_AutomaticGroupStoppedWhileGettingReady_GoesOnGettingReadyByItself()
    {
        var data = new RunGroupTestData(previewApproved: false, background: true);
        var kids = data.AddProduct("Kids Tee");
        data.AddDesign(kids, 1, approved: false);
        var group = (await data.Service.StartAsync(data.AddWorkflow(gateMode: "auto").Id, new(4, "stop-resume"), TestContext.CancellationToken)).Value;
        // The worker took it up and had started the first product when the seller pressed Stop.
        data.StartQueue!.Done(group.Id);
        await data.Service.StartReadyProductAsync(group.Id, data.Preview.Id, TestContext.CancellationToken);
        var stopped = (await data.Service.CancelAsync(group.Id, new(data.GroupRows.Single().Revision), TestContext.CancellationToken)).Value;

        var resumed = (await data.Service.ResumeAsync(group.Id, new(stopped.Revision), TestContext.CancellationToken)).Value;

        resumed.Status.Should().Be("waiting_for_targets");
        resumed.Preparing.Should().BeTrue();
        data.StartQueue.Requests.Should().HaveCount(2).And.OnlyContain(x => x.GroupId == group.Id && x.AutoApprove);

        await data.Service.PrepareAsync(group.Id, autoApprove: true, TestContext.CancellationToken);

        data.GroupRows.Single().Status.Should().Be("running");
        data.Base.RunRows.Select(x => x.ProductId).Should().BeEquivalentTo([data.Preview.Id, kids.Id]);
    }

    [TestMethod]
    public async Task CancelAsync_GroupWhoseRunsStarted_KeepsWhenItStoppedAndResumesRunning()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        await data.Service.ConfirmAsync(group.Id, new(group.Revision), TestContext.CancellationToken);

        var stopped = (await data.Service.CancelAsync(group.Id, new(data.GroupRows.Single().Revision), TestContext.CancellationToken)).Value;

        data.GroupRows.Single().CompletedAt.Should().Be(WorkflowTestData.Now.UtcDateTime);
        (await data.Service.ResumeAsync(group.Id, new(stopped.Revision), TestContext.CancellationToken)).Value.Status.Should().Be("running");
    }

    [TestMethod]
    public async Task ResumeAsync_GroupThatIsNotStopped_IsRefused()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();

        var result = await data.Service.ResumeAsync(group.Id, new(group.Revision), default);

        result.Error.Code.Should().Be("InvalidCheckpoint");
    }

    [TestMethod]
    public async Task ResumeAsync_OneDesignsRun_WithALongerScene_RendersAgainAndBringsTheGroupBack()
    {
        var data = new RunGroupTestData();
        var group = await data.StartAsync();
        await data.Service.ConfirmAsync(group.Id, new(1), default);
        await data.GroupPlanner.AdvanceNextAsync(_ => { }, default);
        await data.Service.CancelAsync(group.Id, new(2), default);
        var run = data.Base.RunRows.Single();
        var generate = data.Base.NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == "generate-video");
        var attempt = generate.Attempt;
        var longer = data.SharedConfig() with
        {
            DurationSeconds = 12,
            AiScenes = data.SharedConfig().AiScenes!.Select((scene, index) => index == 0 ? scene with { DurationSeconds = 7 } : scene).ToArray()
        };

        var result = await data.RunService.ActionAsync(run.Id, new(run.Revision, "resume", Config: longer), default);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        run.Status.Should().Be("running");
        generate.Attempt.Should().Be(attempt + 1);
        WorkflowJson.Read<GenerateVideoConfig>(generate.InputSnapshot).AiScenes![0].DurationSeconds.Should().Be(7);
        data.GroupRows.Single().Status.Should().Be("running");
    }

    [TestMethod]
    public async Task ResumeAsync_OneDesignsRunOfAGroupStoppedAtMockupApproval_BringsTheGroupBackThere()
    {
        var data = new RunGroupTestData();
        var kids = data.AddProduct("Kids Tee");
        data.AddDesign(kids, 1, approved: true);
        var group = await data.StartAsync();
        await data.Service.StartReadyProductAsync(group.Id, data.Preview.Id, TestContext.CancellationToken);
        await data.GroupPlanner.AdvanceNextAsync(_ => { }, TestContext.CancellationToken);
        await data.Service.CancelAsync(group.Id, new(data.GroupRows.Single().Revision), TestContext.CancellationToken);
        var run = data.Base.RunRows.Single();

        var result = await data.RunService.ActionAsync(run.Id, new(run.Revision, "resume"), TestContext.CancellationToken);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        // The kids tee never started: the group waits at Mockup Approval for it, and its exports with it.
        data.GroupRows.Single().Status.Should().Be("waiting_for_targets");
    }

    [TestMethod]
    public async Task ConfirmAsync_ProductGivenItsOwnSettingsBeforeTheRun_RendersEachOfItsDesignsWithThem()
    {
        var data = new RunGroupTestData();
        var other = data.AddProduct("Birth Month Blooms");
        var (_, mockups) = data.AddDesign(other, 1, approved: true);
        var own = data.SharedConfig() with { DurationSeconds = 5, AiScenes = [data.SharedConfig().AiScenes![1]] };
        var workflow = data.AddWorkflow(data.SharedConfig() with
        {
            ProductConfigs = new Dictionary<Guid, GenerateVideoConfig> { [other.Id] = own }
        });
        var group = (await data.Service.StartAsync(workflow.Id, new(4, "own"), default)).Value;

        var waiting = (await data.Service.GetAsync(group.Id, default)).Value;
        var target = waiting.Targets.Single(x => x.ProductId == other.Id);
        target.Config!.DurationSeconds.Should().Be(5);
        target.HasOwnConfig.Should().BeFalse();
        target.Scenes.Select(x => x.MockupId).Should().Equal(mockups[1].Id);
        (await data.Service.ConfirmAsync(group.Id, new(group.Revision), default)).IsSuccess.Should().BeTrue();

        GenerateVideoConfig Rendered(Guid productId) => WorkflowJson.Read<GenerateVideoConfig>(data.Base.NodeRows
            .Single(x => x.NodeType == "generate-video" && x.WorkflowRunId == data.Base.RunRows.Single(run => run.ProductId == productId).Id).InputSnapshot);
        Rendered(other.Id).AiScenes.Should().ContainSingle().Which.MockupId.Should().Be(mockups[1].Id);
        Rendered(other.Id).ProductConfigs.Should().BeNull();
        Rendered(data.Preview.Id).AiScenes!.Select(x => x.MockupId).Should().Equal(data.PreviewMockups[0].Id, data.PreviewMockups[1].Id);
    }

    [TestMethod]
    public async Task StartAsync_AiScenesWithNoImageChosen_StartAndEachDesignUsesItsMainMockup()
    {
        var data = new RunGroupTestData();
        var open = data.AiConfig() with { AiScenes = data.AiConfig().AiScenes!.Select(scene => scene with { MockupId = null }).ToArray() };
        var workflow = data.AddWorkflow(data.SharedConfig() with
        {
            ProductConfigs = new Dictionary<Guid, GenerateVideoConfig> { [data.Preview.Id] = open }
        });

        var started = await data.Service.StartAsync(workflow.Id, new(4, "open"), default);

        started.IsSuccess.Should().BeTrue();
        var hero = SceneSourceResolver.Hero(data.PreviewMockups)!.Id;
        started.Value.Targets.Single().Scenes.Select(x => x.MockupId).Should().Equal(hero, hero);
        new APCS.Application.Features.Workflows.Validators.GenerateVideoConfigValidator().Validate(open).IsValid.Should().BeFalse();
    }

    [TestMethod]
    public async Task StartAsync_ProductSettingsThatMakeOneProductsVideoOnly_AreRefused()
    {
        var data = new RunGroupTestData();
        var workflow = data.AddWorkflow(data.SharedConfig() with
        {
            // The legacy single-shot AI settings (no scene list) name one product's image.
            ProductConfigs = new Dictionary<Guid, GenerateVideoConfig> { [data.Preview.Id] = data.SharedConfig() with { Mode = "ai_shot", AiScenes = null } }
        });

        var result = await data.Service.StartAsync(workflow.Id, new(4, "pack"), default);

        result.Error.Message.Should().Contain("product's own video settings");
    }

    [TestMethod]
    public async Task StartAsync_PublishWithoutVideo_WaitsForTheDesignsAndConfirmQueuesOneRunEachToPublish()
    {
        var data = new RunGroupTestData();
        var workflow = data.AddWorkflow();
        workflow.Definition = WorkflowJson.Write(WorkflowTestData.PublishWithoutVideoDefinition(data.Preview));
        var other = data.AddProduct("Birth Month Blooms");
        data.AddDesign(other, 1, approved: true);

        var started = await data.Service.StartAsync(workflow.Id, new(4, "publish"), default);
        started.IsSuccess.Should().BeTrue(started.IsFailure ? started.Error.Message : null);
        started.Value.Status.Should().Be("waiting_for_targets");
        started.Value.Targets.Should().HaveCount(2).And.OnlyContain(x => x.Selected && x.Scenes.Count == 0 && x.Config == null);

        var confirmed = await data.Service.ConfirmAsync(started.Value.Id, new(1), default);

        confirmed.IsSuccess.Should().BeTrue(confirmed.IsFailure ? confirmed.Error.Message : null);
        data.Base.RunRows.Should().HaveCount(2).And.OnlyContain(run => run.Status == "queued" && run.RunGroupId == started.Value.Id);
        data.Base.NodeRows.Should().NotContain(x => x.NodeType == "generate-video");
        data.Entitlements.AllowancesRequested.Should().NotContain(x => x.Item1 == UsageAllowances.Videos);
        data.Base.Quotes.Verify(x => x.VerifyBatchAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<PlannedVideo>>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);

        (await data.GroupPlanner.AdvanceNextAsync(_ => { }, default)).Should().BeTrue();
        var planned = data.Base.RunRows.Single(x => x.Status != "queued");
        data.Base.NodeRows.Single(x => x.WorkflowRunId == planned.Id && x.NodeType == "publish-printify").Status.Should().Be("running");
    }

    [TestMethod]
    public async Task StartAsync_ListingAfterMockupApprovalWithoutVideo_WritesEachDesignsListing()
    {
        var data = new RunGroupTestData();
        data.Base.ListingSucceeds();
        var workflow = data.AddWorkflow();
        var publish = WorkflowTestData.PublishWithoutVideoDefinition(data.Preview);
        var listing = new WorkflowNode("listing", "generate-listing", "Listing content", new(800, 0), JsonSerializer.SerializeToElement(new { }));
        WorkflowNode[] nodes = [.. publish.Nodes.Where(x => x.Type != "publish-printify"), listing];
        workflow.Definition = WorkflowJson.Write(new WorkflowDefinition(2, nodes,
            nodes.Skip(1).Select((node, i) => new WorkflowEdge("edge-" + i, nodes[i].Id, node.Id)).ToArray()));

        var started = await data.Service.StartAsync(workflow.Id, new(4, "listing"), default);
        started.IsSuccess.Should().BeTrue(started.IsFailure ? started.Error.Message : null);
        (await data.Service.ConfirmAsync(started.Value.Id, new(1), default)).IsSuccess.Should().BeTrue();
        (await data.GroupPlanner.AdvanceNextAsync(_ => { }, default)).Should().BeTrue();

        var run = data.Base.RunRows.Should().ContainSingle().Subject;
        run.Status.Should().Be("completed");
        data.Base.NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == "generate-listing").Status.Should().Be("succeeded");
    }

    [TestMethod]
    public async Task UpdateConfigAsync_GroupWithoutVideo_IsRefused()
    {
        var data = new RunGroupTestData();
        var workflow = data.AddWorkflow();
        workflow.Definition = WorkflowJson.Write(WorkflowTestData.PublishWithoutVideoDefinition(data.Preview));
        var group = (await data.Service.StartAsync(workflow.Id, new(4, "no-video"), default)).Value;

        var result = await data.Service.UpdateConfigAsync(group.Id,
            new(group.Revision, data.Preview.Id, data.PreviewDesign.Id.ToString(), data.SharedConfig()), default);

        result.Error.Message.Should().Contain("makes no video");
    }

    // Push to Printify runs beside the video: a run it failed still shows its video as made.
    [TestMethod]
    [DataRow("failed", "succeeded", "succeeded", "completed")]
    [DataRow("running", "succeeded", "waiting_for_review", "waiting_for_review")]
    [DataRow("succeeded", "failed", "pending", "failed")]
    [DataRow("failed", "running", "pending", "running")]
    // Stopped while only Printify was going: the finished video stays made.
    [DataRow("cancelled", "succeeded", "succeeded", "completed")]
    // Stopped while the video was rendering: the video is stopped.
    [DataRow("cancelled", "cancelled", "cancelled", "cancelled")]
    public void VideoStatusOf_ReadsTheVideoApartFromPushToPrintify(string printify, string generate, string review, string expected)
    {
        WorkflowNodeRun Step(string type, string status) => new() { Id = Guid.NewGuid(), NodeType = type, Status = status };
        var run = new WorkflowRun { Status = printify == "cancelled" ? "cancelled"
            : printify == "failed" && generate == "succeeded" && review == "succeeded" ? "failed" : "running" };
        var steps = new[]
        {
            Step("product-input", "succeeded"), Step("apply-mockup", "succeeded"), Step("approval-gate", "succeeded"),
            Step("publish-printify", printify), Step("generate-video", generate), Step("review-video", review),
        };

        WorkflowRunGroupService.VideoStatusOf(run, steps).Should().Be(expected);
    }

    [TestMethod]
    public void VideoStatusOf_RunWithoutAVideo_HasNone()
    {
        var steps = new[] { new WorkflowNodeRun { NodeType = "approval-gate", Status = "succeeded" }, new WorkflowNodeRun { NodeType = "publish-printify", Status = "failed" } };

        WorkflowRunGroupService.VideoStatusOf(new WorkflowRun { Status = "failed" }, steps).Should().BeNull();
    }

    [TestMethod]
    public async Task ListAsync_NamesTheDesignJobOfEachGroup_SoReopeningTheJobFindsItsVideos()
    {
        var data = new RunGroupTestData();
        var job = new BatchJob { Id = Guid.NewGuid(), BatchId = data.BatchId, UserId = WorkflowTestData.Owner };
        data.BatchJobRows.Add(job);
        var workflow = data.AddWorkflow();
        var fromJob = (await data.Service.StartAsync(workflow.Id, new(4, "job", job.Id), default)).Value;
        var fromBatch = (await data.Service.StartAsync(workflow.Id, new(4, "batch"), default)).Value;

        var listed = (await data.Service.ListAsync(workflow.Id, default)).Value;

        listed.Single(x => x.Id == fromJob.Id).BatchJobId.Should().Be(job.Id);
        listed.Single(x => x.Id == fromBatch.Id).BatchJobId.Should().BeNull();
    }

    /// <summary>A started group with two videos waiting at Review Video, decided on as given (null: not yet).</summary>
    private static async Task<(WorkflowRunGroup Group, WorkflowRun First, WorkflowRun Second)> GroupAtReviewAsync(RunGroupTestData data,
        string? first, string? second)
    {
        await data.StartAsync();
        var group = data.GroupRows.Single();
        group.Status = "running";
        var runs = new[] { WorkflowRunServiceTests.PrepareReview(data.Base), WorkflowRunServiceTests.PrepareReview(data.Base) };
        foreach (var (run, decision) in runs.Zip(new[] { first, second }))
        {
            run.RunGroupId = group.Id;
            data.Base.VideoRows.Single(x => x.WorkflowRunId == run.Id).ApprovalStatus = decision ?? "pending";
        }
        return (group, runs[0], runs[1]);
    }

    [TestMethod]
    public async Task ContinueReviewAsync_EveryVideoDecided_ExportsApprovedWithVideoAndRejectedWithout()
    {
        var data = new RunGroupTestData();
        var (group, approved, rejected) = await GroupAtReviewAsync(data, "approved", "rejected");

        var result = await data.Service.ContinueReviewAsync(group.Id, new(group.Revision), default);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        foreach (var run in new[] { approved, rejected })
        {
            run.Status.Should().Be("queued");
            data.Base.NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == "review-video").Status.Should().Be("succeeded");
        }
        data.Planner.Verify(x => x.Signal(), Times.Once);

        // The planner carries both on: every video has passed review, so both exports start.
        while (await data.GroupPlanner.AdvanceNextAsync(_ => { }, default)) { }
        var payloads = data.Base.JobRows.Where(x => x.Kind == "export_zip")
            .ToDictionary(x => x.WorkflowRunId, x => WorkflowJson.Read<ExportJobPayload>(x.Payload));
        payloads[approved.Id].VideoId.Should().Be(data.Base.VideoRows.Single(x => x.WorkflowRunId == approved.Id).Id);
        payloads[rejected.Id].VideoId.Should().BeNull();
    }

    [TestMethod]
    public async Task ContinueReviewAsync_AVideoNotDecidedYet_IsRefused()
    {
        var data = new RunGroupTestData();
        var (group, first, second) = await GroupAtReviewAsync(data, "approved", null);

        var result = await data.Service.ContinueReviewAsync(group.Id, new(group.Revision), default);

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("Approve or reject every video first: 1 still waits");
        first.Status.Should().Be("waiting_for_review");
        second.Status.Should().Be("waiting_for_review");
        data.Planner.Verify(x => x.Signal(), Times.Never);
    }

    [TestMethod]
    public async Task ContinueReviewAsync_AVideoStillBeingMade_IsRefused()
    {
        var data = new RunGroupTestData();
        var (group, _, second) = await GroupAtReviewAsync(data, "approved", "approved");
        second.Status = "running";
        data.Base.NodeRows.Single(x => x.WorkflowRunId == second.Id && x.NodeType == "generate-video").Status = "running";

        var result = await data.Service.ContinueReviewAsync(group.Id, new(group.Revision), default);

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("Wait until every video has been made");
    }

    /// <summary>Keeps what is handed to the background, as the worker's queue does.</summary>
    internal sealed class FakeStartQueue : IRunGroupStartQueue
    {
        private readonly HashSet<Guid> pending = [];
        public List<RunGroupStartRequest> Requests { get; } = [];
        public void Enqueue(RunGroupStartRequest request) { if (pending.Add(request.GroupId)) Requests.Add(request); }
        public bool IsPending(Guid groupId) => pending.Contains(groupId);
        public void Done(Guid groupId) => pending.Remove(groupId);
        public ValueTask<RunGroupStartRequest> DequeueAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>Hands every piece of work the same services, as a fresh scope of the real container would, and keeps who it acted as.</summary>
    internal sealed class FakeOwnerScopes : IOwnerScopes, IServiceProvider
    {
        public Dictionary<Type, object> Services { get; } = [];
        public System.Collections.Concurrent.ConcurrentQueue<Guid> ActedAs { get; } = new();

        public async Task<T> RunAsync<T>(Guid userId, Func<IServiceProvider, Task<T>> work)
        {
            ActedAs.Enqueue(userId);
            return await work(this);
        }

        public object? GetService(Type serviceType) => Services.GetValueOrDefault(serviceType);
    }

    private sealed class RunGroupTestData
    {
        public WorkflowTestData Base { get; } = new();
        public List<WorkflowRunGroup> GroupRows => Base.RunGroupRows;
        public List<BatchJob> BatchJobRows { get; } = [];
        public List<BatchJobProduct> JobProductRows { get; } = [];
        public List<DesignImage> DesignRows { get; } = [];
        public TestEntitlements Entitlements { get; }
        public Mock<IRunGroupPlannerQueue> Planner { get; } = new();
        public Mock<IWorkflowRunNotifier> Notifier { get; } = new();
        public Mock<ILifestyleMockupService> Lifestyle { get; } = new();
        public Mock<IGeneratedMockupSourceService> Imports { get; } = new();
        public Mock<IMockupTemplateService> JobMockups { get; } = new();

        /// <summary>The scopes the background uses to store the mock-ups and make the model photos side by side; null takes turns in one.</summary>
        public FakeOwnerScopes? Scopes { get; }
        public List<MockupTemplate> TemplateRows { get; } = [];
        public WorkflowRunGroupService Service { get; }
        public RunGroupPlanner GroupPlanner { get; }
        public WorkflowRunService RunService { get; }
        public Guid BatchId { get; } = Guid.NewGuid();
        public Guid FrontTemplate { get; } = Guid.NewGuid();
        public Guid BackTemplate { get; } = Guid.NewGuid();
        public Product Preview { get; }
        public DesignImage PreviewDesign { get; }
        public IReadOnlyList<MockupImage> PreviewMockups { get; }

        /// <summary>The queue a started group is handed to when it is made ready in the background; null runs it in the request.</summary>
        public FakeStartQueue? StartQueue { get; }

        public RunGroupTestData(bool previewApproved = true, bool background = false,
            APCS.Application.Abstractions.Moderation.IContentModerationService? moderation = null, bool scopes = false,
            TestEntitlements? entitlements = null, APCS.Application.Abstractions.AI.ISystemApiKeyPool? systemKeys = null)
        {
            Entitlements = entitlements ?? TestEntitlements.AllowAll();
            Scopes = scopes ? new FakeOwnerScopes() : null;
            StartQueue = background ? new FakeStartQueue() : null;
            var groups = WorkflowTestData.Repository(GroupRows, x => x.Id);
            Base.State.Setup(x => x.LockRunGroupAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid id, CancellationToken _) => GroupRows.SingleOrDefault(x => x.Id == id));
            Base.State.Setup(x => x.ClaimQueuedGroupRunAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync((CancellationToken _) => Base.RunRows.Where(x => x.Status == "queued" && x.RunGroupId != null)
                    .OrderBy(x => x.CreatedAt).FirstOrDefault());
            Base.Storage.Setup(x => x.SignRead(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<bool>()))
                .Returns((string key, string _, string? _, bool _) => $"https://cdn.test/{key}");
            var user = new Mock<ICurrentUser>();
            user.SetupGet(x => x.UserId).Returns(WorkflowTestData.Owner);
            var resolver = new RunTargetConfigResolver(Base.Assets.Object, Base.Products.Object, groups.Object);
            Service = new(user.Object, Base.Workflows.Object, groups.Object, Base.Runs.Object, Base.Nodes.Object, Base.Products.Object,
                Base.Assets.Object, WorkflowTestData.Repository(BatchJobRows, x => x.Id).Object,
                WorkflowTestData.Repository(JobProductRows, x => x.Id).Object, WorkflowTestData.Repository(DesignRows, x => x.Id).Object,
                Base.Jobs.Object, Base.State.Object, Base.Unit.Object, new WorkflowGraphValidator(Base.Capabilities, new()), resolver,
                Entitlements, Base.Storage.Object, Base.Time, Planner.Object, Notifier.Object, quotes: Base.Quotes.Object,
                lifestyle: Lifestyle.Object, mockupTemplates: WorkflowTestData.Repository(TemplateRows, x => x.Id).Object,
                startQueue: StartQueue, videos: Base.Videos.Object, moderation: moderation,
                generatedMockups: Imports.Object, ownerScopes: Scopes, systemKeys: systemKeys);
            if (Scopes is not null)
            {
                Scopes.Services[typeof(IGeneratedMockupSourceService)] = Imports.Object;
                Scopes.Services[typeof(ILifestyleMockupService)] = Lifestyle.Object;
                Scopes.Services[typeof(IWorkflowRunGroupService)] = Service;
                Scopes.Services[typeof(IMockupTemplateService)] = JobMockups.Object;
                JobMockups.Setup(x => x.CanMakeAsDesignsFinishAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
                JobMockups.Setup(x => x.GenerateForFinishedDesignsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync(Result.Success(new GenerateAllMockupsResultDto(0, 0, 0, [], [])));
            }
            GroupPlanner = new(Base.State.Object, Base.Unit.Object, Base.Runtime, Base.Time);
            RunService = new(user.Object, Base.Workflows.Object, Base.Runs.Object, Base.Nodes.Object, Base.Products.Object, Base.Videos.Object,
                Base.Jobs.Object, Base.State.Object, Base.Unit.Object, new(Base.Capabilities, new()), Base.Runtime, new(), Base.Capabilities,
                Base.Quotes.Object, Base.Time, TestEntitlements.AllowAll(), new(Base.Shops.Object, Base.Printify.Object),
                targetResolver: resolver);
            Preview = AddProduct("DAVIES T-Shirt");
            (PreviewDesign, PreviewMockups) = AddDesign(Preview, 0, previewApproved);
        }

        /// <summary>A design job of the batch, still generating a design for each of the products.</summary>
        public BatchJob DesignJob(params Product[] designed)
        {
            var job = new BatchJob { Id = Guid.NewGuid(), UserId = WorkflowTestData.Owner, BatchId = BatchId, Name = "Designs", Status = "running", Config = "{}" };
            BatchJobRows.Add(job);
            JobProductRows.AddRange(designed.Select(product => new BatchJobProduct
                { Id = Guid.NewGuid(), BatchJobId = job.Id, ProductId = product.Id, Status = "generating_image" }));
            return job;
        }

        public void DesignDone(BatchJob job, Product product, string status = "approved") =>
            JobProductRows.Single(x => x.BatchJobId == job.Id && x.ProductId == product.Id).Status = status;

        /// <summary>Lets the checks for finished designs come round until something happened.</summary>
        public async Task AdvanceUntilAsync(Func<bool> happened)
        {
            for (var round = 0; !happened(); round++)
            {
                round.Should().BeLessThan(500, "the run being made ready should have got there");
                Base.Time.Advance(WorkflowRunGroupService.DesignsCheckEvery);
                await Task.Delay(10);
            }
        }

        public Product AddProduct(string name)
        {
            var product = Base.AddProduct();
            product.BatchId = BatchId; product.Name = name; product.ProductType = "tshirt";
            return product;
        }

        /// <summary>A design placed on the front and back templates, in white.</summary>
        public (DesignImage Design, IReadOnlyList<MockupImage> Mockups) AddDesign(Product product, int variation, bool approved)
        {
            var design = new DesignImage { Id = Guid.NewGuid(), ProductId = product.Id, VariationIndex = variation, ApprovalStatus = "approved" };
            DesignRows.Add(design);
            var mockups = new[] { FrontTemplate, BackTemplate }.Select((template, index) => new MockupImage
            {
                Id = Guid.NewGuid(), ProductId = product.Id, DesignImageId = design.Id, MockupTemplateId = template, VariantKey = "white",
                Role = "Hero", ArtworkGroupKey = design.Id.ToString(), MetadataRevision = 1, ApprovedRevision = approved ? 1 : null,
                ApprovalStatus = approved ? "approved" : "pending", ContentHash = new string('a', 64), MockupWidthPx = 1080, MockupHeightPx = 1920,
                Regions = WorkflowJson.Write(new MockupRegions(new(.5, .5), new(.25, .2, .5, .6))), StorageKey = $"mockups/{Guid.NewGuid():N}",
                StorageVersion = "1", SourceType = "generated", CreatedAt = WorkflowTestData.Now.UtcDateTime.AddSeconds(index)
            }).ToArray();
            Base.AssetRows.AddRange(mockups);
            return (design, mockups);
        }

        /// <summary>Two Standard scenes picked on the preview product: front, then back.</summary>
        public GenerateVideoConfig SharedConfig() => new(Mode: "standard", DurationSeconds: 10, AiScenes:
        [
            new(MockupId: PreviewMockups[0].Id, Mode: "standard", DurationSeconds: 5, StandardMotionPreset: "zoom"),
            new(MockupId: PreviewMockups[1].Id, Mode: "standard", DurationSeconds: 5, StandardMotionPreset: "pan")
        ]);

        /// <summary>The same two scenes rendered by AI, with a template that films the product, not a person.</summary>
        public GenerateVideoConfig AiConfig() => SharedConfig() with
        {
            Mode = "ai_shot",
            AiScenes = SharedConfig().AiScenes!.Select(scene => scene with { Mode = "ai", TemplateCode = "cinematic_product_showcase" }).ToArray()
        };

        public Workflow AddWorkflow(GenerateVideoConfig? config = null, string gateMode = "manual") =>
            Base.AddWorkflow(Preview, config ?? SharedConfig(), gateMode);

        public void QuotesCost(decimal cost)
        {
            Base.Quotes.Setup(x => x.QuoteBatchAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<PlannedVideo>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Result.Success(new AiShotQuoteResponse("budget-token", cost, 2, WorkflowTestData.Now.AddMinutes(10), "MiniMax-H3", "note")));
        }

        /// <summary>AI scenes that all show a person (Product On Model).</summary>
        public GenerateVideoConfig PersonConfig() => AiConfig() with
        {
            AiScenes = AiConfig().AiScenes!.Select(scene => scene with { TemplateCode = "lifestyle_in_use" }).ToArray()
        };

        /// <summary>A model photo of the shared library for t-shirts, usable for compositing.</summary>
        public MockupTemplate AddSystemModel(string name = "Ava")
        {
            var model = new MockupTemplate
            {
                Id = Guid.NewGuid(), Name = name, ProductType = "tshirt", Kind = MockupRules.ModelKind, IsActive = true, AllowRecolor = true,
                BaseImageUrl = "https://cdn.test/model.png", PrintAreaConfig = "{}", PrintMapsSourceUrl = "https://cdn.test/model.png", PrintMapsVersion = 1
            };
            TemplateRows.Add(model);
            return model;
        }

        /// <summary>A model photo of the seller's own for t-shirts.</summary>
        public MockupTemplate AddOwnModel(string name = "Mia")
        {
            var model = AddSystemModel(name);
            model.UserId = WorkflowTestData.Owner;
            return model;
        }

        /// <summary>Chooses these model photos on the workflow's Apply mock-up node, by product type.</summary>
        public static void ChooseModelPhotos(Workflow workflow, IReadOnlyDictionary<string, Guid> modelPhotos)
        {
            var definition = WorkflowJson.Read<WorkflowDefinition>(workflow.Definition);
            workflow.Definition = WorkflowJson.Write(definition with
            {
                Nodes = definition.Nodes.Select(node => node.Type == "apply-mockup"
                    ? node with { Config = JsonSerializer.SerializeToElement(new MockupModelPhotoConfig(modelPhotos), WorkflowJson.Options) }
                    : node).ToArray()
            });
        }

        /// <summary>Ideogram's model photo is stored as a Lifestyle image of the design, waiting for review, as the real service does.</summary>
        public void ModelPhotosSucceed() => Lifestyle
            .Setup(x => x.GenerateForVideoAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid productId, Guid garmentId, Guid _, CancellationToken _) => MakePhoto(productId, garmentId));

        private readonly object photoRows = new();

        /// <summary>The model photo Ideogram makes from the garment, stored as the real service stores it (photos may be made at the same time).</summary>
        public Result<MockupResponse> MakePhoto(Guid productId, Guid garmentId)
        {
            lock (photoRows)
            {
                var garment = Base.AssetRows.Single(x => x.Id == garmentId);
                var photo = new MockupImage
                {
                    Id = Guid.NewGuid(), ProductId = productId, DesignImageId = garment.DesignImageId,
                    Role = ModelPhotoMockupService.Role, ArtworkGroupKey = garment.ArtworkGroupKey, VariantKey = "#FFFFFF", MetadataRevision = 1,
                    ApprovalStatus = "pending", ContentHash = new string('b', 64), MockupWidthPx = 1080, MockupHeightPx = 1920,
                    Regions = WorkflowJson.Write(new MockupRegions()), StorageKey = $"mockups/{Guid.NewGuid():N}", StorageVersion = "1",
                    SourceType = "uploaded", CreatedAt = WorkflowTestData.Now.UtcDateTime
                };
                Base.AssetRows.Add(photo);
                return Result.Success(new MockupResponse(photo.Id, productId, photo.SourceType, photo.Role, photo.ArtworkGroupKey, photo.VariantKey,
                    1, "pending", null, 1080, 1920, new MockupRegions(), "https://cdn.test/photo.png", []));
            }
        }

        public async Task<RunGroupResponse> StartAsync(string gateMode = "manual")
        {
            var workflow = AddWorkflow(gateMode: gateMode);
            var result = await Service.StartAsync(workflow.Id, new(4, Guid.NewGuid().ToString()), default);
            result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
            return result.Value;
        }
    }
}
