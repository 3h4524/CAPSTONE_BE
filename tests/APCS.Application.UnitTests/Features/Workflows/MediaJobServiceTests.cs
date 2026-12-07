using System.Text.Json;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.UnitTests.TestSupport;
using APCS.Application.Features.Workflows;
using APCS.Domain.Entities;
using FluentAssertions;
using Moq;

namespace APCS.Application.UnitTests.Features.Workflows;

[TestClass]
public sealed class MediaJobServiceTests
{
    [TestMethod]
    public async Task ClaimStreamAsync_EligibleJob_ReturnsClaimedJobWithSameLeaseToken()
    {
        var fixture = await ExportFixtureAsync();
        var job = fixture.JobRows.Single();
        using var cancellation = new CancellationTokenSource();
        Guid claimedToken = Guid.Empty;
        fixture.State.Setup(x => x.ClaimMediaAsync(job.Id, 4, WorkflowTestData.Now.UtcDateTime, It.IsAny<Guid>(), cancellation.Token))
            .ReturnsAsync((Guid _, long _, DateTime _, Guid token, CancellationToken _) => { claimedToken = token; job.LeaseToken = token; return job; });
        fixture.Storage.Setup(x => x.SignRead(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), false)).Returns("https://example.invalid/private");

        var result = await fixture.MediaService.ClaimStreamAsync(job.Id, 4, cancellation.Token);

        result.IsSuccess.Should().BeTrue();
        result.Value.Status.Should().Be("claimed");
        result.Value.Job.Should().NotBeNull();
        result.Value.Job!.Id.Should().Be(job.Id);
        claimedToken.Should().NotBeEmpty();
        result.Value.Job.LeaseToken.Should().Be(claimedToken);
        fixture.Transaction.Verify(x => x.CommitAsync(cancellation.Token), Times.Once);
        fixture.State.Verify(x => x.GetMediaClaimStatusAsync(It.IsAny<Guid>(), It.IsAny<long>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.State.Verify(x => x.ClaimAsync(It.IsAny<DateTime>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    [DataRow("busy")]
    [DataRow("not_due")]
    [DataRow("obsolete")]
    public async Task ClaimStreamAsync_UnclaimableJob_ReturnsRepositoryDisposition(string status)
    {
        var fixture = new WorkflowTestData();
        var jobId = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        fixture.State.Setup(x => x.ClaimMediaAsync(jobId, 3, WorkflowTestData.Now.UtcDateTime, It.IsAny<Guid>(), cancellation.Token)).ReturnsAsync((MediaJob?)null);
        fixture.State.Setup(x => x.GetMediaClaimStatusAsync(jobId, 3, WorkflowTestData.Now.UtcDateTime, cancellation.Token)).ReturnsAsync(status);

        var result = await fixture.MediaService.ClaimStreamAsync(jobId, 3, cancellation.Token);

        result.IsSuccess.Should().BeTrue();
        result.Value.Status.Should().Be(status);
        result.Value.Job.Should().BeNull();
        fixture.Transaction.Verify(x => x.CommitAsync(cancellation.Token), Times.Once);
        fixture.State.Verify(x => x.GetMediaClaimStatusAsync(jobId, 3, WorkflowTestData.Now.UtcDateTime, cancellation.Token), Times.Once);
    }

    [TestMethod]
    [DataRow(true, 1L)]
    [DataRow(false, 0L)]
    [DataRow(false, -1L)]
    public async Task ClaimStreamAsync_InvalidIdOrVersion_ReturnsValidationBeforeOpeningTransaction(bool emptyId, long version)
    {
        var fixture = new WorkflowTestData();
        var result = await fixture.MediaService.ClaimStreamAsync(emptyId ? Guid.Empty : Guid.NewGuid(), version, default);
        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Be("A valid job ID and queue version are required.");
        fixture.Unit.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        fixture.State.Verify(x => x.ClaimMediaAsync(It.IsAny<Guid>(), It.IsAny<long>(), It.IsAny<DateTime>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task ClaimAsync_ApprovedPublicDesign_ReturnsOriginalPublicImageUrl()
    {
        var fixture = await ExportFixtureAsync();
        var job = fixture.JobRows.Single();
        var product = fixture.ProductRows.Single();
        var design = new DesignImage { Id = Guid.NewGuid(), ProductId = product.Id, ApprovalStatus = "approved",
            StorageKey = "design/original", FileFormat = "jpeg", ImageUrl = "https://res.cloudinary.com/example/image/upload/v1/design/original.jpeg" };
        var designs = new Mock<IRepository<DesignImage>>();
        designs.Setup(x => x.GetByIdAsync(design.Id, It.IsAny<CancellationToken>())).ReturnsAsync(design);
        var payload = WorkflowJson.Read<ExportJobPayload>(job.Payload);
        job.Payload = WorkflowJson.Write(payload with { Designs = [new(design.Id, design.StorageKey, null, FileFormat: "jpeg")] });
        SetupClaim(fixture);
        fixture.Storage.Setup(x => x.SignRead(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), false)).Returns("https://example.invalid/private");
        var service = new MediaJobService(fixture.Jobs.Object, fixture.Nodes.Object, fixture.Assets.Object, fixture.Videos.Object,
            fixture.Scenes.Object, fixture.Exports.Object, fixture.Items.Object, fixture.State.Object, fixture.Unit.Object,
            fixture.Storage.Object, fixture.Runtime, fixture.Time, TestEntitlements.AllowAll(), designImages: designs.Object);

        var result = await service.ClaimAsync(default);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Assets.Should().ContainSingle(x => x.FileName == $"designs/{design.Id}" && x.Url == design.ImageUrl);
        fixture.Storage.Verify(x => x.SignRead(design.StorageKey, It.IsAny<string>(), It.IsAny<string>(), false), Times.Never);
    }

    [TestMethod]
    public async Task FailAsync_WrongLeaseToken_DoesNotCancelActiveWorker()
    {
        var fixture = RenderFixture();
        var job = fixture.JobRows.Single(); var lease = job.LeaseToken;
        var result = await fixture.MediaService.FailAsync(job.Id, new(Guid.NewGuid(), "unexpected failure"), default);
        result.Error.Code.Should().Be("LeaseLost");
        job.Status.Should().Be("leased");
        job.LeaseToken.Should().Be(lease);
        fixture.RunRows.Single().Status.Should().Be("running");
        fixture.Unit.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task ClaimAsync_ApprovedExport_ReturnsOnlyApprovedVideoThumbnailAndSourceMockup()
    {
        var fixture = await ExportFixtureAsync();
        SetupClaim(fixture);
        fixture.Storage.Setup(x => x.SignRead(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), false)).Returns("https://example.invalid/expiring");
        var result = await fixture.MediaService.ClaimAsync(default);
        result.Value!.Assets.Select(x => x.FileName).Should().BeEquivalentTo($"mockups/{fixture.AssetRows.Single().Id}.png", "video.mp4", "thumbnail.png");
        result.Value.Uploads.Should().BeEmpty();
        fixture.Storage.Verify(x => x.CreateUploadGrant(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        result.Value.Payload.GetProperty("manifest").GetRawText().Should().NotContain("https:").And.NotContain("prompt");
    }

    [TestMethod]
    public async Task ClaimAsync_ExportQueuedWithSceneSources_SendsOnlyTheFinalVideoAndNoSceneSourceOrClip()
    {
        // An export queued before the package stopped carrying scenes still names them: nothing of them is sent.
        var fixture = await ExportFixtureAsync();
        var job = fixture.JobRows.Single();
        var payload = WorkflowJson.Read<ExportJobPayload>(job.Payload);
        var video = fixture.VideoRows.Single();
        var mockup = fixture.AssetRows.Single();
        job.Payload = WorkflowJson.Write(payload with { Sources = new(1, video.Id, "fingerprint", [new(0, mockup.Id, mockup.MetadataRevision,
            mockup.ContentHash!, mockup.StorageKey, mockup.StorageVersion, "clip", "private/clip", "1")]) });
        SetupClaim(fixture);
        fixture.Storage.Setup(x => x.SignRead(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), false)).Returns("https://example.invalid/expiring");

        var result = await fixture.MediaService.ClaimAsync(default);

        result.Value!.Assets.Select(x => x.FileName).Should().BeEquivalentTo($"mockups/{mockup.Id}.png", "video.mp4", "thumbnail.png");
        fixture.Storage.Verify(x => x.SignRead("private/approved-video", "video", "1", false), Times.Once);
        fixture.Storage.Verify(x => x.SignRead("private/clip", It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
    }

    [TestMethod]
    [DataRow("rendered_again")]
    [DataRow("thumbnail_changed")]
    [DataRow("no_file")]
    [DataRow("not_in_payload")]
    public async Task ClaimAsync_FinalVideoMissingOrNotTheApprovedVersion_FailsTheExportClearly(string change)
    {
        var fixture = await ExportFixtureAsync();
        var job = fixture.JobRows.Single();
        var video = fixture.VideoRows.Single();
        switch (change)
        {
            case "rendered_again": video.StorageVersion = "2"; break;
            case "thumbnail_changed": video.ThumbnailStorageVersion = "2"; break;
            case "no_file": video.Status = DeferredRender.VideoReady; break;
            case "not_in_payload":
                job.Payload = WorkflowJson.Write(WorkflowJson.Read<ExportJobPayload>(job.Payload) with { VideoStorageKey = null, VideoStorageVersion = null });
                break;
        }
        SetupClaim(fixture);
        fixture.Storage.Setup(x => x.SignRead(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), false)).Returns("https://example.invalid/expiring");

        var result = await fixture.MediaService.ClaimAsync(default);

        result.Value.Should().BeNull();
        // Trying again cannot bring the approved version back, and the scenes are never rendered in its place.
        job.Status.Should().Be("failed");
        job.ErrorMessage.Should().Contain("approved final video is missing or is no longer the version that was approved");
        fixture.Storage.Verify(x => x.SignRead(It.IsAny<string>(), "video", It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
    }

    [TestMethod]
    public async Task CompleteAsync_FinalVideoRenderedAgainDuringExport_DoesNotPublishZip()
    {
        var fixture = await ExportFixtureAsync();
        var job = fixture.JobRows.Single();
        fixture.VideoRows.Single().StorageVersion = "2";
        SetupVerification(fixture);

        var result = await fixture.MediaService.CompleteAsync(job.Id, LocalExportCompletion(job), default);

        result.Error.Code.Should().Be("FinalVideoChanged");
        fixture.ExportRows.Single().Status.Should().Be("preparing");
        fixture.ItemRows.Single().ItemStatus.Should().Be("pending");
    }

    [TestMethod]
    [DataRow("video_rejected")]
    [DataRow("source_rejected")]
    public async Task ClaimAsync_ExportApprovalRevoked_DoesNotGrantZipUpload(string revoked)
    {
        var fixture = await ExportFixtureAsync();
        SetupClaim(fixture);
        if (revoked == "video_rejected") fixture.VideoRows.Single().ApprovalStatus = "rejected";
        else fixture.AssetRows.Single().ApprovalStatus = "rejected";
        var result = await fixture.MediaService.ClaimAsync(default);
        result.Value.Should().BeNull();
        fixture.JobRows.Single().Status.Should().Be("queued");
        fixture.Storage.Verify(x => x.CreateUploadGrant(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [TestMethod]
    public async Task CompleteAsync_ApprovedExport_MarksOnlyExactPackageReadyAndCompletesRun()
    {
        var fixture = await ExportFixtureAsync();
        var job = fixture.JobRows.Single();
        SetupVerification(fixture);
        var completion = LocalExportCompletion(job);
        var result = await fixture.MediaService.CompleteAsync(job.Id, completion, default);
        result.IsSuccess.Should().BeTrue();
        fixture.ExportRows.Single().Status.Should().Be("ready");
        fixture.ExportRows.Single().StorageKey.Should().Be(completion.StorageKey);
        fixture.ExportRows.Single().StorageProvider.Should().Be("local");
        fixture.ItemRows.Single().ItemStatus.Should().Be("packed");
        fixture.RunRows.Single().Status.Should().Be("completed");
        fixture.RunRows.Single().CompletedAt.Should().Be(WorkflowTestData.Now.UtcDateTime);
        job.Status.Should().Be("succeeded");
        job.LeaseToken.Should().BeNull();
        fixture.LocalExports.Verify(x => x.VerifyAsync(completion.StorageKey, completion.StorageVersion, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    [DataRow("video_rejected", "NotApproved")]
    [DataRow("source_rejected", "SourceChanged")]
    [DataRow("source_revision", "SourceChanged")]
    public async Task CompleteAsync_ExportSourceOrApprovalChanged_DoesNotPublishZip(string reason, string error)
    {
        var fixture = await ExportFixtureAsync();
        var job = fixture.JobRows.Single();
        if (reason == "video_rejected") fixture.VideoRows.Single().ApprovalStatus = "rejected";
        if (reason == "source_rejected") fixture.AssetRows.Single().ApprovalStatus = "rejected";
        if (reason == "source_revision") fixture.AssetRows.Single().MetadataRevision++;
        SetupVerification(fixture);
        var result = await fixture.MediaService.CompleteAsync(job.Id, LocalExportCompletion(job), default);
        result.Error.Code.Should().Be(error);
        fixture.ExportRows.Single().Status.Should().Be("preparing");
        fixture.ItemRows.Single().ItemStatus.Should().Be("pending");
        fixture.RunRows.Single().Status.Should().Be("running");
        fixture.Unit.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    [DataRow("codec")]
    [DataRow("pixel_format")]
    [DataRow("width")]
    [DataRow("height")]
    [DataRow("fps")]
    [DataRow("duration")]
    [DataRow("empty")]
    [DataRow("size_limit")]
    [DataRow("audio")]
    [DataRow("decode")]
    public void ValidQa_InvalidTechnicalProperty_RejectsVideo(string invalid)
    {
        var qa = WorkflowTestData.Qa();
        qa = invalid switch
        {
            "codec" => qa with { Codec = "vp9" },
            "pixel_format" => qa with { PixelFormat = "yuv444p" },
            "width" => qa with { Width = 1079 },
            "height" => qa with { Height = 2159 },
            "fps" => qa with { Fps = 29.98 },
            "duration" => qa with { DurationSeconds = 12.05 },
            "empty" => qa with { Bytes = 0 },
            "size_limit" => qa with { Bytes = 100 * 1024 * 1024 },
            "audio" => qa with { HasAudio = true },
            "decode" => qa with { FullDecode = false },
            _ => throw new ArgumentException(invalid)
        };
        MediaJobService.ValidQa(qa, 12).Should().BeFalse();
    }

    [TestMethod]
    public void ValidQa_ValidBoundaryFrameToleranceAndSize_AcceptsOnlyInRange()
    {
        MediaJobService.ValidQa(WorkflowTestData.Qa(), 12).Should().BeTrue();
        MediaJobService.ValidQa(WorkflowTestData.Qa() with { DurationSeconds = 12.04, Bytes = 100 * 1024 * 1024 - 1 }, 12).Should().BeTrue();
        MediaJobService.ValidQa(WorkflowTestData.Qa() with { DurationSeconds = 12.044 }, 12).Should().BeFalse();
        MediaJobService.ValidQa(null, 12).Should().BeFalse();
    }

    [TestMethod]
    public void ValidQa_TransitionedAiOutput_UsesFractionalRenderedDuration()
    {
        var transitioned = WorkflowTestData.Qa() with { DurationSeconds = 15.6 };

        MediaJobService.ValidQa(transitioned, 15.6).Should().BeTrue();
        MediaJobService.ValidQa(transitioned, 16).Should().BeFalse();
    }

    [TestMethod]
    [DataRow("expired")]
    [DataRow("at_expiry")]
    [DataRow("wrong_token")]
    [DataRow("cancelled_run")]
    [DataRow("cancelled_job")]
    public async Task CompleteAsync_LostLeaseOrCancel_DoesNotVerifyOrPublishArtifact(string reason)
    {
        var fixture = new WorkflowTestData();
        var run = fixture.AddRun(fixture.AddProduct());
        var job = fixture.AddJob(run);
        var token = job.LeaseToken!.Value;
        if (reason == "expired") job.LeaseExpiresAt = WorkflowTestData.Now.AddTicks(-1).UtcDateTime;
        if (reason == "at_expiry") job.LeaseExpiresAt = WorkflowTestData.Now.UtcDateTime;
        if (reason == "wrong_token") token = Guid.NewGuid();
        if (reason == "cancelled_run") run.Status = "cancelled";
        if (reason == "cancelled_job") job.Status = "cancelled";
        var result = await fixture.MediaService.CompleteAsync(job.Id, new(token, WorkflowTestData.OutputKey(job, "video"), "1", null, null, WorkflowTestData.Qa()), default);
        result.Error.Code.Should().Be("LeaseLost");
        fixture.Storage.Verify(x => x.VerifyAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<long?>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.Unit.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        fixture.ExportRows.Should().BeEmpty();
    }

    [TestMethod]
    public async Task HeartbeatAsync_ActiveLease_KeepsProgressMonotonicAndRenewsFromClock()
    {
        var fixture = new WorkflowTestData();
        var run = fixture.AddRun(fixture.AddProduct());
        var job = fixture.AddJob(run);
        fixture.Time.Advance(TimeSpan.FromSeconds(30));
        using var cancellation = new CancellationTokenSource();
        var result = await fixture.MediaService.HeartbeatAsync(job.Id, new(job.LeaseToken!.Value, "Rendering", 20), cancellation.Token);
        result.IsSuccess.Should().BeTrue();
        job.Progress.Should().Be(40);
        job.HeartbeatAt.Should().Be(WorkflowTestData.Now.AddSeconds(30).UtcDateTime);
        job.LeaseExpiresAt.Should().Be(WorkflowTestData.Now.AddMinutes(2).AddSeconds(30).UtcDateTime);
        fixture.NodeRows.Single(x => x.Id == job.WorkflowNodeRunId).Progress.Should().Be(40);
        fixture.NodeRows.Single(x => x.Id == job.WorkflowNodeRunId).Stage.Should().Be("Rendering");
        // One statement on the job: the run the seller's page reads is not locked.
        fixture.State.Verify(x => x.RenewLeaseAsync(job.Id, job.LeaseToken!.Value, "Rendering", 20, WorkflowTestData.Now.AddSeconds(30).UtcDateTime,
            WorkflowTestData.Now.AddMinutes(2).AddSeconds(30).UtcDateTime, MediaJobService.ProgressStep, cancellation.Token), Times.Once);
        fixture.State.Verify(x => x.LockRunAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.Unit.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task HeartbeatAsync_SmallProgressInSameStage_RenewsLeaseWithoutTellingPages()
    {
        var fixture = new WorkflowTestData();
        var notifier = new Mock<IWorkflowRunNotifier>();
        var service = new MediaJobService(fixture.Jobs.Object, fixture.Nodes.Object, fixture.Assets.Object, fixture.Videos.Object, fixture.Scenes.Object,
            fixture.Exports.Object, fixture.Items.Object, fixture.State.Object, fixture.Unit.Object, fixture.Storage.Object, fixture.Runtime, fixture.Time,
            TestEntitlements.AllowAll(), runNotifier: notifier.Object);
        var run = fixture.AddRun(fixture.AddProduct());
        var job = fixture.AddJob(run); job.Stage = "Rendering";
        var node = fixture.NodeRows.Single(x => x.Id == job.WorkflowNodeRunId); node.Stage = "Rendering"; node.Progress = 40;

        (await service.HeartbeatAsync(job.Id, new(job.LeaseToken!.Value, "Rendering", 42), default)).IsSuccess.Should().BeTrue();
        job.Progress.Should().Be(42);
        node.Progress.Should().Be(40);
        notifier.Verify(x => x.ProgressAsync(It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>(), It.IsAny<string?>()), Times.Never);

        (await service.HeartbeatAsync(job.Id, new(job.LeaseToken!.Value, "Rendering", 47), default)).IsSuccess.Should().BeTrue();
        node.Progress.Should().Be(47);
        notifier.Verify(x => x.ProgressAsync(run.Id, null, "Rendering", 47, It.IsAny<CancellationToken>(), "generate-video"), Times.Once);
    }

    [TestMethod]
    [DataRow(-1, "Rendering")]
    [DataRow(101, "Rendering")]
    [DataRow(50, "Unknown")]
    public async Task HeartbeatAsync_InvalidCheckpoint_DoesNotTouchLease(int progress, string stage)
    {
        var fixture = new WorkflowTestData();
        var result = await fixture.MediaService.HeartbeatAsync(Guid.NewGuid(), new(Guid.NewGuid(), stage, progress), default);
        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Be("Invalid progress checkpoint.");
        fixture.Unit.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task HeartbeatAsync_ExpiredLease_DoesNotReviveJob()
    {
        var fixture = new WorkflowTestData();
        var run = fixture.AddRun(fixture.AddProduct());
        var job = fixture.AddJob(run);
        fixture.Time.Advance(TimeSpan.FromMinutes(2));
        var result = await fixture.MediaService.HeartbeatAsync(job.Id, new(job.LeaseToken!.Value, "Rendering", 90), default);
        result.Error.Code.Should().Be("LeaseLost");
        job.Progress.Should().Be(40);
        job.LeaseExpiresAt.Should().Be(WorkflowTestData.Now.AddMinutes(2).UtcDateTime);
    }

    [TestMethod]
    public async Task ClaimAsync_EmptyQueue_ReturnsNoWorkAndCommitsClaimTransaction()
    {
        var fixture = new WorkflowTestData();
        var result = await fixture.MediaService.ClaimAsync(default);
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeNull();
        fixture.Transaction.Verify(x => x.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
        fixture.Storage.Verify(x => x.CreateUploadGrant(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [TestMethod]
    public async Task ClaimAsync_RenderJob_ReturnsUniqueSourcesAndAttemptScopedUploadKeys()
    {
        var fixture = RenderFixture();
        var job = fixture.JobRows.Single();
        SetupClaim(fixture);
        fixture.Storage.Setup(x => x.SignRead(It.IsAny<string>(), "image", It.IsAny<string>(), false)).Returns("https://example.invalid/signed-image");
        fixture.Storage.Setup(x => x.CreateUploadGrant(It.IsAny<string>(), It.IsAny<string>()))
            .Returns((string key, string type) => new UploadGrant("https://example.invalid/upload", new Dictionary<string, string>(), key, type));
        var result = await fixture.MediaService.ClaimAsync(default);
        var claimed = result.Value!;
        claimed.Id.Should().Be(job.Id);
        claimed.LeaseToken.Should().Be(job.LeaseToken!.Value);
        claimed.Assets.Should().HaveCount(1);
        claimed.Assets[0].FileName.Should().Be($"mockups/{fixture.AssetRows.Single().Id}.png");
        claimed.Uploads.Keys.Should().BeEquivalentTo("video", "thumbnail");
        claimed.Uploads["video"].StorageKey.Should().Be(WorkflowTestData.OutputKey(job, "video"));
        claimed.Uploads["thumbnail"].ResourceType.Should().Be("image");
    }

    [TestMethod]
    public async Task ClaimAsync_SourceApprovalChanged_DoesNotReturnUploadGrant()
    {
        var fixture = RenderFixture();
        fixture.AssetRows.Single().ApprovalStatus = "rejected";
        SetupClaim(fixture);
        var result = await fixture.MediaService.ClaimAsync(default);
        result.Value.Should().BeNull();
        fixture.JobRows.Single().Status.Should().Be("queued");
        fixture.JobRows.Single().LeaseToken.Should().BeNull();
        fixture.Storage.Verify(x => x.CreateUploadGrant(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [TestMethod]
    public async Task CompleteAsync_ValidVideoAndThumbnail_PublishesCandidateOnlyToReviewCheckpoint()
    {
        var fixture = RenderFixture();
        var job = fixture.JobRows.Single();
        var completion = Completion(job);
        SetupVerification(fixture);
        var result = await fixture.MediaService.CompleteAsync(job.Id, completion, default);
        result.IsSuccess.Should().BeTrue();
        var video = fixture.VideoRows.Single();
        video.Status.Should().Be("completed");
        video.StorageKey.Should().Be(completion.StorageKey);
        video.ThumbnailStorageKey.Should().Be(completion.ThumbnailStorageKey);
        video.ApprovalStatus.Should().Be("pending");
        using var qaResult = JsonDocument.Parse(video.QaResult);
        qaResult.RootElement.GetProperty("technical").GetProperty("fullDecode").GetBoolean().Should().BeTrue();
        job.Status.Should().Be("succeeded");
        job.LeaseToken.Should().BeNull();
        job.LeaseExpiresAt.Should().BeNull();
        var run = fixture.RunRows.Single();
        run.Status.Should().Be("waiting_for_review");
        run.Revision.Should().Be(8);
        fixture.NodeRows.Single(x => x.NodeType == "review-video").Status.Should().Be("waiting_for_review");
        fixture.ExportRows.Should().BeEmpty();
    }

    [TestMethod]
    public async Task CompleteAsync_ReviewVideoInAutoMode_ApprovesTheVideoAndStartsTheExport()
    {
        var fixture = RenderFixture();
        ReviewAutomatically(fixture);
        var job = fixture.JobRows.Single();
        SetupVerification(fixture);

        var result = await fixture.MediaService.CompleteAsync(job.Id, Completion(job), default);

        result.IsSuccess.Should().BeTrue();
        var video = fixture.VideoRows.Single();
        video.ApprovalStatus.Should().Be("approved");
        video.ApprovedBy.Should().Be(WorkflowTestData.Owner);
        fixture.NodeRows.Single(x => x.NodeType == "review-video").Status.Should().Be("succeeded");
        fixture.NodeRows.Single(x => x.NodeType == "export-zip").Status.Should().Be("running");
        fixture.RunRows.Single().Status.Should().Be("running");
        fixture.ExportRows.Should().ContainSingle();
    }

    [TestMethod]
    public async Task CompleteAsync_AiVideo_SnapshotsOnlyTheStoredClipForThatVideoVersion()
    {
        var fixture = RenderFixture();
        var video = fixture.VideoRows.Single();
        var asset = fixture.AssetRows.Single();
        asset.StorageVersion = "image-v1";
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 12,
            AiScenes: [new AiVideoSceneOptions(MockupId: asset.Id, DurationSeconds: 12)]);
        var board = new VideoStoryboardPlanner().Plan(fixture.ProductRows.Single(), fixture.AssetRows, config).Value;
        var shot = board.AiShots!.Single();
        video.ConfigSnapshot = WorkflowJson.Write(new { config, storyboard = board });
        var job = fixture.JobRows.Single();
        job.Payload = WorkflowJson.Write(new AiRenderJobPayload(video.Id, board,
            [new AiShotJobState(shot.SceneOrder, shot.Fingerprint, DownloadUri: "https://private.invalid/token",
                StorageKey: "private/clip-v1", StorageVersion: "7", Status: "stored")]));
        SetupVerification(fixture);

        var result = await fixture.MediaService.CompleteAsync(job.Id, Completion(job), default);

        result.IsSuccess.Should().BeTrue();
        using var stored = JsonDocument.Parse(video.ConfigSnapshot);
        var source = stored.RootElement.GetProperty("exportSources");
        source.GetProperty("videoId").GetGuid().Should().Be(video.Id);
        source.GetProperty("storyboardFingerprint").GetString().Should().Be(board.Fingerprint);
        var scene = source.GetProperty("scenes")[0];
        scene.GetProperty("imageStorageVersion").GetString().Should().Be("image-v1");
        scene.GetProperty("clipFingerprint").GetString().Should().Be(shot.Fingerprint);
        scene.GetProperty("clipStorageKey").GetString().Should().Be("private/clip-v1");
        scene.GetProperty("clipStorageVersion").GetString().Should().Be("7");
        source.GetRawText().Should().NotContain("https://").And.NotContain("downloadUri");
    }

    [TestMethod]
    public async Task CompleteAsync_TransitionedStoryboard_ValidatesQaAgainstOutputDurationFrames()
    {
        static void SetTransitionedPayload(WorkflowTestData fixture)
        {
            var job = fixture.JobRows.Single();
            var payload = WorkflowJson.Read<RenderJobPayload>(job.Payload);
            var scenes = payload.Storyboard.Scenes.Select((scene, index) => scene with
            { DurationFrames = 240, GenerationStrategy = "ai_shot", Transition = index == 0 ? "none" : "fade" }).ToArray();
            var storyboard = payload.Storyboard with { Mode = "ai_shot", DurationSeconds = 16, Scenes = scenes,
                TransitionOverlapFrames = 12, OutputDurationFrames = 480, AiShots = [] };
            job.Payload = WorkflowJson.Write(new AiRenderJobPayload(payload.VideoId, storyboard, []));
        }

        var validFixture = RenderFixture();
        SetTransitionedPayload(validFixture);
        var validJob = validFixture.JobRows.Single();
        SetupVerification(validFixture);
        var valid = await validFixture.MediaService.CompleteAsync(validJob.Id,
            Completion(validJob) with { Qa = WorkflowTestData.Qa() with { DurationSeconds = 16 } }, default);
        valid.IsSuccess.Should().BeTrue();

        var invalidFixture = RenderFixture();
        SetTransitionedPayload(invalidFixture);
        var invalidJob = invalidFixture.JobRows.Single();
        SetupVerification(invalidFixture);
        var invalid = await invalidFixture.MediaService.CompleteAsync(invalidJob.Id,
            Completion(invalidJob) with { Qa = WorkflowTestData.Qa() with { DurationSeconds = 15.6 } }, default);
        invalid.Error.Message.Should().Be("Video failed technical QA.");
        invalidFixture.VideoRows.Single().Status.Should().Be("queued");
    }

    [TestMethod]
    public async Task CompleteAsync_WrongStorageKey_DoesNotAcceptAnotherAttemptArtifact()
    {
        var fixture = RenderFixture();
        var job = fixture.JobRows.Single();
        var result = await fixture.MediaService.CompleteAsync(job.Id, Completion(job) with { StorageKey = "workflow-media/another-attempt/video" }, default);
        result.Error.Message.Should().Contain("upload grant");
        fixture.VideoRows.Single().Status.Should().Be("queued");
        fixture.Storage.Verify(x => x.VerifyAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<long?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task CompleteAsync_TechnicalQaFails_DoesNotCompleteVideoOrAdvanceRun()
    {
        var fixture = RenderFixture();
        var job = fixture.JobRows.Single();
        SetupVerification(fixture);
        var result = await fixture.MediaService.CompleteAsync(job.Id, Completion(job) with { Qa = WorkflowTestData.Qa() with { HasAudio = true } }, default);
        result.Error.Message.Should().Be("Video failed technical QA.");
        fixture.VideoRows.Single().Status.Should().Be("queued");
        fixture.RunRows.Single().Status.Should().Be("running");
        job.Status.Should().Be("leased");
        fixture.Unit.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task CompleteAsync_SourceRevisionChangedDuringRender_RejectsCandidate()
    {
        var fixture = RenderFixture();
        var job = fixture.JobRows.Single();
        fixture.AssetRows.Single().MetadataRevision++;
        SetupVerification(fixture);
        var result = await fixture.MediaService.CompleteAsync(job.Id, Completion(job), default);
        result.Error.Code.Should().Be("SourceChanged");
        fixture.VideoRows.Single().Status.Should().Be("queued");
        fixture.ExportRows.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow(1, "queued")]
    [DataRow(2, "queued")]
    [DataRow(3, "failed")]
    public async Task FailAsync_AttemptLimit_RequeuesWithBackoffOrFailsCheckpoint(int attempt, string expected)
    {
        var fixture = RenderFixture();
        var job = fixture.JobRows.Single(); job.Attempt = attempt;
        var result = await fixture.MediaService.FailAsync(job.Id, new(job.LeaseToken!.Value, "SECRET_PROVIDER_URL"), default);
        result.IsSuccess.Should().BeTrue();
        job.Status.Should().Be(expected);
        job.LeaseToken.Should().BeNull();
        job.AvailableAt.Should().Be(WorkflowTestData.Now.AddSeconds(attempt * 5).UtcDateTime);
        job.ErrorMessage.Should().NotContain("SECRET_PROVIDER_URL");
        fixture.RunRows.Single().Status.Should().Be(attempt == 3 ? "failed" : "running");
        fixture.VideoRows.Single().Status.Should().Be(attempt == 3 ? "failed" : "queued");
    }

    [TestMethod]
    [DataRow("AiShotRejected")]
    [DataRow("AiShotFailed")]
    public async Task FailAsync_AiSceneGoogleAnsweredWithoutAClip_ShowsItsReasonAndStopsTrying(string code)
    {
        var fixture = RenderFixture();
        var job = fixture.JobRows.Single(); job.Attempt = 1;
        var board = WorkflowJson.Read<RenderJobPayload>(job.Payload).Storyboard;
        job.Payload = WorkflowJson.Write(new AiRenderJobPayload(fixture.VideoRows.Single().Id, board,
            [new AiShotJobState(0, "fingerprint", "models/veo/operations/abc", Status: "failed", Failure: "Audio issue. You have not been charged for this attempt.")]));

        (await fixture.MediaService.FailAsync(job.Id, new(job.LeaseToken!.Value, code), default)).IsSuccess.Should().BeTrue();

        // Asking again by itself would only get the same answer.
        job.Status.Should().Be("failed");
        job.ErrorMessage.Should().Contain("Audio issue. You have not been charged for this attempt.").And.Contain("Retry checkpoint");
        fixture.RunRows.Single().Status.Should().Be("failed");
        fixture.RunRows.Single().ErrorMessage.Should().Be(job.ErrorMessage);
    }

    [TestMethod]
    [DataRow(1, "queued")]
    [DataRow(3, "failed")]
    public async Task FailAsync_GoogleBusyOrOverQuota_WaitsAMinuteThenSaysNothingWasBilled(int attempt, string expected)
    {
        var fixture = RenderFixture();
        var job = fixture.JobRows.Single(); job.Attempt = attempt;
        var board = WorkflowJson.Read<RenderJobPayload>(job.Payload).Storyboard;
        job.Payload = WorkflowJson.Write(new AiRenderJobPayload(fixture.VideoRows.Single().Id, board,
            [new AiShotJobState(0, "fingerprint", Status: "pending", Failure: "Google Veo quota or rate limit reached.")]));

        await fixture.MediaService.FailAsync(job.Id, new(job.LeaseToken!.Value, "AiVideoBusy"), default);

        job.Status.Should().Be(expected);
        // A per-minute limit has reset by the next attempt.
        job.AvailableAt.Should().Be(WorkflowTestData.Now.AddSeconds(attempt * 70).UtcDateTime);
        job.ErrorMessage.Should().Contain("quota or rate limit reached").And.Contain("Nothing was billed");
    }

    [TestMethod]
    public async Task FailAsync_UncertainSubmission_SaysWhatWasKnown()
    {
        var fixture = RenderFixture();
        var job = fixture.JobRows.Single(); job.Attempt = 1;
        var board = WorkflowJson.Read<RenderJobPayload>(job.Payload).Storyboard;
        job.Payload = WorkflowJson.Write(new AiRenderJobPayload(fixture.VideoRows.Single().Id, board,
            [new AiShotJobState(0, "fingerprint", Status: "submitting", Failure: "Google Veo did not answer in time.")]));

        await fixture.MediaService.FailAsync(job.Id, new(job.LeaseToken!.Value, "VeoSubmissionUncertain"), default);

        job.Status.Should().Be("failed");
        job.ErrorMessage.Should().Contain("Google Veo did not answer in time.").And.Contain("Regenerate AI clips");
    }

    [TestMethod]
    public async Task FailAsync_AiSceneWithoutAKnownReason_IsRetriedLikeAnyOtherFailure()
    {
        var fixture = RenderFixture();
        var job = fixture.JobRows.Single(); job.Attempt = 1;

        await fixture.MediaService.FailAsync(job.Id, new(job.LeaseToken!.Value, "AiShotFailed"), default);

        job.Status.Should().Be("queued");
        fixture.RunRows.Single().Status.Should().Be("running");
    }

    [TestMethod]
    public async Task FailAsync_SourceChanged_FailsAtOnceAndSaysWhatToDo()
    {
        var fixture = RenderFixture();
        var job = fixture.JobRows.Single(); job.Attempt = 1;

        await fixture.MediaService.FailAsync(job.Id, new(job.LeaseToken!.Value, "SourceChanged"), default);

        job.Status.Should().Be("failed");
        job.ErrorMessage.Should().Contain("no longer approved");
        fixture.RunRows.Single().Status.Should().Be("failed");
    }

    private static WorkflowTestData RenderFixture()
    {
        var fixture = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(fixture);
        run.Status = "running";
        fixture.NodeRows.Single(x => x.NodeType == "review-video").Status = "pending";
        fixture.VideoRows.Single().Status = "queued";
        var board = new VideoStoryboardPlanner().Plan(fixture.ProductRows.Single(), fixture.AssetRows, new()).Value;
        var job = fixture.AddJob(run);
        job.Payload = WorkflowJson.Write(new RenderJobPayload(fixture.VideoRows.Single().Id, board));
        return fixture;
    }

    /// <summary>Sets the run's Review Video step to approve automatically.</summary>
    private static void ReviewAutomatically(WorkflowTestData fixture)
    {
        var run = fixture.RunRows.Single();
        var definition = WorkflowJson.Read<WorkflowDefinition>(run.DefinitionSnapshot);
        run.DefinitionSnapshot = WorkflowJson.Write(definition with
        {
            Nodes = definition.Nodes.Select(node => node.Type == "review-video"
                ? node with { Config = JsonSerializer.SerializeToElement(new ReviewVideoConfig("auto"), WorkflowJson.Options) }
                : node).ToArray(),
        });
    }

    private static async Task<WorkflowTestData> ExportFixtureAsync()
    {
        var fixture = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(fixture);
        await fixture.RunService.ActionAsync(run.Id, new(7, "approve_video", fixture.VideoRows.Single().Id, 2), default);
        var job = fixture.JobRows.Single(); job.Status = "leased"; job.LeaseToken = Guid.NewGuid();
        job.LeaseExpiresAt = WorkflowTestData.Now.AddMinutes(2).UtcDateTime; job.Attempt = 1;
        return fixture;
    }

    private static void SetupClaim(WorkflowTestData fixture)
    {
        fixture.State.Setup(x => x.ClaimAsync(It.IsAny<DateTime>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DateTime _, Guid token, CancellationToken _) =>
            {
                var job = fixture.JobRows.Single(); job.LeaseToken = token; return job;
            });
    }

    private static void SetupVerification(WorkflowTestData fixture)
    {
        fixture.Storage.Setup(x => x.VerifyAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<long?>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        fixture.LocalExports.Setup(x => x.VerifyAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<long?>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
    }

    private static JobCompletion LocalExportCompletion(MediaJob job) =>
        new(job.LeaseToken!.Value, $"local-export/{job.Id:D}/{job.LeaseToken.Value:D}", new string('a', 64), null, null, null);

    private static JobCompletion Completion(APCS.Domain.Entities.MediaJob job) => new(job.LeaseToken!.Value,
        WorkflowTestData.OutputKey(job, "video"), "1", WorkflowTestData.OutputKey(job, "thumbnail"), "1", WorkflowTestData.Qa());

    [TestMethod]
    public async Task FailAsync_ReleasesSystemAiReservation_OnlyWhenAttemptsAreExhausted()
    {
        var fixture = new WorkflowTestData();
        var run = fixture.AddRun(fixture.AddProduct());
        var job = fixture.AddJob(run);
        job.Attempt = 1;
        job.MaximumAttempts = 2;

        (await fixture.MediaService.FailAsync(job.Id, new(job.LeaseToken!.Value, "ffmpeg transient error"), default)).IsSuccess.Should().BeTrue();
        fixture.State.Verify(x => x.ReleaseSystemAiAsync(job.Id, It.IsAny<CancellationToken>()), Times.Never);

        job.Status = "leased";
        job.LeaseToken = Guid.NewGuid();
        job.LeaseExpiresAt = WorkflowTestData.Now.AddMinutes(2).UtcDateTime;
        job.Attempt = 2;

        (await fixture.MediaService.FailAsync(job.Id, new(job.LeaseToken!.Value, "ffmpeg permanent error"), default)).IsSuccess.Should().BeTrue();
        job.Status.Should().Be("failed");
        fixture.State.Verify(x => x.ReleaseSystemAiAsync(job.Id, It.IsAny<CancellationToken>()), Times.Once);
    }
}
