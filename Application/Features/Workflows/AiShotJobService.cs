using APCS.Application.Abstractions.AI;
using APCS.Application.Abstractions.Moderation;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.Entitlements;
using APCS.Application.Features.Moderation;
using APCS.Application.Features.Moderation.Common;
using APCS.Common.Models;
using APCS.Domain.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace APCS.Application.Features.Workflows;

/// <summary>Lease-bound request for processing an AI scene.</summary>
public sealed record AiShotLeaseRequest(Guid LeaseToken);
/// <summary>Lease-bound confirmation that a generated clip was uploaded to private storage.</summary>
public sealed record AiShotStoredRequest(Guid LeaseToken, string StorageKey, string StorageVersion);
/// <summary>Progress of a single external AI video operation.</summary>
public sealed record AiShotProgressResponse(string Status, string? Message = null);

public interface IAiShotJobService
{
    Task<Result<AiShotProgressResponse>> StartAsync(Guid jobId, int sceneOrder, AiShotLeaseRequest request, CancellationToken ct);
    Task<Result<AiShotProgressResponse>> PollAsync(Guid jobId, int sceneOrder, AiShotLeaseRequest request, CancellationToken ct);
    Task<Result<byte[]>> DownloadAsync(Guid jobId, int sceneOrder, AiShotLeaseRequest request, CancellationToken ct);
    Task<Result> StoredAsync(Guid jobId, int sceneOrder, AiShotStoredRequest request, CancellationToken ct);

    /// <summary>Submits a scene of a job whose clips the API makes itself (<c>generating_clips</c>), with no worker lease.</summary>
    Task<Result<AiShotProgressResponse>> StartClipAsync(Guid jobId, int sceneOrder, CancellationToken ct);
    /// <summary>Asks the provider how far a scene of a <c>generating_clips</c> job is.</summary>
    Task<Result<AiShotProgressResponse>> PollClipAsync(Guid jobId, int sceneOrder, CancellationToken ct);
    /// <summary>Downloads a finished scene of a <c>generating_clips</c> job and keeps it in private storage.</summary>
    Task<Result> StoreClipAsync(Guid jobId, int sceneOrder, CancellationToken ct);

    /// <summary>
    /// The provider called back to say this operation of a <c>generating_clips</c> job finished: the scene is asked about on
    /// the next pass instead of waiting its turn. True when a scene being made matched; a call about an operation the scene
    /// no longer waits on (made again since, already ready) changes nothing.
    /// </summary>
    Task<Result<bool>> AnnounceClipAsync(Guid jobId, int sceneOrder, string operationName, CancellationToken ct);
}

public sealed class AiShotJobService(IRepository<MediaJob> jobs, IRepository<MockupImage> assets,
    IAiVideoCredentialResolver videoCredentials, IWorkflowStateRepository state, IUnitOfWork uow,
    IMediaStorage storage, IVeoVideoProvider provider, TimeProvider time,
    IAiVideoGenerationStrategyFactory? providerFactory = null, ILogger<AiShotJobService>? logger = null,
    ISceneVideoNotifier? sceneNotifier = null, ISystemApiKeyPool? systemKeys = null,
    AiVideoCallbackUrls? callbacks = null, IPlanEntitlementService? entitlements = null,
    SystemPlanUsage? systemPlanUsage = null, IOptions<AiClipPhaseSettings>? clipPhase = null) : IAiShotJobService
{
    private readonly AiClipPhaseSettings clipSettings = clipPhase?.Value ?? new();
    /// <summary>How often one scene is sent again without asking, and only after its provider said the dropped clip was free.</summary>
    public const int MaximumResubmissions = 1;

    public Task<Result<AiShotProgressResponse>> StartAsync(Guid jobId, int sceneOrder, AiShotLeaseRequest request, CancellationToken ct) =>
        StartCoreAsync(jobId, sceneOrder, request.LeaseToken, ct);

    public Task<Result<AiShotProgressResponse>> StartClipAsync(Guid jobId, int sceneOrder, CancellationToken ct) =>
        StartCoreAsync(jobId, sceneOrder, null, ct);

    /// <param name="token">The worker's lease, or null when the API makes the clips of a <c>generating_clips</c> job itself.</param>
    private async Task<Result<AiShotProgressResponse>> StartCoreAsync(Guid jobId, int sceneOrder, Guid? token, CancellationToken ct)
    {
        AiShotPlan shot;
        MediaJob job;
        var submissionId = Guid.NewGuid();
        await using (var tx = await uow.BeginTransactionAsync(ct))
        {
            var loaded = await LoadAsync(jobId, sceneOrder, token, ct);
            if (loaded == null) return Result.Failure<AiShotProgressResponse>(LeaseError());
            (job, var payload, var item) = loaded.Value;
            if (item.Status == "stored") return Result.Success(new AiShotProgressResponse("stored"));
            if (item.OperationName != null) return Result.Success(new AiShotProgressResponse(item.Status));
            if (AiClipPhasePlanner.SubmissionInFlight(item, time.GetUtcNow().UtcDateTime, clipSettings))
                return Result.Success(new AiShotProgressResponse("submitting"));
            if (item.Status != "pending") return Result.Failure<AiShotProgressResponse>(Error.Conflict("AiVideoSubmissionUncertain", "The video provider may have received this request. It will not be sent again automatically."));
            shot = payload.Storyboard.AiShots!.Single(x => x.SceneOrder == sceneOrder);
            var scene = payload.Storyboard.Scenes.Single(x => x.SceneOrder == sceneOrder);
            var source = await assets.GetByIdAsync(shot.MockupId, ct);
            if (source is null || source.ContentHash != shot.SourceHash || source.ApprovalStatus != "approved" || source.MetadataRevision != scene.SourceRevision || source.ApprovedRevision != scene.SourceRevision)
                return Result.Failure<AiShotProgressResponse>(Error.Conflict("SourceChanged", "AI Shot source changed or is no longer approved."));
            // The immutable scene source itself is checked above by id, hash, revision and approval.
            // Re-checking the prompt, references or original image would reject a valid approved
            // keyframe after harmless workflow edits and could strand an already paid run.
            if (payload.EnforceSystemClipQuota)
            {
                var plan = entitlements is null ? null : await entitlements.GetAsync(job.UserId, ct);
                if (plan?.IsTrial == true)
                {
                    if (systemPlanUsage is null)
                    {
                        var error = SystemPlanUsage.ConfigurationMissing("AI clip");
                        Replace(job, payload, item with { Status = "failed", Failure = error.Message });
                        await uow.SaveChangesAsync(ct);
                        await tx.CommitAsync(ct);
                        if (sceneNotifier != null) await sceneNotifier.ChangedAsync(job.WorkflowRunId, ct);
                        return Result.Failure<AiShotProgressResponse>(error);
                    }

                    var trialReservation = await systemPlanUsage.ReserveAsync(job.UserId, "clip",
                        PlanFeatures.DailyAiClipCap, PlanFeatures.MonthlyAiClips, ct);
                    if (trialReservation.IsFailure)
                    {
                        Replace(job, payload, item with { Status = "failed", Failure = trialReservation.Error.Message });
                        await uow.SaveChangesAsync(ct);
                        await tx.CommitAsync(ct);
                        if (sceneNotifier != null) await sceneNotifier.ChangedAsync(job.WorkflowRunId, ct);
                        return Result.Failure<AiShotProgressResponse>(trialReservation.Error);
                    }

                    item = item with { QuotaReservationId = trialReservation.Value };
                }
                else
                {
                var limits = plan?.ConfiguredSystemQuota(PlanFeatures.DailyAiClipCap, PlanFeatures.MonthlyAiClips);
                if (limits is not { } quotaLimits)
                {
                    var error = SystemPlanUsage.ConfigurationMissing("AI clip");
                    Replace(job, payload, item with { Status = "failed", Failure = error.Message });
                    await uow.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);
                    if (sceneNotifier != null) await sceneNotifier.ChangedAsync(job.WorkflowRunId, ct);
                    return Result.Failure<AiShotProgressResponse>(error);
                }
                var reservation = Guid.NewGuid();
                var reserved = await state.TryReserveSystemAiAsync(reservation, job.UserId,
                    time.GetUtcNow().UtcDateTime, "clip", quotaLimits.Daily, quotaLimits.Monthly, ct);
                if (!reserved)
                {
                    var message = $"Your plan includes {quotaLimits.Daily?.ToString() ?? "unlimited"} AI {(quotaLimits.Daily == 1 ? "clip" : "clips")} per UTC day and {quotaLimits.Monthly?.ToString() ?? "unlimited"} per UTC month. Try again after your allowance resets.";
                    Replace(job, payload, item with { Status = "failed", Failure = message });
                    await uow.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);
                    if (sceneNotifier != null) await sceneNotifier.ChangedAsync(job.WorkflowRunId, ct);
                    return Result.Failure<AiShotProgressResponse>(Error.Conflict("SystemAiClipQuotaReached", message));
                }
                item = item with { QuotaReservationId = reservation };
                }
            }
            Replace(job, payload, item with { Status = "submitting", Failure = null,
                SubmissionId = submissionId, SubmissionStartedAt = time.GetUtcNow().UtcDateTime });
            await uow.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            if (sceneNotifier != null) await sceneNotifier.ChangedAsync(job.WorkflowRunId, ct);
        }
        // A provider the platform holds several keys for takes one of them that has some of today's limit left; the
        // use is given back below whenever the provider made nothing.
        ISystemApiKeyLease? lease = null;
        if (systemKeys?.HasKeys(shot.ProviderKey) == true)
        {
            try { lease = await systemKeys.AcquireAsync(shot.ProviderKey, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                await MarkAsync(jobId, sceneOrder, submissionId, "pending", null, CancellationToken.None);
                throw;
            }
            if (lease is null)
            {
                var providerName = ProviderName(shot.ProviderKey);
                var usedUp = $"{providerName} has made as many clips as the platform allows today. Try again tomorrow.";
                logger?.LogWarning("AI scene {Scene} of job {Job} found every system {Provider} key used up for today", sceneOrder, jobId, providerName);
                await MarkAsync(jobId, sceneOrder, submissionId, "pending", usedUp, CancellationToken.None);
                return Result.Failure<AiShotProgressResponse>(Error.Failure("AiVideoDailyLimitReached", usedUp));
            }
        }
        await using var heldKey = lease;
        string key;
        try { key = lease?.ApiKey ?? await KeyAsync(job.UserId, shot.ProviderKey, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Nothing was sent: the scene is put back, or the next attempt would take it for a half-sent request.
            await MarkAsync(jobId, sceneOrder, submissionId, "pending", null, CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            // Nothing has been sent yet; the configured credential must be restored before a retry can work.
            logger?.LogWarning(ex, "AI scene {Scene} of job {Job} has no usable {Provider} key", sceneOrder, jobId, shot.ProviderKey);
            var missing = string.Equals(shot.ProviderKey, AiVideoModel.ProviderKey, StringComparison.OrdinalIgnoreCase)
                ? "AI video is temporarily unavailable because the system MiniMax API key is not configured."
                : $"The connected {shot.ProviderKey} API key is missing or failed its last check. Reconnect it, then retry.";
            await MarkAsync(jobId, sceneOrder, submissionId, "failed", missing, CancellationToken.None);
            return Result.Failure<AiShotProgressResponse>(Error.Validation(missing));
        }
        // The compiled prompt is not checked again here: it is the platform's template and rules around the seller's own
        // scene text, which was checked when the workflow was saved and when the storyboard was planned.

        // Only the clips the API makes itself are called back about: a worker holding a lease follows its own scenes.
        var callbackUrl = token is null ? callbacks?.For(jobId, sceneOrder) : null;
        string operation;
        try
        {
            var source = (await assets.GetByIdAsync(shot.MockupId, ct))!;
            var sourceUrl = storage.SignRead(source.StorageKey, "image", source.StorageVersion);
            var aspect = ReadAspect(job.Payload, shot);
            var people = shot.Preset is "lifestyle_motion" or "product_in_use" or "lifestyle_in_use" or "creator_pov_ugc" or "everyday_story_moment" or
                AiVideoPromptCompiler.ProductOnModelReferenceCode;
            // A reference shot sends the approved image as a reference to the product, not as its opening frame, and its
            // background image after it as the location.
            operation = shot.ImageRole == AiShotImageRoles.Reference
                ? shot.BackgroundImageUrl is { } backgroundUrl
                    ? await ProviderFor(shot).StartAsync(key, sourceUrl, shot.Prompt, aspect, shot.DurationSeconds, people, null, callbackUrl, true, backgroundUrl, ct)
                    : await ProviderFor(shot).StartAsync(key, sourceUrl, shot.Prompt, aspect, shot.DurationSeconds, people, null, callbackUrl, true, ct)
                : callbackUrl is null
                ? await ProviderFor(shot).StartAsync(key, sourceUrl, shot.Prompt, aspect, shot.DurationSeconds, people, shot.SourceCrop, ct)
                : await ProviderFor(shot).StartAsync(key, sourceUrl, shot.Prompt, aspect, shot.DurationSeconds, people, shot.SourceCrop, callbackUrl, ct);
        }
        // Every provider HTTP error below means it made no operation: nothing is being generated or billed, so
        // only a request whose outcome is really unknown (no answer, or an answer that cannot be read) is uncertain.
        catch (AiVideoProviderException ex) when (ex.StatusCode is 408 or 429 or >= 500)
        {
            // Over quota, overloaded or failing on the provider's side: the scene goes back to pending and the job's next
            // attempt may submit it again.
            var providerName = ProviderName(shot.ProviderKey);
            var errorCode = shot.ProviderKey == "gemini" ? "VeoBusy" : "AiVideoProviderBusy";
            var busy = ex.StatusCode switch
            {
                429 => $"{providerName} quota or rate limit reached. Check the provider account's usage, then try again.",
                503 => $"{providerName} is overloaded right now. Try again in a few minutes.",
                _ => $"{providerName} had a temporary error ({ex.StatusCode}) and made no clip. Try again in a few minutes."
            };
            logger?.LogWarning("AI scene {Scene} of job {Job} was refused by {Provider} with status {Status}: {Detail}", sceneOrder, jobId, providerName, ex.StatusCode, ex.Detail);
            if (lease is not null) await lease.RefundAsync(CancellationToken.None);
            await MarkAsync(jobId, sceneOrder, submissionId, "pending", ex.Detail == null ? busy : $"{busy} {providerName}: {ex.Detail}", CancellationToken.None, token is null ? BusyDelay : null);
            return Result.Failure<AiShotProgressResponse>(Error.Failure(errorCode, busy));
        }
        catch (AiVideoProviderException ex)
        {
            var providerName = ProviderName(shot.ProviderKey);
            var refusal = ex.StatusCode is 401 or 403
                ? string.Equals(shot.ProviderKey, AiVideoModel.ProviderKey, StringComparison.OrdinalIgnoreCase)
                    ? $"{providerName} access denied. Check the system MiniMax key, billing and model availability."
                    : $"{providerName} access denied. Check the connected {shot.ProviderKey} key, billing and model availability."
                : ex.StatusCode is 400 or 404
                    ? $"{providerName} rejected this source or prompt. Review the AI scene settings."
                    : $"{providerName} refused the request ({ex.StatusCode}). Review the AI scene settings.";
            // A platform key the provider no longer accepts is passed over for the rest of the day.
            if (lease is not null)
            {
                if (ex.StatusCode is 401 or 403) await lease.DisableForTodayAsync($"{providerName} returned {ex.StatusCode}: {ex.Detail}", CancellationToken.None);
                else await lease.RefundAsync(CancellationToken.None);
            }
            // Kept with the scene, so the run can show the seller what its provider said and not only that it refused.
            await MarkAsync(jobId, sceneOrder, submissionId, "failed", ex.Detail == null ? refusal : $"{refusal} {providerName}: {ex.Detail}", CancellationToken.None);
            return Result.Failure<AiShotProgressResponse>(Error.Validation(refusal));
        }
        catch (AiVideoNotSubmittedException ex)
        {
            // Failed before the POST reached the provider, so the job's next attempt may submit it. Recorded even when the
            // worker has gone, or the scene would be left looking half-sent.
            logger?.LogWarning(ex, "AI scene {Scene} of job {Job} was not submitted", sceneOrder, jobId);
            if (lease is not null) await lease.RefundAsync(CancellationToken.None);
            await MarkAsync(jobId, sceneOrder, submissionId, "pending", ex.Message, CancellationToken.None, token is null ? NotSubmittedDelay : null);
            return Result.Failure<AiShotProgressResponse>(Error.Failure("AiVideoNotSubmitted", ex.Message));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            // The provider may have accepted a timed-out POST. Never re-submit automatically, but say what happened.
            var providerName = ProviderName(shot.ProviderKey);
            logger?.LogError(ex, "AI scene {Scene} of job {Job} has an unknown {Provider} submission result", sceneOrder, jobId, providerName);
            var unknown = ex is AiVideoSubmissionUnknownException ? ex.Message
                : ex is TaskCanceledException or TimeoutException ? $"{providerName} did not answer in time."
                : $"The request to {providerName} broke off: {ex.Message}";
            await MarkAsync(jobId, sceneOrder, submissionId, "submitting", unknown, CancellationToken.None);
            return Result.Failure<AiShotProgressResponse>(Error.Conflict("AiVideoSubmissionUncertain", "AI video submission failed or has an unknown result. Do not auto-retry this paid request."));
        }
        // A paid operation can be accepted after Stop (or after a worker's lease is gone). Keep its receipt for
        // the same submission without restarting the run; a later resume can poll it instead of losing the clip.
        await using (var tx = await uow.BeginTransactionAsync(CancellationToken.None))
        {
            var loaded = await LoadSubmissionAsync(jobId, sceneOrder, submissionId, CancellationToken.None);
            if (loaded == null) return Result.Failure<AiShotProgressResponse>(LeaseError());
            (job, var payload, var item) = loaded.Value;
            Replace(job, payload, item with { OperationName = operation, Status = "polling", KeyId = lease?.KeyId,
                SubmittedAt = time.GetUtcNow().UtcDateTime, NextAttemptAt = null,
                Callback = callbackUrl is not null, AnnouncedAt = null, PolledAt = null });
            await uow.SaveChangesAsync(CancellationToken.None); await tx.CommitAsync(CancellationToken.None);
            if (sceneNotifier != null) await sceneNotifier.ChangedAsync(job.WorkflowRunId, CancellationToken.None);
        }
        return Result.Success(new AiShotProgressResponse("polling"));
    }

    public Task<Result<AiShotProgressResponse>> PollAsync(Guid jobId, int sceneOrder, AiShotLeaseRequest request, CancellationToken ct) =>
        PollCoreAsync(jobId, sceneOrder, request.LeaseToken, ct);

    public Task<Result<AiShotProgressResponse>> PollClipAsync(Guid jobId, int sceneOrder, CancellationToken ct) =>
        PollCoreAsync(jobId, sceneOrder, null, ct);

    private async Task<Result<AiShotProgressResponse>> PollCoreAsync(Guid jobId, int sceneOrder, Guid? token, CancellationToken ct)
    {
        var loaded = await LoadAsync(jobId, sceneOrder, token, ct);
        if (loaded == null) return Result.Failure<AiShotProgressResponse>(LeaseError());
        var (job, payload, item) = loaded.Value;
        if (item.Status is "stored" or "ready") return Result.Success(new AiShotProgressResponse(item.Status));
        if (item.OperationName == null) return Result.Failure<AiShotProgressResponse>(Error.Conflict("AiVideoSubmissionUncertain", "No recoverable AI video operation was recorded."));
        var shot = payload.Storyboard.AiShots!.Single(x => x.SceneOrder == sceneOrder);
        VeoOperationResult result;
        try { result = await ProviderFor(shot).PollAsync(await KeyAsync(job.UserId, shot.ProviderKey, ct, item.KeyId), item.OperationName, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return Result.Failure<AiShotProgressResponse>(Error.Failure("AiVideoProviderUnavailable", "Could not check AI video progress. Retry the status check.")); }
        if (!result.Done)
        {
            // A scene the provider calls back about is asked again only after a while: the time is kept with it. A callback
            // that came too early (or was not the provider's) is spent, so it does not make every pass ask again.
            if (token is null && (item.Callback || item.AnnouncedAt is not null)) await NotYetAsync(jobId, sceneOrder, item.OperationName, ct);
            return Result.Success(new AiShotProgressResponse("polling"));
        }
        await using var tx = await uow.BeginTransactionAsync(ct);
        loaded = await LoadAsync(jobId, sceneOrder, token, ct);
        if (loaded == null) return Result.Failure<AiShotProgressResponse>(LeaseError());
        (job, payload, item) = loaded.Value;
        var failure = result.Failure ?? "The video provider returned no video.";
        // A provider can drop a finished clip and explicitly say the attempt was free. That is worth one more submission
        // inside what the seller already confirmed; a second drop is left for them to decide.
        var resubmit = result.VideoUri == null && result.NotCharged && item.Resubmissions < MaximumResubmissions;
        var next = result.VideoUri != null ? item with { DownloadUri = result.VideoUri, Status = "ready", Failure = null }
            : resubmit ? item with { Status = "pending", OperationName = null, Failure = failure, Resubmissions = item.Resubmissions + 1 }
            : item with { Status = "failed", Failure = failure };
        Replace(job, payload, next);
        await uow.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        if (sceneNotifier != null) await sceneNotifier.ChangedAsync(job.WorkflowRunId, ct);
        return result.VideoUri != null ? Result.Success(new AiShotProgressResponse("ready"))
            : resubmit ? Result.Success(new AiShotProgressResponse("pending", failure))
            : Result.Failure<AiShotProgressResponse>(Error.Validation(failure));
    }

    public async Task<Result<byte[]>> DownloadAsync(Guid jobId, int sceneOrder, AiShotLeaseRequest request, CancellationToken ct)
    {
        var loaded = await LoadAsync(jobId, sceneOrder, request.LeaseToken, ct);
        if (loaded == null) return Result.Failure<byte[]>(LeaseError());
        var (job, payload, item) = loaded.Value;
        if (item.Status != "ready" || item.DownloadUri == null) return Result.Failure<byte[]>(Error.Conflict("NotReady", "AI Shot clip is not ready."));
        var shot = payload.Storyboard.AiShots!.Single(x => x.SceneOrder == sceneOrder);
        try { return Result.Success(await ProviderFor(shot).DownloadAsync(await KeyAsync(job.UserId, shot.ProviderKey, ct, item.KeyId), item.DownloadUri, ct)); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return Result.Failure<byte[]>(Error.Failure("AiVideoDownloadFailed", "Could not download the completed AI video clip.")); }
    }

    public async Task<Result> StoredAsync(Guid jobId, int sceneOrder, AiShotStoredRequest request, CancellationToken ct)
    {
        await using var tx = await uow.BeginTransactionAsync(ct);
        var loaded = await LoadAsync(jobId, sceneOrder, request.LeaseToken, ct);
        if (loaded == null) return Result.Failure(LeaseError());
        var (job, payload, item) = loaded.Value;
        var expected = OutputKey(job, request.LeaseToken, sceneOrder);
        if (item.Status != "ready" || request.StorageKey != expected || request.StorageVersion.Length > 40 ||
            !await storage.VerifyAsync(expected, "video", request.StorageVersion, null, ct))
            return Result.Failure(Error.Validation("AI Shot upload could not be verified."));
        Replace(job, payload, item with { Status = "stored", StorageKey = expected, StorageVersion = request.StorageVersion, DownloadUri = null });
        await uow.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        if (sceneNotifier != null) await sceneNotifier.ChangedAsync(job.WorkflowRunId, ct);
        return Result.Success();
    }

    /// <summary>The largest clip kept: the worker refuses anything bigger, and so does the render.</summary>
    public const int MaximumClipBytes = 100 * 1024 * 1024;

    public async Task<Result> StoreClipAsync(Guid jobId, int sceneOrder, CancellationToken ct)
    {
        // Read what to fetch first, so the provider and storage are not called while the job and run are locked.
        AiShotPlan shot;
        MediaJob job;
        AiShotJobState item;
        {
            var loaded = await LoadAsync(jobId, sceneOrder, null, ct);
            if (loaded == null) return Result.Failure(LeaseError());
            (job, var payload, item) = loaded.Value;
            if (item.Status == "stored") return Result.Success();
            if (item.Status != "ready" || item.DownloadUri == null) return Result.Failure(Error.Conflict("NotReady", "AI Shot clip is not ready."));
            shot = payload.Storyboard.AiShots!.Single(x => x.SceneOrder == sceneOrder);
        }

        byte[] bytes;
        try { bytes = await ProviderFor(shot).DownloadAsync(await KeyAsync(job.UserId, shot.ProviderKey, ct, item.KeyId), item.DownloadUri!, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "AI scene {Scene} of job {Job} could not be downloaded", sceneOrder, jobId);
            return Result.Failure(Error.Failure("AiVideoDownloadFailed", "Could not download the completed AI video clip."));
        }
        if (bytes.Length == 0 || bytes.Length > MaximumClipBytes)
            return Result.Failure(Error.Failure("AiVideoDownloadFailed", "The completed AI video clip has an invalid size."));

        // A new key for every attempt: storage never overwrites, so a half-finished earlier upload must not be in the way.
        var key = OutputKey(job, Guid.NewGuid(), sceneOrder);
        string version;
        try
        {
            await using var content = new MemoryStream(bytes, writable: false);
            version = await storage.UploadVideoAsync(content, key, ct);
            if (version.Length > 40 || !await storage.VerifyAsync(key, "video", version, null, ct))
                return Result.Failure(Error.Failure("AiVideoStoreFailed", "The AI video clip could not be verified after it was stored."));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "AI scene {Scene} of job {Job} could not be stored", sceneOrder, jobId);
            return Result.Failure(Error.Failure("AiVideoStoreFailed", "The AI video clip could not be stored."));
        }

        await using var tx = await uow.BeginTransactionAsync(ct);
        var current = await LoadAsync(jobId, sceneOrder, null, ct);
        if (current == null) return Result.Failure(LeaseError());
        var (lockedJob, lockedPayload, lockedItem) = current.Value;
        if (lockedItem.Status != "ready") return Result.Failure(Error.Conflict("NotReady", "AI Shot clip is not ready."));
        Replace(lockedJob, lockedPayload, lockedItem with { Status = "stored", StorageKey = key, StorageVersion = version, DownloadUri = null });
        await uow.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        if (sceneNotifier != null) await sceneNotifier.ChangedAsync(lockedJob.WorkflowRunId, ct);
        return Result.Success();
    }

    /// <summary>
    /// The scene with its job and run locked. A worker passes its lease token and the job must be leased to it; the API
    /// making the clips of a <c>generating_clips</c> job itself passes none. Either way the run must still be running.
    /// </summary>
    private async Task<(MediaJob Job, AiRenderJobPayload Payload, AiShotJobState State)?> LoadAsync(Guid id, int sceneOrder, Guid? token, CancellationToken ct)
    {
        var unlocked = await jobs.GetByIdAsync(id, ct);
        if (unlocked == null || unlocked.Kind != "render") return null;
        var run = await state.LockRunAsync(unlocked.WorkflowRunId, ct);
        var job = await state.LockJobAsync(id, ct);
        if (job is null || run?.Status != "running") return null;
        var holdsIt = token is { } lease
            ? job.Status == "leased" && job.LeaseToken == lease && job.LeaseExpiresAt > time.GetUtcNow().UtcDateTime
            : job.Status == AiClipPhase.JobStatus;
        if (!holdsIt) return null;
        AiRenderJobPayload payload;
        try { payload = WorkflowJson.Read<AiRenderJobPayload>(job.Payload); }
        catch (System.Text.Json.JsonException) { return null; }
        var item = payload.AiShotStates.SingleOrDefault(x => x.SceneOrder == sceneOrder);
        return item == null ? null : (job, payload, item);
    }

    private static void Replace(MediaJob job, AiRenderJobPayload payload, AiShotJobState state) =>
        job.Payload = WorkflowJson.Write(payload with { AiShotStates = payload.AiShotStates.Select(x => x.SceneOrder == state.SceneOrder ? state : x).ToArray() });

    /// <summary>
    /// Records only the outcome of the POST that owns this submission id, even if its run was stopped meanwhile.
    /// A regeneration or another submission replaces that id, so a late reply cannot overwrite its scene.
    /// </summary>
    private async Task<(MediaJob Job, AiRenderJobPayload Payload, AiShotJobState State)?> LoadSubmissionAsync(
        Guid id, int sceneOrder, Guid submissionId, CancellationToken ct)
    {
        var unlocked = await jobs.GetByIdAsync(id, ct);
        if (unlocked is null || unlocked.Kind != "render") return null;
        if (await state.LockRunAsync(unlocked.WorkflowRunId, ct) is null) return null;
        var job = await state.LockJobAsync(id, ct);
        if (job is null) return null;
        AiRenderJobPayload payload;
        try { payload = WorkflowJson.Read<AiRenderJobPayload>(job.Payload); }
        catch (System.Text.Json.JsonException) { return null; }
        var item = payload.AiShotStates?.SingleOrDefault(x => x.SceneOrder == sceneOrder);
        return item is { Status: "submitting" } && item.SubmissionId == submissionId ? (job, payload, item) : null;
    }
    /// <summary>How long a scene the provider could not take for now waits, by how often that has happened.</summary>
    private static TimeSpan BusyDelay(int attempt) => TimeSpan.FromSeconds(70 * attempt);
    private static TimeSpan NotSubmittedDelay(int attempt) => TimeSpan.FromSeconds(5 * attempt);

    public async Task<Result<bool>> AnnounceClipAsync(Guid jobId, int sceneOrder, string operationName, CancellationToken ct)
    {
        await using var tx = await uow.BeginTransactionAsync(ct);
        var loaded = await LoadAsync(jobId, sceneOrder, null, ct);
        if (loaded == null) return Result.Success(false);
        var (job, payload, item) = loaded.Value;
        // Only the operation the scene waits on now: a call about one made before a retry or a re-render is old news.
        if (item.Status != "polling" || !string.Equals(item.OperationName, operationName, StringComparison.Ordinal))
            return Result.Success(false);
        if (item.AnnouncedAt is null)
        {
            // Saving the job wakes the background pass that asks about it (MediaJobQueuedInterceptor).
            Replace(job, payload, item with { AnnouncedAt = time.GetUtcNow().UtcDateTime });
            await uow.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        }
        return Result.Success(true);
    }

    /// <summary>A scene with a callback was asked about and is still being made: when, so it is not asked again too soon.</summary>
    private async Task NotYetAsync(Guid jobId, int sceneOrder, string operationName, CancellationToken ct)
    {
        await using var tx = await uow.BeginTransactionAsync(ct);
        var loaded = await LoadAsync(jobId, sceneOrder, null, ct);
        if (loaded == null) return;
        var (job, payload, item) = loaded.Value;
        if (item.Status != "polling" || item.OperationName != operationName) return;
        Replace(job, payload, item with { PolledAt = time.GetUtcNow().UtcDateTime, AnnouncedAt = null });
        await uow.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }

    /// <param name="retryAfter">Counts this as one more time the provider could not take the scene, and says when it is sent again.</param>
    private async Task MarkAsync(Guid jobId, int sceneOrder, Guid submissionId, string status, string? failure, CancellationToken ct,
        Func<int, TimeSpan>? retryAfter = null)
    {
        await using var tx = await uow.BeginTransactionAsync(ct);
        var loaded = await LoadSubmissionAsync(jobId, sceneOrder, submissionId, ct);
        if (loaded == null) return;
        var (job, payload, item) = loaded.Value;
        var next = item with { Status = status, Failure = failure };
        // Here pending/failed means the provider did not accept the submission. An uncertain
        // submission stays charged so a timeout cannot give the user an extra paid clip.
        if (status is "pending" or "failed" && item.QuotaReservationId is { } reservation)
        {
            await state.ReleaseSystemAiAsync(reservation, ct);
            next = next with { QuotaReservationId = null };
        }
        if (retryAfter is not null)
        {
            var attempts = item.BusyAttempts + 1;
            next = next with { BusyAttempts = attempts, NextAttemptAt = time.GetUtcNow().UtcDateTime + retryAfter(attempts) };
        }
        Replace(job, payload, next);
        await uow.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        if (sceneNotifier != null) await sceneNotifier.ChangedAsync(job.WorkflowRunId, ct);
    }
    private IVeoVideoProvider ProviderFor(AiShotPlan shot) => providerFactory?.Resolve(shot.ProviderKey, shot.ModelKey) ?? provider;

    // An operation started with a platform key is asked about with that same key: it belongs to that key's account.
    private async Task<string> KeyAsync(Guid owner, string providerKey, CancellationToken ct, string? keyId = null)
    {
        if (keyId is not null && systemKeys?.FindKey(providerKey, keyId) is { } started) return started;
        var key = await videoCredentials.ResolveAsync(owner, providerKey, ct);
        if (key == null) throw new InvalidOperationException($"Configured {providerKey} API key is missing.");
        return key;
    }
    private static string ReadAspect(string payload, AiShotPlan shot)
    {
        var board = WorkflowJson.Read<AiRenderJobPayload>(payload).Storyboard;
        return VideoOutputFormats.AiSourceAspect(board.OutputFormat, shot.ProviderKey);
    }
    public static string OutputKey(MediaJob job, Guid token, int sceneOrder) =>
        $"workflow-media/{job.UserId}/{job.WorkflowRunId}/{job.Id}/{token}/ai-shot-{sceneOrder}";
    private static Error LeaseError() => Error.Conflict("LeaseLost", "Media job lease expired or the run was cancelled.");
    private static string ProviderName(string providerKey) => providerKey.ToLowerInvariant() switch
    {
        "minimax" => "MiniMax",
        "gemini" => "Google Veo",
        _ => providerKey
    };
}
