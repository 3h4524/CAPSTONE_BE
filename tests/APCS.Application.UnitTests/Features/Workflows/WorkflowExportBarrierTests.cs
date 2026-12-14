using System.Text.Json;
using APCS.Application.Features.Workflows;
using APCS.Domain.Entities;
using FluentAssertions;
using Moq;

namespace APCS.Application.UnitTests.Features.Workflows;

[TestClass]
public sealed class WorkflowExportBarrierTests
{
    /// <summary>The run past Review Video, as Continue leaves it: its video decided on, the export still to start.</summary>
    private static void PassReview(WorkflowTestData fixture, WorkflowRun run, string decision = "approved")
    {
        fixture.VideoRows.Single(x => x.WorkflowRunId == run.Id).ApprovalStatus = decision;
        fixture.NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == "review-video").Status = "succeeded";
        run.Status = "running";
    }

    [TestMethod]
    [DataRow("running")]
    [DataRow("waiting_for_review")]
    [DataRow("failed")]
    public async Task Advance_UnfinishedSibling_DoesNotQueueExport(string siblingStatus)
    {
        var fixture = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(fixture);
        var sibling = fixture.AddRun(fixture.AddProduct(), siblingStatus);
        run.RunGroupId = sibling.RunGroupId = Guid.NewGuid();
        var siblingSteps = fixture.NodeRows.Where(x => x.WorkflowRunId == sibling.Id).ToArray();
        siblingSteps.Single(x => x.NodeType == "generate-video").Status = siblingStatus == "waiting_for_review" ? "succeeded" : siblingStatus;
        siblingSteps.Single(x => x.NodeType == "review-video").Status = siblingStatus == "waiting_for_review" ? siblingStatus : "pending";
        PassReview(fixture, run);

        await fixture.Runtime.AdvanceAsync(run, default);

        fixture.NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == "export-zip").Status.Should().Be("pending");
        fixture.JobRows.Should().BeEmpty();
        fixture.ExportRows.Should().BeEmpty();
        run.Status.Should().Be("running");
    }

    [TestMethod]
    [DataRow("approve_video", "approved")]
    [DataRow("reject_video", "rejected")]
    public async Task Decision_InABatch_IsOnlyRecordedUntilContinue(string action, string approvalStatus)
    {
        var fixture = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(fixture);
        run.RunGroupId = Guid.NewGuid();
        var video = fixture.VideoRows.Single();

        var result = await fixture.RunService.ActionAsync(run.Id, new(7, action, video.Id, 2), default);

        result.IsSuccess.Should().BeTrue();
        video.ApprovalStatus.Should().Be(approvalStatus);
        run.Status.Should().Be("waiting_for_review");
        fixture.NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == "review-video").Status.Should().Be("waiting_for_review");
        fixture.JobRows.Should().BeEmpty();
    }

    [TestMethod]
    public async Task Decision_InABatch_CanBeChangedBeforeContinue()
    {
        var fixture = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(fixture);
        run.RunGroupId = Guid.NewGuid();
        var video = fixture.VideoRows.Single();
        await fixture.RunService.ActionAsync(run.Id, new(7, "approve_video", video.Id, 2), default);

        var result = await fixture.RunService.ActionAsync(run.Id, new(run.Revision, "reject_video", video.Id, video.ReviewRevision), default);

        result.IsSuccess.Should().BeTrue();
        video.ApprovalStatus.Should().Be("rejected");
        video.ApprovedBy.Should().BeNull();
    }

    [TestMethod]
    public async Task Advance_RejectedVideo_ExportsTheProductWithoutIt()
    {
        var fixture = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(fixture);
        PassReview(fixture, run, "rejected");

        await fixture.Runtime.AdvanceAsync(run, default);

        var job = fixture.JobRows.Should().ContainSingle().Which;
        job.Kind.Should().Be("export_zip");
        var payload = WorkflowJson.Read<ExportJobPayload>(job.Payload);
        payload.VideoId.Should().BeNull();
        payload.VideoStorageKey.Should().BeNull();
        payload.Storyboard.Should().BeNull();
        payload.EtsyGuide.Should().Contain("No video: it was rejected at review.");
        payload.Manifest.GetProperty("videoId").ValueKind.Should().Be(JsonValueKind.Null);
        fixture.ItemRows.Single().Should().BeEquivalentTo(new { PromoVideoId = (Guid?)null, IncludePromoVideo = (bool?)false });
        fixture.NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == "export-zip").Status.Should().Be("running");
    }

    [TestMethod]
    public async Task Advance_ApprovedCompositeReplacedByANewerOne_LeavesTheOlderOneOutOfThePackage()
    {
        var fixture = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(fixture);
        PassReview(fixture, run, "rejected");
        var (design, template) = (Guid.NewGuid(), Guid.NewGuid());
        MockupImage Composite(int minutesAgo)
        {
            var row = WorkflowTestData.Asset(run.ProductId);
            row.SourceType = APCS.Application.Features.BatchMockups.Common.MockupSources.Generated;
            row.DesignImageId = design; row.MockupTemplateId = template; row.GarmentColor = "White";
            row.CreatedAt = WorkflowTestData.Now.UtcDateTime.AddMinutes(-minutesAgo);
            fixture.AssetRows.Add(row);
            return row;
        }
        var older = Composite(10);
        var newer = Composite(1);

        await fixture.Runtime.AdvanceAsync(run, default);

        // As Publish to Etsy and Push to Printify take them: the same template and color made again replaces the older one.
        var ids = WorkflowJson.Read<ExportJobPayload>(fixture.JobRows.Single().Payload).ApprovedMockups!.Select(x => x.Id).ToArray();
        ids.Should().Contain(newer.Id).And.NotContain(older.Id);
    }

    [TestMethod]
    public async Task Advance_ApprovedVideo_ExportsItWithTheProduct()
    {
        var fixture = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(fixture);
        PassReview(fixture, run);

        await fixture.Runtime.AdvanceAsync(run, default);

        var payload = WorkflowJson.Read<ExportJobPayload>(fixture.JobRows.Single().Payload);
        payload.VideoId.Should().Be(fixture.VideoRows.Single().Id);
        payload.VideoStorageKey.Should().Be("private/approved-video");
        payload.VideoStorageVersion.Should().Be("1");
        payload.ThumbnailStorageKey.Should().Be("private/thumbnail");
        payload.ThumbnailStorageVersion.Should().Be("1");
        payload.Storyboard.Should().BeNull();
        payload.Sources.Should().BeNull();
        payload.Manifest.GetProperty("video").GetString().Should().Be("video.mp4");
        fixture.ItemRows.Single().IncludePromoVideo.Should().BeTrue();
    }

    [TestMethod]
    public async Task Advance_ApprovedVideo_SendsItsSavedTimelineForSceneCuts()
    {
        var fixture = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(fixture);
        PassReview(fixture, run);
        var video = fixture.VideoRows.Single();
        var asset = fixture.AssetRows.Single();
        var crop = new Region(0, 0, 1, 1);
        var board = new Storyboard("product_showcase", 1, 6, "tshirt",
            [new ScenePlan(asset.Id, 3, asset.ContentHash!, "Hero", 0, 90, crop, crop, "static", "none", "", "standard", []),
             new ScenePlan(asset.Id, 3, asset.ContentHash!, "Detail", 1, 90, crop, crop, "static", "fade", "", "standard", [], TransitionFrames: 12)],
            video.Fingerprint!, OutputDurationFrames: 180);
        video.ConfigSnapshot = WorkflowJson.Write(new { storyboard = board });

        await fixture.Runtime.AdvanceAsync(run, default);

        var payload = WorkflowJson.Read<ExportJobPayload>(fixture.JobRows.Single().Payload);
        payload.Storyboard.Should().BeEquivalentTo(board);
        payload.Sources.Should().BeNull("scene clips use the final video, so no sources are reconstructed");
        payload.VideoStorageKey.Should().Be("private/approved-video");
        payload.VideoStorageVersion.Should().Be("1");
    }

    [TestMethod]
    [DataRow("{}")]
    [DataRow("not-json")]
    [DataRow("{\"storyboard\":{\"fingerprint\":\"another-render\"}}")]
    public async Task Advance_WithoutAMatchingTimeline_KeepsTheApprovedFinalVideo(string snapshot)
    {
        var fixture = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(fixture);
        PassReview(fixture, run);
        fixture.VideoRows.Single().ConfigSnapshot = snapshot;

        await fixture.Runtime.AdvanceAsync(run, default);

        var payload = WorkflowJson.Read<ExportJobPayload>(fixture.JobRows.Single().Payload);
        payload.Storyboard.Should().BeNull();
        payload.VideoStorageVersion.Should().Be("1");
        payload.Sources.Should().BeNull();
    }

    [TestMethod]
    public async Task AdvanceNextAsync_AllVideosApproved_ResumesWaitingExportOnlyOnce()
    {
        var fixture = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(fixture);
        var sibling = fixture.AddRun(fixture.AddProduct(), "running");
        run.RunGroupId = sibling.RunGroupId = Guid.NewGuid();
        PassReview(fixture, run);
        await fixture.Runtime.AdvanceAsync(run, default);
        fixture.JobRows.Should().BeEmpty();
        foreach (var step in fixture.NodeRows.Where(x => x.WorkflowRunId == sibling.Id && x.NodeType is "generate-video" or "review-video"))
            step.Status = "succeeded";
        fixture.State.SetupSequence(x => x.ClaimQueuedGroupRunAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(run).ReturnsAsync((WorkflowRun?)null);
        var planner = new RunGroupPlanner(fixture.State.Object, fixture.Unit.Object, fixture.Runtime, fixture.Time);

        (await planner.AdvanceNextAsync(_ => { }, default)).Should().BeTrue();
        await fixture.Runtime.AdvanceAsync(run, default);
        (await planner.AdvanceNextAsync(_ => { }, default)).Should().BeFalse();

        fixture.JobRows.Should().ContainSingle().Which.Kind.Should().Be("export_zip");
        fixture.ExportRows.Should().ContainSingle();
        fixture.NodeRows.Single(x => x.WorkflowRunId == run.Id && x.NodeType == "export-zip")
            .Should().BeEquivalentTo(new { Status = "running", Stage = "Exporting", Progress = 0 });
    }
}
