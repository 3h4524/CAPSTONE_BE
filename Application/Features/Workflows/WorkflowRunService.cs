using System.Text.Json;
using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Moderation;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Features.Entitlements;
using APCS.Application.Features.ListingStreams;
using APCS.Application.Features.Workflows.Validators;
using APCS.Common.Models;
using APCS.Domain.Entities;

namespace APCS.Application.Features.Workflows;

public interface IWorkflowRunService
{
    Task<Result<RunResponse>> StartAsync(Guid workflowId, StartRunRequest request, CancellationToken ct);
    Task<Result<RunResponse>> GetLatestAsync(Guid workflowId, CancellationToken ct);
    Task<Result<IReadOnlyList<VideoRunSummaryResponse>>> ListVideoRunsAsync(Guid workflowId, CancellationToken ct);
    Task<Result<RunResponse>> GetAsync(Guid id, CancellationToken ct);
    Task<Result<RunResponse>> ActionAsync(Guid id, RunActionRequest request, CancellationToken ct);
}

public sealed class WorkflowRunService(ICurrentUser user, IRepository<Workflow> workflows, IRepository<WorkflowRun> runs,
    IRepository<WorkflowNodeRun> nodes, IRepository<Product> products,
    IRepository<PromoVideo> videos, IRepository<MediaJob> jobs, IWorkflowStateRepository state, IUnitOfWork uow,
    WorkflowGraphValidator graph, WorkflowRuntime runtime, GenerateVideoConfigValidator validator,
    WorkflowCapabilityRegistry capabilities, IAiShotQuoteService quotes, TimeProvider time,
    IPlanEntitlementService entitlements, WorkflowPublishConnections publishConnections, ISceneVideoNotifier? sceneNotifier = null,
    IRunTargetConfigResolver? targetResolver = null, IWorkflowRunNotifier? runNotifier = null,
    IContentModerationService? moderation = null, ListingStreamPublisher? listingStreams = null, IRepository<WorkflowNodeAttempt>? attempts = null) : IWorkflowRunService
{
    public async Task<Result<RunResponse>> StartAsync(Guid workflowId, StartRunRequest request, CancellationToken ct)
    {
        var listingStream = listingStreams?.Open(request.ListingStreamId);
        try
        {
            return await StartRunAsync(workflowId, request, listingStream, ct);
        }
        finally
        {
            if (listingStream is not null) await listingStream.EndAsync();
        }
    }

    private async Task<Result<RunResponse>> StartRunAsync(Guid workflowId, StartRunRequest request, ListingStreamWriter? listingStream, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 100)
            return Result.Failure<RunResponse>(Error.Validation("Provide an idempotency key of 1–100 characters."));
        await using var tx = await uow.BeginTransactionAsync(ct);
        await state.LockOwnerAsync(user.UserId!.Value, ct);
        var requestHash = WorkflowJson.Hash(WorkflowJson.Write(new { workflowId, request.ExpectedWorkflowRevision }));
        var existing = (await runs.FindAsync(x => x.UserId == user.UserId && x.IdempotencyKey == request.IdempotencyKey, ct)).SingleOrDefault();
        if (existing != null)
            return existing.RequestHash == requestHash ? Result.Success(await MapAsync(existing, ct)) : Result.Failure<RunResponse>(Error.Conflict("IdempotencyConflict", "Key was used for another request."));
        var workflow = await workflows.GetByIdAsync(workflowId, ct);
        if (workflow is null || workflow.UserId != user.UserId || workflow.DeletedAt != null) return Result.Failure<RunResponse>(Missing());
        if (workflow.Revision != request.ExpectedWorkflowRevision) return Result.Failure<RunResponse>(Stale());
        var definition = WorkflowJson.Read<WorkflowDefinition>(workflow.Definition);
        var error = graph.Validate(definition);
        if (error != null) return Result.Failure<RunResponse>(error);
        if (definition.Nodes.FirstOrDefault(x => x.Type == "generate-video") is { } videoNode)
        {
            // A run with a video is a full run: Free has a few of them a month.
            var fullRun = await entitlements.RequireAllowanceAsync(user.UserId!.Value, UsageAllowances.FullRuns, cancellationToken: ct);
            if (fullRun.IsFailure) return Result.Failure<RunResponse>(fullRun.Error);
            var videoCheck = await CheckVideoPlanAsync(user.UserId!.Value, WorkflowJson.Config<GenerateVideoConfig>(videoNode), ct);
            if (videoCheck.IsFailure) return Result.Failure<RunResponse>(videoCheck.Error);
        }
        if (definition.Nodes.Any(x => x.Type == "export-zip"))
        {
            var exportCheck = await entitlements.RequireFeatureAsync(user.UserId!.Value, PlanFeatures.ZipExport, ct);
            if (exportCheck.IsFailure) return Result.Failure<RunResponse>(exportCheck.Error);
        }
        if (definition.Nodes.Any(x => WorkflowCapabilityRegistry.PublishSteps.Contains(x.Type)))
        {
            var publishCheck = await entitlements.RequireFeatureAsync(user.UserId!.Value, PlanFeatures.WorkflowPublish, ct);
            if (publishCheck.IsFailure) return Result.Failure<RunResponse>(publishCheck.Error);
            // Checked now rather than when the run reaches publishing, after every paid step and both approvals.
            if (await publishConnections.CheckAsync(definition, ct) is { } connectionError)
                return Result.Failure<RunResponse>(connectionError);
        }
        var input = WorkflowJson.Config<ProductInputConfig>(definition.Nodes.Single(x => x.Type == "product-input"));
        var product = await products.GetByIdAsync(input.ProductId, ct);
        if (product is null || product.UserId != user.UserId || product.DeletedAt != null || product.BatchId != input.BatchId)
            return Result.Failure<RunResponse>(Error.NotFound("ProductNotFound", "Product not found in the selected batch."));
        var now = time.GetUtcNow().UtcDateTime;
        var run = new WorkflowRun { Id = Guid.NewGuid(), WorkflowId = workflowId, UserId = product.UserId, ProductId = product.Id,
            WorkflowRevision = workflow.Revision, DefinitionSnapshot = workflow.Definition, Status = "running", Revision = 1,
            IdempotencyKey = request.IdempotencyKey, RequestHash = requestHash, FirstStartedAt = now, CreatedAt = now, UpdatedAt = now };
        await runs.AddAsync(run, cancellationToken: ct);
        foreach (var node in definition.Nodes)
            await nodes.AddAsync(new() { Id = Guid.NewGuid(), WorkflowRunId = run.Id, NodeId = node.Id, NodeType = node.Type,
                Status = "pending", Attempt = 1, InputSnapshot = node.Config.GetRawText(), OutputSnapshot = "{}", CreatedAt = now, UpdatedAt = now }, cancellationToken: ct);
        await uow.SaveChangesAsync(ct);
        await runtime.AdvanceAsync(run, ct, listingStream); await uow.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        if (runNotifier != null) await runNotifier.RunChangedAsync(run, ct);
        return Result.Success(await MapAsync(run, ct));
    }
    // Only reads: it is polled while a video renders, so it must not lock the run the worker writes to. A job that
    // failed without the worker reporting it is caught up in the background (WorkflowRunReconciler).
    public async Task<Result<RunResponse>> GetAsync(Guid id, CancellationToken ct)
    {
        var run = await runs.GetByIdAsync(id, ct);
        if (run is null || run.UserId != user.UserId) return Result.Failure<RunResponse>(Missing());
        return Result.Success(await MapAsync(run, ct));
    }
    public async Task<Result<RunResponse>> GetLatestAsync(Guid workflowId, CancellationToken ct)
    {
        var latest = (await runs.FindAsync(x => x.WorkflowId == workflowId && x.UserId == user.UserId, ct))
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .FirstOrDefault();
        return latest is null
            ? Result.Failure<RunResponse>(Missing())
            : Result.Success(await MapAsync(latest, ct));
    }
    public async Task<Result<IReadOnlyList<VideoRunSummaryResponse>>> ListVideoRunsAsync(Guid workflowId, CancellationToken ct)
    {
        var ownedRuns = (await runs.FindAsync(x => x.WorkflowId == workflowId && x.UserId == user.UserId, ct))
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .ToArray();
        if (ownedRuns.Length == 0) return Result.Success<IReadOnlyList<VideoRunSummaryResponse>>([]);

        var runIds = ownedRuns.Select(x => x.Id).ToArray();
        var generatedVideos = await videos.FindAsync(x => x.WorkflowRunId.HasValue && runIds.Contains(x.WorkflowRunId.Value) &&
            x.DeletedAt == null && x.Status == "completed" && x.StorageKey != null, ct);
        var versionsByRun = generatedVideos
            .GroupBy(x => x.WorkflowRunId!.Value)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var result = ownedRuns
            .Where(run => versionsByRun.ContainsKey(run.Id))
            .Select(run => new VideoRunSummaryResponse(run.Id, run.Status, run.CreatedAt,
                versionsByRun[run.Id].Length, versionsByRun[run.Id].Max(video => video.VersionNumber)))
            .ToArray();
        return Result.Success<IReadOnlyList<VideoRunSummaryResponse>>(result);
    }
    public async Task<Result<RunResponse>> ActionAsync(Guid id, RunActionRequest request, CancellationToken ct)
    {
        var listingStream = listingStreams?.Open(request.ListingStreamId);
        try
        {
            return await ApplyActionAsync(id, request, listingStream, ct);
        }
        finally
        {
            if (listingStream is not null) await listingStream.EndAsync();
        }
    }

    private async Task<Result<RunResponse>> ApplyActionAsync(Guid id, RunActionRequest request, ListingStreamWriter? listingStream, CancellationToken ct)
    {
        // New settings sent with an action (rendering again) are checked once here, before the run is locked, since the
        // check may wait on Gemini; planning and rendering then use them unchecked. Rewriting them to a batch design's
        // images below changes no text.
        if (request.Config != null &&
            await moderation.CheckSellerTextsAsync(request.Config, user.UserId!.Value, ModerationSubjects.AiShot, id, ct) is { } blocked)
            return Result.Failure<RunResponse>(blocked);
        await using var tx = await uow.BeginTransactionAsync(ct);
        var run = await state.LockRunAsync(id, ct);
        if (run is null || run.UserId != user.UserId) return Result.Failure<RunResponse>(Missing());
        if (run.Revision != request.ExpectedRevision) return Result.Failure<RunResponse>(Stale());
        var checkpoints = await nodes.FindAsync(x => x.WorkflowRunId == id, ct);
        // A run that only writes a listing has none of the video steps the actions below work on. One that publishes
        // without a video still waits at Mockup Approval and can retry a failed publish step, but has nothing else.
        var hasVideo = checkpoints.Any(x => x.NodeType == "generate-video");
        var publishesWithoutVideo = !hasVideo && checkpoints.Any(x => WorkflowCapabilityRegistry.PublishSteps.Contains(x.NodeType));
        if (!hasVideo && request.Action is "save_config" or "resume_mockups" or "approve_video" or "reject_video" or "rerender" or "retry" or "regenerate_ai_shot" &&
            !(publishesWithoutVideo && request.Action is "resume_mockups" or "retry"))
            return Result.Failure<RunResponse>(Error.Conflict("InvalidCheckpoint", "This run has no video step."));
        if (publishesWithoutVideo && request.Action == "retry" &&
            !checkpoints.Any(x => WorkflowCapabilityRegistry.PublishSteps.Contains(x.NodeType) && x.Status == "failed"))
            return Result.Failure<RunResponse>(Error.Conflict("InvalidCheckpoint", "This run is not available for the requested action."));
        // Push to Printify runs beside the video, so a retry takes it again on its own, whatever the video is doing;
        // when another step failed too, the retry goes on below with that one.
        var printifyRetry = request.Action == "retry" && run.Status != "cancelled"
            ? checkpoints.SingleOrDefault(x => x.NodeType == WorkflowCapabilityRegistry.PrintifyStep && x.Status == "failed")
            : null;
        var onlyPrintify = printifyRetry is not null && !checkpoints.Any(x => x.Status == "failed" && x != printifyRetry);
        if (printifyRetry is not null)
        {
            printifyRetry.Status = "pending"; printifyRetry.Attempt++; printifyRetry.ErrorMessage = null; printifyRetry.Stage = null;
        }
        if (onlyPrintify)
        {
            // Only a run that failed because of Printify goes back to running: its video part had finished, and the run
            // ends with Printify. Otherwise the video part is still working or waits for the seller (a review, a scene to
            // fix), and is left as it is: advancing it here would plan and queue the video without the seller's go-ahead.
            if (run.Status == "failed")
            {
                run.Status = "running"; run.ErrorMessage = null;
                await runtime.AdvanceAsync(run, ct, listingStream);
            }
            else runtime.RestartPrintify(checkpoints);
        }
        else if (request.Action == "save_config")
        {
            if (request.Config is null)
                return Result.Failure<RunResponse>(Error.Validation("Provide the video's settings to save."));
            if (run.Status is not ("cancelled" or "failed" or "waiting_for_input" or "waiting_for_review"))
                return Result.Failure<RunResponse>(Error.Conflict("InvalidCheckpoint", "Stop the video before saving its settings. A completed run cannot be edited."));
            var config = request.Config;
            if (run.RunGroupId != null && targetResolver != null)
            {
                var resolved = await targetResolver.ResolveForRunAsync(run, config, ct);
                if (resolved.Error != null) return Result.Failure<RunResponse>(Error.Validation(resolved.Error));
                config = resolved.Config;
            }
            if (!capabilities.IsModeEnabled(config.Mode))
                return Result.Failure<RunResponse>(new("UnsupportedVideoMode", "This video mode is unavailable.", ErrorType.Validation));
            var validation = await validator.ValidateAsync(config, ct);
            if (!validation.IsValid)
                return Result.Failure<RunResponse>(Error.Validation(string.Join(" ", validation.Errors.Select(x => x.ErrorMessage))));
            // A deferred final render can still be working while the run waits at Review Video.
            if ((await jobs.FindAsync(x => x.WorkflowRunId == id &&
                    (x.Status == "queued" || x.Status == "leased" || x.Status == AiClipPhase.JobStatus), ct)).Count > 0)
                return Result.Failure<RunResponse>(Error.Conflict("InvalidCheckpoint", "Stop the video before saving its settings."));
            var generate = checkpoints.Single(x => x.NodeType == "generate-video");
            var stored = WorkflowJson.Write(config);
            if (stored != WorkflowJson.Write(WorkflowJson.Read<GenerateVideoConfig>(generate.InputSnapshot)))
            {
                generate.InputSnapshot = stored;
                generate.Attempt++;
                generate.UpdatedAt = time.GetUtcNow().UtcDateTime;
                // Saving does not render or spend an allowance. A stopped run must render changed settings when it
                // resumes, even if its previous video had finished before it was stopped. Stored clips stay reusable.
                if (run.Status == "cancelled")
                    foreach (var step in checkpoints.Where(x => x.NodeType is "generate-video" or "review-video" or "export-zip"))
                    {
                        step.Status = "cancelled"; step.OutputSnapshot = "{}";
                        step.UpdatedAt = time.GetUtcNow().UtcDateTime;
                    }
                else if (generate.Status == "failed") generate.OutputSnapshot = "{}";
            }
        }
        else if (request.Action == "cancel")
        {
            if (run.Status is "completed" or "cancelled") return Result.Failure<RunResponse>(Error.Conflict("RunFinished", "Run is already finished."));
            var cancelledAt = time.GetUtcNow().UtcDateTime;
            run.Status = "cancelled"; run.CompletedAt = cancelledAt;
            foreach (var n in checkpoints.Where(x => x.Status != "succeeded"))
            { n.Status = "cancelled"; n.UpdatedAt = cancelledAt; }
            foreach (var job in await jobs.FindAsync(x => x.WorkflowRunId == id && (x.Status == "queued" || x.Status == "leased" || x.Status == AiClipPhase.JobStatus || x.Status == DeferredRender.JobStatus), ct)) { job.Status = "cancelled"; job.LeaseToken = null; }
            await WorkflowRunStops.EndUnfinishedVideosAsync(videos, run.Id, ct, checkpoints.Any(x => x.NodeType == "generate-video" && x.Status == "succeeded"));
        }
        else if (request.Action == "resume")
        {
            var resumed = await ResumeAsync(run, checkpoints, request, listingStream, ct);
            if (resumed.IsFailure) return Result.Failure<RunResponse>(resumed.Error);
        }
        else if (request.Action == "resume_mockups")
        {
            if (run.Status != "waiting_for_input") return Result.Failure<RunResponse>(Error.Conflict("InvalidCheckpoint", "Run is not waiting for mockups."));
            var gate = checkpoints.Single(x => x.NodeType == "approval-gate");
            var definition = WorkflowJson.Read<WorkflowDefinition>(run.DefinitionSnapshot);
            var config = WorkflowJson.Config<MockupConfig>(definition.Nodes.Single(x => x.Type == "apply-mockup"));
            // Without a video the approved mock-ups go to the publish steps, and nothing here is paid for.
            var generate = checkpoints.SingleOrDefault(x => x.NodeType == "generate-video");
            var videoConfig = generate is null ? null : WorkflowJson.Read<GenerateVideoConfig>(generate.InputSnapshot);
            var approved = await runtime.ApprovedAssetsAsync(run, config, videoConfig, ct);
            if (approved.Count == 0) return Result.Failure<RunResponse>(Error.Conflict("WaitingForInput", "Select and approve at least one current mockup or keyframe."));
            if (videoConfig is not null)
            {
                var consent = await quotes.VerifyAsync(run, videoConfig, request.AiShotQuoteToken, false, null, ct);
                if (consent.IsFailure) return Result.Failure<RunResponse>(consent.Error);
            }
            gate.Status = "succeeded"; gate.OutputSnapshot = WorkflowJson.Write(new { mockupIds = approved.Select(x => x.Id), revisions = approved.Select(x => x.MetadataRevision) });
            run.Status = "running"; await runtime.AdvanceAsync(run, ct, listingStream);
        }
        else if (request.Action == "retry_listing")
        {
            if (checkpoints.SingleOrDefault(x => x.NodeType == "generate-listing") is not { Status: "failed" })
                return Result.Failure<RunResponse>(Error.Conflict("InvalidCheckpoint", "Listing content is not waiting for a retry."));
            // Writing the listing keeps this run locked while Gemini answers, and a render in progress has to
            // renew its lease against the same run in the meantime.
            if (run.Status is "running" or "cancelled")
                return Result.Failure<RunResponse>(Error.Conflict("InvalidCheckpoint", "Retry the listing once the video step is waiting for you or has finished."));
            await runtime.RetryListingAsync(run, checkpoints, ct, listingStream);
        }
        else if (request.Action is "approve_video" or "reject_video")
        {
            if (run.Status != "waiting_for_review") return Result.Failure<RunResponse>(Error.Conflict("InvalidCheckpoint", "Run is not waiting for video review."));
            var review = checkpoints.Single(x => x.NodeType == "review-video");
            var expected = WorkflowJson.Read<VideoPointer>(review.OutputSnapshot);
            var video = request.VideoId.HasValue ? await videos.GetByIdAsync(request.VideoId.Value, ct) : null;
            if (video == null || video.Id != expected.VideoId || video.WorkflowRunId != id || video.ReviewRevision != request.ReviewRevision || !DeferredRender.CanBeReviewed(video))
                return Result.Failure<RunResponse>(Stale());
            video.ApprovalStatus = request.Action == "approve_video" ? "approved" : "rejected";
            video.ReviewRevision++; video.ApprovedBy = request.Action == "approve_video" ? user.UserId : null;
            video.ApprovedAt = request.Action == "approve_video" ? time.GetUtcNow().UtcDateTime : null;
            review.OutputSnapshot = WorkflowJson.Write(new VideoPointer(video.Id));
            // A video that has no file yet is rendered in the background as soon as it is approved, when a step needs the file, so that it is
            // usually done by the time the run gets there (in a batch: before Continue).
            if (request.Action == "approve_video" && video.Status == DeferredRender.VideoReady && VideoRenderDemand.Requires(checkpoints))
                await runtime.RequestFinalRenderAsync(run, video, ct);
            // In a batch the seller decides on every video, then Continue goes on with them all at once
            // (WorkflowRunGroupService.ContinueReviewAsync): until then a decision can be changed. A single run goes on
            // as soon as its video is approved.
            if (request.Action == "approve_video" && run.RunGroupId is null) { review.Status = "succeeded"; run.Status = "running"; await runtime.AdvanceAsync(run, ct, listingStream); }
            else { review.Status = "waiting_for_review"; run.Status = "waiting_for_review"; }
        }
        else if (request.Action == "retry" && checkpoints.FirstOrDefault(x => WorkflowCapabilityRegistry.PublishSteps.Contains(x.NodeType) && x.Status == "failed") is { } failedPublish)
        {
            // Only publishing failed: the approved package stays as it is and the publish step runs again. Pushing the
            // same product to Printify again finds the product it already made instead of making a second one.
            if (run.Status != "failed") return Result.Failure<RunResponse>(Error.Conflict("InvalidCheckpoint", "This run is not available for the requested action."));
            failedPublish.Status = "pending"; failedPublish.Attempt++; failedPublish.ErrorMessage = null; failedPublish.Stage = null;
            run.Status = "running"; run.ErrorMessage = null;
            await runtime.AdvanceAsync(run, ct, listingStream);
        }
        else if (request.Action is "rerender" or "retry" or "regenerate_ai_shot")
        {
            var generate = checkpoints.Single(x => x.NodeType == "generate-video");
            var reopenCancelledScene = run.Status == "cancelled" && request.Action == "regenerate_ai_shot" &&
                request.SceneOrder.HasValue && generate.Status == "succeeded" &&
                checkpoints.Where(x => x.NodeType is "product-input" or "apply-mockup" or "approval-gate")
                    .All(x => x.Status == "succeeded");
            if (run.Status is not ("waiting_for_review" or "failed" or "waiting_for_input") && !reopenCancelledScene)
                return Result.Failure<RunResponse>(Error.Conflict("InvalidCheckpoint", "This run is not available for the requested action."));
            if (reopenCancelledScene)
            {
                var completedJob = (await jobs.FindAsync(x => x.WorkflowNodeRunId == generate.Id && x.Kind == "render", ct)).SingleOrDefault();
                try
                {
                    var payload = completedJob is null ? null : WorkflowJson.Read<AiRenderJobPayload>(completedJob.Payload);
                    if (payload?.AiShotStates?.Any(item => item.SceneOrder == request.SceneOrder && item.Status == "stored" &&
                            !string.IsNullOrEmpty(item.StorageKey) && !string.IsNullOrEmpty(item.StorageVersion)) != true)
                        return Result.Failure<RunResponse>(Error.Conflict("SceneNotStored", "The selected scene has no stored clip to regenerate."));
                    if (payload.Storyboard?.AiShots is not { Count: > 0 } previousShots ||
                        previousShots.All(shot => shot.SceneOrder != request.SceneOrder) ||
                        previousShots.Any(shot => payload.AiShotStates.All(item => item.SceneOrder != shot.SceneOrder || item.Fingerprint != shot.Fingerprint ||
                            item.Status != "stored" || string.IsNullOrEmpty(item.StorageKey) || string.IsNullOrEmpty(item.StorageVersion))))
                        return Result.Failure<RunResponse>(Error.Conflict("OtherScenesIncomplete", "Finish the other AI scenes before replacing this clip."));
                }
                catch (JsonException)
                {
                    return Result.Failure<RunResponse>(Error.Conflict("SceneNotStored", "The selected scene has no stored clip to regenerate."));
                }
            }
            // A child run of a batch makes one design's video: settings sent from the canvas name the preview
            // product's images, so they are rewritten to this design's before anything else reads them.
            if (request.Config != null && run.RunGroupId != null && targetResolver != null)
            {
                var resolved = await targetResolver.ResolveForRunAsync(run, request.Config, ct);
                if (resolved.Error != null) return Result.Failure<RunResponse>(Error.Validation(resolved.Error));
                request = request with { Config = resolved.Config };
            }
            if (request.Config != null)
            {
                if (!capabilities.IsModeEnabled(request.Config.Mode)) return Result.Failure<RunResponse>(new("UnsupportedVideoMode", "This video mode is unavailable.", ErrorType.Validation));
                var validation = await validator.ValidateAsync(request.Config, ct);
                if (!validation.IsValid) return Result.Failure<RunResponse>(Error.Validation(string.Join(" ", validation.Errors.Select(x => x.ErrorMessage))));
            }
            if (request.Action is "rerender" or "regenerate_ai_shot" && request.ExpectedStoryboardFingerprint != null)
            {
                var candidateConfig = request.Config ?? WorkflowJson.Read<GenerateVideoConfig>(generate.InputSnapshot);
                var preview = await runtime.PlanAsync(run, candidateConfig, ct);
                if (preview.IsFailure) return Result.Failure<RunResponse>(preview.Error);
                if (!string.Equals(preview.Value.Fingerprint, request.ExpectedStoryboardFingerprint, StringComparison.Ordinal))
                    return Result.Failure<RunResponse>(Error.Conflict("StoryboardChanged", "Storyboard changed. Preview again before rendering."));
            }
            var selectedConfig = request.Config ?? WorkflowJson.Read<GenerateVideoConfig>(generate.InputSnapshot);
            // Export ZIP is optional: a run without it has only the video to make again.
            var export = checkpoints.SingleOrDefault(x => x.NodeType == "export-zip");
            var failedExportOnly = request.Action == "retry" && export is { Status: "failed" };
            if (!failedExportOnly)
            {
                if (request.Action == "regenerate_ai_shot" && selectedConfig.Mode != "ai_shot")
                    return Result.Failure<RunResponse>(Error.Validation("Regeneration requires AI Shot mode."));
                if (request.SceneOrder.HasValue && request.Action != "regenerate_ai_shot")
                    return Result.Failure<RunResponse>(Error.Validation("A scene can only be selected for AI clip regeneration."));
                var videoCheck = await CheckVideoPlanAsync(run.UserId, selectedConfig, ct);
                if (videoCheck.IsFailure) return Result.Failure<RunResponse>(videoCheck.Error);
                var consent = await quotes.VerifyAsync(run, selectedConfig, request.AiShotQuoteToken, request.Action == "regenerate_ai_shot", request.SceneOrder, ct);
                if (consent.IsFailure) return Result.Failure<RunResponse>(consent.Error);
            }
            if (failedExportOnly) export!.Status = "pending";
            else
            {
                // A retry sends the settings on the canvas too. Only settings that differ from the run's make a new
                // video version; the same ones carry on with the version that failed.
                var configChanged = request.Config != null &&
                    WorkflowJson.Write(request.Config) != WorkflowJson.Write(WorkflowJson.Read<GenerateVideoConfig>(generate.InputSnapshot));
                if (request.Config != null) generate.InputSnapshot = WorkflowJson.Write(request.Config);
                generate.Status = "pending"; if (request.Action is "rerender" or "regenerate_ai_shot" || configChanged) generate.Attempt++; generate.OutputSnapshot = "{}"; generate.ErrorMessage = null;
                if (request.Action == "regenerate_ai_shot")
                {
                    await MediaWorkflowAttempt.QueueRegenerationAsync(attempts, generate.Id, time.GetUtcNow().UtcDateTime, ct);
                    var previousJob = (await jobs.FindAsync(x => x.WorkflowNodeRunId == generate.Id && x.Kind == "render", ct)).SingleOrDefault();
                    if (previousJob is not null && request.SceneOrder.HasValue)
                    {
                        try
                        {
                            var payload = WorkflowJson.Read<AiRenderJobPayload>(previousJob.Payload);
                            previousJob.Payload = WorkflowJson.Write(payload with
                            {
                                TargetSceneOrder = request.SceneOrder.Value,
                                AiShotStates = payload.AiShotStates.Select(item =>
                                    item.SceneOrder == request.SceneOrder.Value
                                        ? new AiShotJobState(item.SceneOrder, item.Fingerprint)
                                        : item).ToArray()
                            });
                        }
                        catch (JsonException) { previousJob.Payload = "{}"; }
                    }
                    else if (previousJob is not null) previousJob.Payload = "{}";
                }
                checkpoints.Single(x => x.NodeType == "review-video").Status = "pending";
                if (export is not null) export.Status = "pending";
            }
            foreach (var job in await jobs.FindAsync(x => x.WorkflowRunId == id && x.Status == "failed", ct)) job.Status = "cancelled";
            run.Status = "running"; run.ErrorMessage = null; if (reopenCancelledScene) run.CompletedAt = null;
            await runtime.AdvanceAsync(run, ct, listingStream);
        }
        else return Result.Failure<RunResponse>(Error.Validation("Unknown run action."));
        run.Revision++; run.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await uow.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        if (sceneNotifier != null) await sceneNotifier.ChangedAsync(run.Id, ct);
        if (runNotifier != null) await runNotifier.RunChangedAsync(run, ct);
        return Result.Success(await MapAsync(run, ct));
    }
    private async Task<RunResponse> MapAsync(WorkflowRun run, CancellationToken ct) => new(run.Id, run.WorkflowId, run.ProductId, run.Status,
        run.Revision, run.WorkflowRevision, run.CreatedAt, run.ErrorMessage,
        (await nodes.FindAsync(x => x.WorkflowRunId == run.Id, ct)).Select(x => new NodeRunResponse(x.Id, x.NodeId, x.NodeType, x.Status, x.Attempt, x.Stage, x.Progress, x.ErrorMessage, JsonSerializer.Deserialize<JsonElement>(x.OutputSnapshot))).ToArray(),
        run.RunGroupId, run.ArtworkGroupKey);

    private Task<Result> CheckVideoPlanAsync(Guid userId, GenerateVideoConfig config, CancellationToken ct) =>
        VideoPlanChecks.CheckAsync(entitlements, userId, config, 1, ct);

    /// <summary>
    /// Goes on with a stopped run from the step it stopped at, keeping what it had made: finished steps stay finished and
    /// stored AI clips are used again. Settings sent with it (a scene made longer...) replace the video's: only the
    /// clips they change are made again. Nothing asks for a second confirmation of the cost.
    /// </summary>
    private async Task<Result> ResumeAsync(WorkflowRun run, IReadOnlyList<WorkflowNodeRun> checkpoints, RunActionRequest request,
        ListingStreamWriter? listingStream, CancellationToken ct)
    {
        if (run.Status != "cancelled")
            return Result.Failure(Error.Conflict("InvalidCheckpoint", "Only a stopped run can be resumed."));
        // A stopped run is not counted against the plan (see UsageAllowanceService): going on with it counts again,
        // unless another run of its batch run still counts for the full run.
        var generate = checkpoints.SingleOrDefault(x => x.NodeType == "generate-video");
        if (generate is not null && !await GroupStillCountsAsync(run, ct))
        {
            var fullRun = await entitlements.RequireAllowanceAsync(run.UserId, UsageAllowances.FullRuns, cancellationToken: ct);
            if (fullRun.IsFailure) return fullRun;
        }
        var now = time.GetUtcNow().UtcDateTime;
        if (generate is not null)
        {
            var config = request.Config;
            // A run of a batch makes one design's video: settings sent from the canvas name the preview product's images.
            if (config != null && run.RunGroupId != null && targetResolver != null)
            {
                var resolved = await targetResolver.ResolveForRunAsync(run, config, ct);
                if (resolved.Error != null) return Result.Failure(Error.Validation(resolved.Error));
                config = resolved.Config;
            }
            if (config != null)
            {
                if (!capabilities.IsModeEnabled(config.Mode)) return Result.Failure(new("UnsupportedVideoMode", "This video mode is unavailable.", ErrorType.Validation));
                var validation = await validator.ValidateAsync(config, ct);
                if (!validation.IsValid) return Result.Failure(Error.Validation(string.Join(" ", validation.Errors.Select(x => x.ErrorMessage))));
            }
            var current = WorkflowJson.Read<GenerateVideoConfig>(generate.InputSnapshot);
            var changed = config != null && WorkflowJson.Write(config) != WorkflowJson.Write(current);
            // A video that was finished before the stop is kept unless its settings changed.
            if (generate.Status != "succeeded" || changed)
            {
                var selected = config ?? current;
                var videoCheck = await CheckVideoPlanAsync(run.UserId, selected, ct);
                if (videoCheck.IsFailure) return videoCheck;
                var consent = await quotes.VerifyAsync(run, selected, request.AiShotQuoteToken, false, null, ct);
                if (consent.IsFailure) return consent;
                if (changed)
                {
                    generate.InputSnapshot = WorkflowJson.Write(selected);
                    generate.Attempt++;
                }
                generate.Status = "cancelled"; generate.OutputSnapshot = "{}";
                foreach (var step in checkpoints.Where(x => x.NodeType is "review-video" or "export-zip")) step.Status = "cancelled";
            }
        }
        WorkflowRunStops.Reopen(run, checkpoints, now);
        if (run.RunGroupId is Guid groupId && await state.LockRunGroupAsync(groupId, ct) is { Status: "cancelled" } group)
        {
            // Going on with one design's run brings its stopped batch run back to running, or to Mockup Approval when it was
            // stopped there with other designs still to start: their runs are started from there.
            group.Status = WorkflowRunGroupService.StoppedAtMockupApproval(group) ? "waiting_for_targets" : "running";
            group.CompletedAt = null; group.Revision++; group.UpdatedAt = now;
        }
        run.Status = "running";
        await runtime.AdvanceAsync(run, ct, listingStream);
        return Result.Success();
    }

    /// <summary>Whether another run of the same batch run is still counted as its full run (not stopped or failed).</summary>
    private async Task<bool> GroupStillCountsAsync(WorkflowRun run, CancellationToken ct) =>
        run.RunGroupId is Guid groupId &&
        (await runs.FindAsync(x => x.RunGroupId == groupId && x.Id != run.Id && x.Status != "cancelled" && x.Status != "failed", ct)).Count > 0;

    private static Error Missing() => Error.NotFound("WorkflowRunNotFound", "Workflow run not found.");
    private static Error Stale() => Error.Conflict("StaleRevision", "The workflow or video changed. Reload before continuing.");
}
public sealed record VideoPointer(Guid VideoId);
