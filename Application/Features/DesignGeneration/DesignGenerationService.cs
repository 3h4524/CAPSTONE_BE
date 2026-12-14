using System.Security.Cryptography;
using System.Text.Json.Nodes;
using APCS.Application.Abstractions.AI;
using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.BackgroundJobs;
using APCS.Application.Abstractions.Moderation;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Abstractions.Storage;
using APCS.Application.Common.Validation;
using APCS.Application.Features.BatchProductPrompts.Common;
using APCS.Application.Features.Batches;
using APCS.Application.Features.Batches.Validators;
using APCS.Application.Features.DesignGeneration.Common;
using APCS.Application.Features.DesignGeneration.Dtos.Request;
using APCS.Application.Features.DesignGeneration.Dtos.Response;
using APCS.Application.Features.Entitlements;
using APCS.Application.Features.Moderation;
using APCS.Application.Features.Moderation.Common;
using APCS.Application.Features.Workflows;
using APCS.Common.Constants;
using APCS.Common.Models;
using APCS.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace APCS.Application.Features.DesignGeneration;

public sealed class DesignGenerationService(
    ICurrentUser currentUser,
    IRepository<Batch> batches,
    IRepository<BatchJob> batchJobs,
    IRepository<BatchJobProduct> batchJobProducts,
    IRepository<Product> products,
    IRepository<AiPrompt> aiPrompts,
    IRepository<DesignImage> designImages,
    IRepository<ApiUsageRecord> apiUsageRecords,
    IRepository<BatchJobLog> batchJobLogs,
    IRepository<DesignTemplate> designTemplates,
    IRepository<StyleArtPreset> styleArtPresets,
    IApiKeyRepository apiKeys,
    IApiKeyCredentials apiKeyCredentials,
    ISubscriptionRepository subscriptions,
    IUsageStatisticRepository usageStatistics,
    IEnumerable<IImageGenerationProvider> imageProviders,
    IPublicImageService publicImages,
    IDesignBackgroundRemover backgroundRemover,
    IDesignGenerationQueue queue,
    IBatchJobClaims claims,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    IValidator<StartGenerationRequestDto> validator,
    IOptions<DesignGenerationSettings> settings,
    IPlanEntitlementService entitlements,
    IDesignTextCheckQueue? textCheckQueue = null,
    IContentModerationService? moderation = null,
    IMediaStorage? mediaStorage = null,
    ISystemApiKeyPool? systemKeys = null,
    IDesignJobNotifier? notifier = null,
    IRepository<WorkflowRunGroup>? runGroups = null,
    IRunGroupStartQueue? runGroupStarts = null,
    IWorkflowRunNotifier? runNotifier = null,
    SystemPlanUsage? systemPlanUsage = null) : IDesignGenerationService
{
    // Products whose designs are printed as a standalone graphic on the item, not edge to edge. A mug's is on one side of it.
    private static readonly HashSet<string> GraphicPrintTypes = new(StringComparer.OrdinalIgnoreCase) { "tshirt", "hoodie", "tote_bag", "mug", "cap" };

    // Sent with the prompt (not stored in it) so the result has a plain backdrop that can be removed.
    private const string GraphicPrintInstruction =
        "Output only the print-ready artwork, centered, on a plain solid white background. "
        + "No t-shirt, mug, mockup, fabric, paper or photo backdrop, and no drop shadow around the artwork.";

    // The same, for a provider that leaves the background transparent itself: no backdrop is asked for.
    private const string TransparentGraphicPrintInstruction =
        "Output only the print-ready artwork, centered. No t-shirt, mug, mockup, fabric, paper or photo backdrop.";

    // Printed edge to edge (a poster, a phone case) from no template: nothing else says the image is the print
    // itself, and without this line Ideogram made photos of a vase on a table (test of 31/10/2026). A template, or the
    // Seller's own prompt, says what the image is.
    private const string FullBleedArtworkInstruction =
        "Output only the flat, print-ready artwork, filling the whole image. Not a photo: no mug, frame, mockup, table, wall "
        + "or room around it.";

    // A cap's front shows the design about 4 to 5 inches wide and 2 inches high: a busy scene turns to noise there.
    private const string CapInstruction =
        "The artwork goes on the front panel of a cap, where it is small: a compact emblem or badge with bold, simple shapes "
        + "and large lettering that stays readable at about 4 inches wide. No cap or hat in the image.";

    // Every cap design can be stitched: which caps are embroidered and which printed is only known from the template
    // chosen later. Embroidery turns each color into a thread and each shape into stitches, so shading, thin lines and
    // small text are lost or come out as blobs; artwork this simple prints well on a cap too.
    private const string EmbroideryInstruction =
        "Simple enough to be embroidered: flat vector shapes in at most 6 solid colors with clean edges, thick outlines and "
        + "bold lettering. No gradients, shading, halftones, glow, texture, photographic detail, hairlines or tiny text.";

    private const string CancelRequestedEvent = "cancel_requested";
    private const string CancelHonoredEvent = "cancel_honored";
    private const string CancelledMessage = "Cancelled by the user.";
    private const int TextCheckWaitMinutes = 15;
    internal const string ImageTimingEvent = "image_timing";

    public async Task<Result<StartGenerationResponseDto>> StartAsync(
        Guid batchJobId,
        StartGenerationRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.TryGetUserId() is not Guid userId)
            return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.Unauthenticated("start"));

        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
            return Result.Failure<StartGenerationResponseDto>(validation.ToValidationError());
        if (await ModerateInputAsync(userId, ModerationSubjects.BatchJob, batchJobId,
                [new ModerationText("the job instructions", request.Instructions)], cancellationToken) is { } blockedInstructions)
            return Result.Failure<StartGenerationResponseDto>(blockedInstructions);

        var job = await batchJobs.Query()
            .SingleOrDefaultAsync(x => x.Id == batchJobId && x.UserId == userId && x.DeletedAt == null, cancellationToken);
        if (job is null) return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.JobNotFound());
        if (!string.Equals(job.Status, BatchJobStatuses.Draft, StringComparison.OrdinalIgnoreCase))
            return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.NotDraft());

        // BR52: only one active job per batch at a time.
        var hasActiveJob = await batchJobs.Query().AnyAsync(x => x.BatchId == job.BatchId && x.Id != job.Id
            && x.DeletedAt == null && BatchJobStatuses.Active.Contains(x.Status.ToLower()), cancellationToken);
        if (hasActiveJob) return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.ActiveJobExists());

        var rows = await batchJobProducts.Query()
            .Where(x => x.BatchJobId == job.Id && x.Status == BatchJobProductStatuses.Pending)
            .OrderBy(x => x.SequenceOrder)
            .ToListAsync(cancellationToken);
        if (rows.Count == 0) return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.NoPendingProducts());

        var now = timeProvider.GetUtcNow().UtcDateTime;

        // BR51: a valid, connected key for the chosen image provider must exist before the job can start, unless the
        // plan makes the images on the platform's keys.
        var imageProvider = request.ImageProvider ?? ImageGenerationProviders.Default;
        var keyError = await CheckImageKeyAsync(userId, imageProvider, rows.Count * request.VariationCount, now, cancellationToken);
        if (keyError is not null) return Result.Failure<StartGenerationResponseDto>(keyError);

        // The plan sets how many products, variations and parallel jobs a run may use.
        var planError = await CheckPlanAsync(userId, job.Id, rows.Count, request.VariationCount, request.RequireApproval, cancellationToken);
        if (planError is not null) return Result.Failure<StartGenerationResponseDto>(planError);

        var productIds = rows.Where(row => row.ProductId.HasValue).Select(row => row.ProductId!.Value).ToList();
        var productList = await products.Query().Where(p => productIds.Contains(p.Id)).ToListAsync(cancellationToken);

        // BR98: an explicit template/style selection applies to every product in the job.
        string? overrideStyleName = null;
        if (request.StyleArtPresetId.HasValue)
        {
            var style = await styleArtPresets.Query()
                .SingleOrDefaultAsync(s => s.Id == request.StyleArtPresetId.Value, cancellationToken);
            if (style is null) return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.StyleNotFound());
            overrideStyleName = style.Name;
        }
        if (request.DesignTemplateId.HasValue
            && !await designTemplates.Query().AnyAsync(t => t.Id == request.DesignTemplateId.Value, cancellationToken))
            return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.TemplateNotFound());

        var productById = productList.ToDictionary(p => p.Id);
        foreach (var product in productList)
        {
            if (request.DesignTemplateId.HasValue) product.DesignTemplateId = request.DesignTemplateId;
            // "No style" is a choice too: the style an earlier job gave the product must not stay on it.
            product.StylePreset = overrideStyleName;
            product.ProcessingStatus = BatchJobProductStatuses.Queued;
            product.UpdatedAt = now;
            await products.UpdateAsync(product, cancellationToken: cancellationToken);
        }

        // A product keeps one prompt per version (unique per product), and it may already have prompts from
        // an earlier job, so each new prompt takes the next number instead of always claiming version 1.
        var latestVersionByProduct = (await aiPrompts.Query()
                .Where(p => productIds.Contains(p.ProductId))
                .Select(p => new { p.ProductId, p.VersionNumber })
                .ToListAsync(cancellationToken))
            .GroupBy(p => p.ProductId)
            .ToDictionary(group => group.Key, group => group.Max(p => p.VersionNumber));

        // Synthesize and persist the effective AI prompt for every pending row (SRS 3.5.10).
        foreach (var row in rows)
        {
            var product = row.ProductId.HasValue && productById.TryGetValue(row.ProductId.Value, out var owned) ? owned : null;
            var promptProductId = row.ProductId!.Value;
            var promptVersion = latestVersionByProduct.GetValueOrDefault(promptProductId) + 1;
            latestVersionByProduct[promptProductId] = promptVersion;
            await AddPromptAsync(row, product, request.Instructions, promptVersion, now, cancellationToken);

            row.Status = BatchJobProductStatuses.GeneratingImage;
            row.StartedAt = now;
            row.UpdatedAt = now;
            await batchJobProducts.UpdateAsync(row, cancellationToken: cancellationToken);
        }

        job.Status = BatchJobStatuses.Queued;
        job.Config = WriteConfig(job.Config, request.VariationCount, request.AspectRatio, request.Instructions, request.RequireApproval,
            request.WorkflowId, imageProvider);
        job.StartedAt = now;
        job.UpdatedAt = now;
        await batchJobs.UpdateAsync(job, cancellationToken: cancellationToken);

        var batch = await batches.Query().SingleOrDefaultAsync(b => b.Id == job.BatchId, cancellationToken);
        if (batch is not null)
        {
            batch.Status = BatchStatuses.Processing;
            batch.UpdatedAt = now;
            await batches.UpdateAsync(batch, cancellationToken: cancellationToken);
        }

        // Commit before enqueueing: the background worker opens its own scope/DbContext and must see
        // these rows already saved.
        await unitOfWork.SaveChangesAsync(cancellationToken);
        queue.Enqueue(job.Id);

        return Result.Success(new StartGenerationResponseDto(job.Id, rows.Count, job.Status));
    }

    public async Task<Result<StartGenerationResponseDto>> RetryFailedAsync(Guid batchJobId, bool useOwnKey = false, CancellationToken cancellationToken = default)
    {
        if (currentUser.TryGetUserId() is not Guid userId)
            return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.Unauthenticated("retry"));

        var job = await batchJobs.Query()
            .SingleOrDefaultAsync(x => x.Id == batchJobId && x.UserId == userId && x.DeletedAt == null, cancellationToken);
        if (job is null) return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.JobNotFound());
        if (job.Status is not (BatchJobStatuses.Failed or BatchJobStatuses.PartiallyCompleted or BatchJobStatuses.Completed))
            return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.NotRetryable());

        // BR52: no other active job for the same batch.
        var hasActiveJob = await batchJobs.Query().AnyAsync(x => x.BatchId == job.BatchId && x.Id != job.Id
            && x.DeletedAt == null && BatchJobStatuses.Active.Contains(x.Status.ToLower()), cancellationToken);
        if (hasActiveJob) return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.ActiveJobExists());

        var failedRows = await batchJobProducts.Query()
            .Where(x => x.BatchJobId == job.Id && x.Status == BatchJobProductStatuses.Failed)
            .OrderBy(x => x.SequenceOrder)
            .ToListAsync(cancellationToken);
        // A product that was set back to pending, or already put into a later job, is no longer this job's to retry.
        var failedProductIds = failedRows.Where(row => row.ProductId.HasValue).Select(row => row.ProductId!.Value).ToList();
        var resetIds = await products.Query()
            .Where(p => failedProductIds.Contains(p.Id) && p.ProcessingStatus == BatchJobProductStatuses.Pending)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);
        var takenOverIds = await batchJobProducts.Query()
            .Where(row => row.BatchJobId != job.Id && row.ProductId != null && failedProductIds.Contains(row.ProductId.Value)
                && row.CreatedAt > job.CreatedAt)
            .Select(row => row.ProductId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        var failedRowCount = failedRows.Count;
        failedRows = failedRows
            .Where(row => row.ProductId is not Guid productId || (!resetIds.Contains(productId) && !takenOverIds.Contains(productId)))
            .ToList();
        if (failedRows.Count == 0) return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.NoFailedProducts());

        var now = timeProvider.GetUtcNow().UtcDateTime;

        // BR51: a valid, connected key for the job's image provider must still exist (or the plan's platform keys).
        var imageProvider = ReadImageProvider(job.Config);
        var (variationCount, _) = ReadConfig(job.Config);
        if (useOwnKey)
        {
            if ((await entitlements.GetAsync(userId, cancellationToken)).UsesOnlySystemKeys)
                return Result.Failure<StartGenerationResponseDto>(Error.Forbidden("OwnImageKeyNotAllowed", "Your plan uses platform image keys only."));
            var keys = await apiKeys.ListOwnedAsync(userId, cancellationToken);
            if (!keys.Any(key => IsUsableKey(key, imageProvider, now)))
                return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.MissingApiKey(imageProvider));
        }
        var keyError = useOwnKey ? null : await CheckImageKeyAsync(userId, imageProvider, failedRows.Count * variationCount, now, cancellationToken);
        if (keyError is not null) return Result.Failure<StartGenerationResponseDto>(keyError);

        // A retry is held to the plan in effect now, which may have changed since the first run.
        var planError = await CheckPlanAsync(userId, job.Id, failedRows.Count, variationCount, ReadRequireApproval(job.Config), cancellationToken, newRun: false);
        if (planError is not null) return Result.Failure<StartGenerationResponseDto>(planError);

        var productIds = failedRows.Where(row => row.ProductId.HasValue).Select(row => row.ProductId!.Value).ToList();
        var productList = await products.Query().Where(p => productIds.Contains(p.Id)).ToListAsync(cancellationToken);
        foreach (var product in productList)
        {
            product.ProcessingStatus = BatchJobProductStatuses.Queued;
            product.UpdatedAt = now;
            await products.UpdateAsync(product, cancellationToken: cancellationToken);
        }

        // The synthesized AiPrompt of each row is kept, so only the provider call is repeated.
        foreach (var row in failedRows)
        {
            row.Status = BatchJobProductStatuses.GeneratingImage;
            row.ErrorMessage = null;
            row.StartedAt = now;
            row.CompletedAt = null;
            row.UpdatedAt = now;
            row.RetryCount = (row.RetryCount ?? 0) + 1;
            await batchJobProducts.UpdateAsync(row, cancellationToken: cancellationToken);
        }

        var total = job.TotalProducts ?? failedRows.Count;
        job.ProcessedProducts = Math.Max(0, (job.ProcessedProducts ?? 0) - failedRows.Count);
        job.FailedProducts = failedRowCount - failedRows.Count;
        job.ProgressPercentage = total > 0 ? Math.Round(100m * job.ProcessedProducts.Value / total, 0) : 0;
        job.Status = BatchJobStatuses.Queued;
        job.Config = SetOwnKeyRetry(job.Config, useOwnKey);
        job.CompletedAt = null;
        job.UpdatedAt = now;
        await batchJobs.UpdateAsync(job, cancellationToken: cancellationToken);

        var batch = await batches.Query().SingleOrDefaultAsync(b => b.Id == job.BatchId, cancellationToken);
        if (batch is not null)
        {
            batch.Status = BatchStatuses.Processing;
            batch.UpdatedAt = now;
            await batches.UpdateAsync(batch, cancellationToken: cancellationToken);
        }

        await LogAsync(job.Id, null, "info", "retry_requested", $"Retrying {failedRows.Count} failed product(s).", cancellationToken);

        var resumedGroups = await ReopenWaitingRunGroupsAsync(job.Id, userId, now, cancellationToken);

        // Commit before enqueueing so the worker, which uses its own DbContext, sees the reset rows.
        await unitOfWork.SaveChangesAsync(cancellationToken);
        queue.Enqueue(job.Id);
        // Woken after the job is queued, so they find it making designs again and follow it.
        foreach (var groupId in resumedGroups)
        {
            runGroupStarts!.Enqueue(new RunGroupStartRequest(groupId, userId, AutoApprove: true));
            if (runNotifier != null) await runNotifier.GroupChangedAsync(groupId, cancellationToken);
        }

        return Result.Success(new StartGenerationResponseDto(job.Id, failedRows.Count, job.Status));
    }

    /// <summary>
    /// The batch video runs started together with this job, with Mockup Approval on automatic, that are still waiting at
    /// Mockup Approval with nothing getting them ready: one that gave up when the job ended without a design ("None of
    /// the designs could be made"). The job is retried, so its notice goes and each is got ready again, following the
    /// job as after Run: it approves the new designs' mock-ups and starts their videos by itself.
    /// </summary>
    private async Task<IReadOnlyList<Guid>> ReopenWaitingRunGroupsAsync(Guid jobId, Guid userId, DateTime now,
        CancellationToken cancellationToken)
    {
        if (runGroups is null || runGroupStarts is null) return [];
        var waiting = await runGroups.Query()
            .Where(group => group.BatchJobId == jobId && group.UserId == userId && group.Status == "waiting_for_targets")
            .ToListAsync(cancellationToken);
        var reopened = new List<Guid>();
        foreach (var group in waiting)
        {
            if (runGroupStarts.IsPending(group.Id)) continue;
            bool automatic;
            try { automatic = MockupAutoApproval.IsAuto(WorkflowJson.Read<WorkflowDefinition>(group.DefinitionSnapshot)); }
            catch (System.Text.Json.JsonException) { automatic = false; }
            if (!automatic) continue;
            group.ErrorMessage = null;
            group.Revision++;
            group.UpdatedAt = now;
            await runGroups.UpdateAsync(group, cancellationToken: cancellationToken);
            reopened.Add(group.Id);
        }
        return reopened;
    }

    public async Task<Result<StartGenerationResponseDto>> RegenerateProductAsync(
        Guid batchJobId,
        Guid batchJobProductId,
        RegenerateProductRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.TryGetUserId() is not Guid userId)
            return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.Unauthenticated("regenerate"));
        if (request.CustomPrompt?.Trim().Length > ProductRules.MaximumCustomPromptLength)
            return Result.Failure<StartGenerationResponseDto>(Error.Validation(
                $"Keep the image prompt under {ProductRules.MaximumCustomPromptLength} characters."));
        if (request.DesignText?.Trim().Length > ProductRules.MaximumDesignTextLength)
            return Result.Failure<StartGenerationResponseDto>(Error.Validation(
                $"Keep the design text under {ProductRules.MaximumDesignTextLength} characters."));
        if (request.VariationCount is < GenerationConfigKeys.MinVariationCount or > GenerationConfigKeys.MaxVariationCount)
            return Result.Failure<StartGenerationResponseDto>(Error.Validation(
                $"Generate between {GenerationConfigKeys.MinVariationCount} and {GenerationConfigKeys.MaxVariationCount} designs."));
        if (request.Instructions?.Trim().Length > PromptRules.MaximumInstructionsLength)
            return Result.Failure<StartGenerationResponseDto>(Error.Validation(
                $"Keep the instructions under {PromptRules.MaximumInstructionsLength} characters."));
        if (await ModerateInputAsync(userId, ModerationSubjects.ProductPrompt, batchJobProductId,
            [
                new ModerationText("the instructions", request.Instructions),
                new ModerationText("the custom image prompt", request.CustomPrompt),
                new ModerationText("the design text", request.DesignText)
            ], cancellationToken) is { } blockedRequest)
            return Result.Failure<StartGenerationResponseDto>(blockedRequest);
        Guid? stylePresetId = null;
        if (!string.IsNullOrWhiteSpace(request.StyleArtPresetId))
        {
            if (!Guid.TryParse(request.StyleArtPresetId, out var parsed))
                return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.StyleNotFound());
            stylePresetId = parsed;
        }

        var job = await batchJobs.Query()
            .SingleOrDefaultAsync(x => x.Id == batchJobId && x.UserId == userId && x.DeletedAt == null, cancellationToken);
        if (job is null) return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.JobNotFound());
        if (job.Status is not (BatchJobStatuses.Failed or BatchJobStatuses.PartiallyCompleted or BatchJobStatuses.Completed))
            return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.NotRegeneratable());

        // BR52: no other active job for the same batch.
        var hasActiveJob = await batchJobs.Query().AnyAsync(x => x.BatchId == job.BatchId && x.Id != job.Id
            && x.DeletedAt == null && BatchJobStatuses.Active.Contains(x.Status.ToLower()), cancellationToken);
        if (hasActiveJob) return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.ActiveJobExists());

        var row = await batchJobProducts.Query()
            .SingleOrDefaultAsync(x => x.Id == batchJobProductId && x.BatchJobId == job.Id, cancellationToken);
        if (row is null) return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.RowNotFound());
        if (row.Status is not (BatchJobProductStatuses.ImageReviewRequired or BatchJobProductStatuses.Approved or BatchJobProductStatuses.Failed))
            return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.NotRegeneratable());
        var product = row.ProductId is Guid productId
            ? await products.Query().SingleOrDefaultAsync(p => p.Id == productId && p.DeletedAt == null, cancellationToken)
            : null;
        if (product is null) return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.ProductNotFound());

        // A product that was set back to pending, or already put into a later job, is generated there instead.
        var takenOver = await batchJobProducts.Query().AnyAsync(other => other.BatchJobId != job.Id && other.ProductId == product.Id
            && other.CreatedAt > job.CreatedAt, cancellationToken);
        if (takenOver || product.ProcessingStatus == BatchJobProductStatuses.Pending)
            return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.ProductMovedOn());

        var now = timeProvider.GetUtcNow().UtcDateTime;

        // The Seller may ask for a different number of designs than the job first made.
        var variationCount = request.VariationCount ?? ReadConfig(job.Config).VariationCount;

        // BR51: a valid, connected key for the job's image provider must still exist (or the plan's platform keys).
        var imageProvider = ReadImageProvider(job.Config);
        var keyError = await CheckImageKeyAsync(userId, imageProvider, variationCount, now, cancellationToken);
        if (keyError is not null) return Result.Failure<StartGenerationResponseDto>(keyError);

        // BR50: generating again consumes quota again.
        var subscription = await subscriptions.GetActiveWithPlanAsync(userId, cancellationToken);
        if (subscription is null) return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.NoActivePlan());
        var plan = await entitlements.GetAsync(userId, cancellationToken);
        if (!plan.IsTrial && plan.Limit(PlanFeatures.MonthlyDesignImages) is not null)
        {
            var allowance = await entitlements.RequireAllowanceAsync(userId, UsageAllowances.DesignImages, variationCount, cancellationToken);
            if (allowance.IsFailure) return Result.Failure<StartGenerationResponseDto>(allowance.Error);
        }
        else
        {
            var usage = await usageStatistics.GetCurrentPeriodAsync(userId, DateOnly.FromDateTime(now), cancellationToken);
            if (variationCount > subscription.Plan.ImageGenerationQuota - (usage?.ImagesGenerated ?? 0))
                return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.InsufficientQuota());
        }

        // A template or art style chosen here is the product's from now on, as the workflow's choice is when a job starts.
        if (request.DesignTemplateId is Guid templateId)
        {
            if (!await designTemplates.Query().AnyAsync(t => t.Id == templateId, cancellationToken))
                return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.TemplateNotFound());
            product.DesignTemplateId = templateId;
        }
        if (request.StyleArtPresetId is not null)
        {
            string? styleName = null;
            if (stylePresetId is Guid presetId)
            {
                styleName = await styleArtPresets.Query().Where(s => s.Id == presetId).Select(s => s.Name).SingleOrDefaultAsync(cancellationToken);
                if (styleName is null) return Result.Failure<StartGenerationResponseDto>(DesignGenerationErrors.StyleNotFound());
            }
            product.StylePreset = styleName;
            // An art style typed in the prompt editor would take the place of the one just chosen.
            row.CustomArtStyle = null;
        }

        // This product's instructions in this job, as the prompt editor sets them: empty means none, rather than the job's.
        if (request.Instructions is not null) row.CustomInstructions = request.Instructions.Trim();

        // The Seller's changes are the product's, so a later job makes its designs from them too.
        if (request.CustomPrompt is not null) product.CustomPrompt = PromptComposer.NullIfEmpty(request.CustomPrompt);
        if (request.DesignText is not null)
        {
            product.DesiredDesignText = PromptComposer.NullIfEmpty(request.DesignText);
            // A subject changed in the prompt editor would print the old words instead of the new design text.
            row.CustomSubject = null;
        }
        product.ProcessingStatus = BatchJobProductStatuses.Queued;
        product.UpdatedAt = now;
        await products.UpdateAsync(product, cancellationToken: cancellationToken);

        // A new prompt version, made from the product as it is now; the earlier designs keep the prompt they came from.
        var latestVersion = await aiPrompts.Query()
            .Where(p => p.ProductId == product.Id)
            .Select(p => (int?)p.VersionNumber)
            .MaxAsync(cancellationToken) ?? 0;
        await AddPromptAsync(row, product, ReadInstructions(job.Config), latestVersion + 1, now, cancellationToken);

        var wasFailed = row.Status == BatchJobProductStatuses.Failed;
        row.Status = BatchJobProductStatuses.GeneratingImage;
        row.ErrorMessage = null;
        row.StartedAt = now;
        row.CompletedAt = null;
        row.UpdatedAt = now;
        await batchJobProducts.UpdateAsync(row, cancellationToken: cancellationToken);

        var total = job.TotalProducts ?? 1;
        job.ProcessedProducts = Math.Max(0, (job.ProcessedProducts ?? 0) - 1);
        if (wasFailed) job.FailedProducts = Math.Max(0, (job.FailedProducts ?? 0) - 1);
        job.ProgressPercentage = total > 0 ? Math.Round(100m * job.ProcessedProducts.Value / total, 0) : 0;
        job.Status = BatchJobStatuses.Queued;
        job.CompletedAt = null;
        job.UpdatedAt = now;
        job.Config = WriteRegenerate(job.Config, row.Id, variationCount);
        await batchJobs.UpdateAsync(job, cancellationToken: cancellationToken);

        var batch = await batches.Query().SingleOrDefaultAsync(b => b.Id == job.BatchId, cancellationToken);
        if (batch is not null)
        {
            batch.Status = BatchStatuses.Processing;
            batch.UpdatedAt = now;
            await batches.UpdateAsync(batch, cancellationToken: cancellationToken);
        }

        await LogAsync(job.Id, row.Id, "info", "regenerate_requested", $"Generating \"{product.Name}\" again.", cancellationToken);

        // Commit before enqueueing so the worker, which uses its own DbContext, sees the new prompt and the reset row.
        await unitOfWork.SaveChangesAsync(cancellationToken);
        queue.Enqueue(job.Id);

        return Result.Success(new StartGenerationResponseDto(job.Id, 1, job.Status));
    }

    public async Task ProcessBatchJobAsync(Guid batchJobId, CancellationToken cancellationToken = default)
    {
        var job = await batchJobs.Query().SingleOrDefaultAsync(x => x.Id == batchJobId, cancellationToken);
        if (job is null) return;

        // The same job can be waiting in the queue of more than one application instance: each one puts the unfinished
        // jobs back when it starts. The claim is made in the database, so only one of them goes on; it also marks the job
        // as running. It comes before anything else, so an instance that could not work on the job (one that cannot read
        // the Seller's key, say) never fails a job another instance is running.
        if (!await claims.TryClaimAsync(job.Id, cancellationToken))
            return;
        job.Status = BatchJobStatuses.Running;
        job.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;

        var providerName = ReadImageProvider(job.Config);
        var imageProvider = imageProviders.FirstOrDefault(provider => provider.Provider == providerName);
        if (imageProvider is null)
        {
            await FailJobAsync(job.Id, $"Image generation with {ImageGenerationProviders.Label(providerName)} is not available.", cancellationToken);
            return;
        }
        // Platform-key jobs never charge the seller's key without an explicit retry on that key.
        var useSystemKeys = await UsesSystemKeysAsync(job.UserId, providerName, cancellationToken);
        var systemOnly = (await entitlements.GetAsync(job.UserId, cancellationToken))?.UsesOnlySystemKeys == true;
        if (!systemOnly && ReadOwnKeyRetry(job.Config)) useSystemKeys = false;
        var providerKey = systemOnly ? null : (await apiKeys.ListOwnedAsync(job.UserId, cancellationToken)).FirstOrDefault(key =>
            IsUsableKey(key, providerName, timeProvider.GetUtcNow().UtcDateTime));
        if (providerKey is null && !useSystemKeys)
        {
            // Defensive only: StartAsync already required a valid key moments earlier. The job is failed rather
            // than left queued, where nothing would ever finish it.
            await FailJobAsync(job.Id, $"The {ImageGenerationProviders.Label(providerName)} API key is no longer available.", cancellationToken);
            return;
        }
        string? apiKeyPlain = null;
        if (providerKey is not null)
        {
            try
            {
                apiKeyPlain = apiKeyCredentials.Unprotect(providerKey.KeyValueEncrypted);
            }
            catch (CryptographicException) when (!useSystemKeys)
            {
                // A key is encrypted with the key ring of the server it was saved through, which another server sharing
                // the database does not have.
                await FailJobAsync(job.Id, UnreadableKeyMessage(providerName), cancellationToken);
                return;
            }
            catch (CryptographicException)
            {
                // Only the stand-in for the platform's keys, which this server goes without.
            }
        }
        var requireApproval = ReadRequireApproval(job.Config);
        // Automatic approval marks the images and the product approved as they are made; manual leaves them for the Seller.
        var reviewedStatus = requireApproval == false ? BatchJobProductStatuses.Approved : BatchJobProductStatuses.ImageReviewRequired;
        var (variationCount, aspectRatio) = ReadConfig(job.Config);
        var regenerate = ReadRegenerate(job.Config);

        var rows = await batchJobProducts.Query()
            .Where(x => x.BatchJobId == job.Id && x.Status == BatchJobProductStatuses.GeneratingImage)
            .OrderBy(x => x.SequenceOrder)
            .ToListAsync(cancellationToken);

        // Read up front, so the products processed side by side below never have to ask the database for them.
        var rowIds = rows.Select(row => row.Id).ToList();
        var promptByRow = (await aiPrompts.Query()
                .Where(p => p.BatchJobProductId != null && rowIds.Contains(p.BatchJobProductId!.Value))
                .ToListAsync(cancellationToken))
            .GroupBy(p => p.BatchJobProductId!.Value)
            .ToDictionary(group => group.Key, group => group.MaxBy(p => p.VersionNumber)!);
        var rowProductIds = rows.Where(row => row.ProductId.HasValue).Select(row => row.ProductId!.Value).ToList();
        var productById = await products.Query()
            .Where(p => rowProductIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);
        var templateIds = promptByRow.Values.Where(p => p.DesignTemplateId.HasValue).Select(p => p.DesignTemplateId!.Value).Distinct().ToList();
        var templateById = await designTemplates.Query()
            .Where(t => templateIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, cancellationToken);
        var historyByRow = (await designImages.Query()
                .Where(image => image.BatchJobProductId != null && rowIds.Contains(image.BatchJobProductId!.Value) && image.DeletedAt == null)
                .Select(image => new { RowId = image.BatchJobProductId!.Value, image.VariationIndex, image.ApprovalStatus })
                .ToListAsync(cancellationToken))
            .GroupBy(image => image.RowId)
            .ToDictionary(group => group.Key, group => new RowHistory(
                group.Max(image => image.VariationIndex),
                group.Any(image => image.ApprovalStatus == ApprovalStatuses.Approved)));
        // Ideogram fills out itself the prompt of a product the Seller gave next to nothing for.
        var thinRows = imageProvider.Provider == ImageGenerationProviders.Ideogram
            ? await ThinRowsAsync(job, rows, productById, cancellationToken)
            : [];

        // The words each design is asked to print, for the OCR check of its text; read only when that check is on.
        var printedPhrases = textCheckQueue is null ? null : await PrintedPhrasesAsync(job, rows, productById, promptByRow, cancellationToken);

        // Images are mostly waiting on the provider, so several are requested at once, up to what the Seller's key allows.
        var run = new JobRun(job, imageProvider, apiKeyPlain, aspectRatio, variationCount, requireApproval, reviewedStatus, new JobStop(),
            printedPhrases, useSystemKeys, !systemOnly);
        var maxImages = settings.Value.MaxConcurrentImagesFor(imageProvider.Provider);
        using var imageSlots = new SemaphoreSlim(maxImages);
        // Just enough products at once to keep every slot busy, so the products shown as being generated are the
        // ones whose images are being made, still taken in their order.
        var productsAtOnce = Math.Max(1, (maxImages + variationCount - 1) / Math.Max(1, variationCount));

        // Once the user cancels, the products being generated finish and every one after them is failed.
        var cancelled = false;
        await Parallel.ForEachAsync(rows,
            new ParallelOptions { MaxDegreeOfParallelism = productsAtOnce, CancellationToken = cancellationToken },
            async (row, token) =>
            {
                var skip = await WithDbAsync(async () =>
                {
                    cancelled = cancelled || await CancelPendingAsync(job.Id, token);
                    if (cancelled) await CancelRowAsync(job, row, token);
                    return cancelled;
                }, token);
                if (skip) return;

                var product = row.ProductId is Guid productId ? productById.GetValueOrDefault(productId) : null;
                var prompt = promptByRow.GetValueOrDefault(row.Id);
                var template = prompt?.DesignTemplateId is Guid templateId ? templateById.GetValueOrDefault(templateId) : null;
                // A product generated again makes as many designs as the Seller asked for then.
                var designs = regenerate is { } again && again.RowId == row.Id ? again.VariationCount : variationCount;
                await ProcessRowAsync(run, row, prompt, product, template, thinRows.Contains(row.Id), historyByRow.GetValueOrDefault(row.Id),
                    designs, imageSlots, token);
            });

        // A cancel that arrived during the last product is consumed too, so a later retry is not stopped by it.
        if (cancelled || await CancelPendingAsync(job.Id, cancellationToken))
            await LogAsync(job.Id, null, "info", CancelHonoredEvent, "Generation stopped at the user's request.", cancellationToken);

        var failed = job.FailedProducts ?? 0;
        job.Status = failed == 0 ? BatchJobStatuses.Completed
            : failed >= (job.TotalProducts ?? 0) ? BatchJobStatuses.Failed
            : BatchJobStatuses.PartiallyCompleted;
        job.CompletedAt = timeProvider.GetUtcNow().UtcDateTime;
        job.UpdatedAt = job.CompletedAt;
        await batchJobs.UpdateAsync(job, cancellationToken: cancellationToken);

        var batch = await batches.Query().SingleOrDefaultAsync(b => b.Id == job.BatchId, cancellationToken);
        if (batch is not null)
        {
            batch.Status = BatchStatuses.Completed;
            batch.UpdatedAt = job.CompletedAt;
            await batches.UpdateAsync(batch, cancellationToken: cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await NotifyChangedAsync(job);
    }

    // The Seller's open pages read the job again now rather than at their next poll.
    private Task NotifyChangedAsync(BatchJob job) => notifier?.ChangedAsync(job.UserId, job.Id) ?? Task.CompletedTask;

    // Synthesizes the effective prompt of one product from its template or own prompt and the Seller's changes
    // (SRS 3.5.10), and stores it for the row as the product's next prompt version.
    private async Task AddPromptAsync(BatchJobProduct row, Product? product, string? jobInstructions, int version, DateTime now,
        CancellationToken cancellationToken)
    {
        var defaults = await PromptDefaultsResolver.ResolveAsync(product, designTemplates, styleArtPresets, cancellationToken);
        var effective = EffectiveComponents(defaults, row, jobInstructions);
        var generatedPrompt = PromptComposer.Compose(
            defaults.BasePrompt, effective.Subject, effective.ArtStyle, effective.MoodTone,
            effective.NegativeTerms, effective.Instructions, defaults.Niche, defaults.StyleModifiers,
            effective.Keywords, effective.Description);

        await aiPrompts.AddAsync(new AiPrompt
        {
            Id = Guid.NewGuid(),
            ProductId = row.ProductId!.Value,
            DesignTemplateId = product?.DesignTemplateId,
            OriginalDescription = product?.InputDescription ?? string.Empty,
            SystemPrompt = defaults.BasePrompt,
            GeneratedPrompt = generatedPrompt,
            VersionNumber = version,
            BatchJobProductId = row.Id,
            CreatedAt = now
        }, cancellationToken: cancellationToken);
    }

    // The template's defaults with the Seller's own changes to this product, fitted to the phrase it prints: which motifs
    // and description words repeat the phrase depends on the phrase.
    private static PromptComponents EffectiveComponents(PromptComponents defaults, BatchJobProduct row, string? jobInstructions) =>
        ArtworkPromptRules.Fit(WithSellerChanges(defaults, row, jobInstructions));

    // The product carries the Seller's own image prompt, which replaces the design template.
    private static bool HasCustomPrompt(Product? product) => !string.IsNullOrWhiteSpace(product?.CustomPrompt);

    private static PromptComponents WithSellerChanges(PromptComponents defaults, BatchJobProduct row, string? jobInstructions) =>
        defaults with
        {
            Subject = row.CustomSubject ?? defaults.Subject,
            // The product's own image prompt sets the look, so no art style is added to it.
            ArtStyle = defaults.OwnPrompt ? string.Empty : row.CustomArtStyle ?? defaults.ArtStyle,
            MoodTone = row.CustomMoodTone ?? defaults.MoodTone,
            NegativeTerms = row.CustomNegativeTerms ?? string.Empty,
            // The job-level wording applies to products that have no instructions of their own.
            Instructions = row.CustomInstructions ?? jobInstructions?.Trim() ?? string.Empty
        };

    /// <summary>
    /// The rows whose product the Seller gave next to nothing to design from (<see cref="ArtworkPromptRules.IsThin"/>),
    /// worked out from the same pieces the stored prompt was made of, read again now (the template, the product and the
    /// Seller's changes).
    /// </summary>
    // Text the seller is saving for a job or product, checked before it is kept.
    private async Task<Error?> ModerateInputAsync(Guid userId, string subjectType, Guid subjectId,
        IReadOnlyList<ModerationText> texts, CancellationToken cancellationToken)
    {
        if (moderation is null) return null;
        var verdict = await moderation.CheckTextAsync(texts,
            new ModerationContext(userId, ModerationFeatures.DesignGeneration, ModerationDirection.Input, subjectType, subjectId),
            cancellationToken);
        return verdict.IsBlocked ? ModerationErrors.Blocked(verdict) : null;
    }

    // The seller's own text behind one product's prompt, just before its images are asked for: the product, its row's
    // prompt edits, the job's instructions and a personal template. The seller-facing reason when it is blocked.
    private async Task<string?> ModerateRowAsync(JobRun run, BatchJobProduct row, Product? product, DesignTemplate? template,
        CancellationToken cancellationToken)
    {
        if (moderation is null) return null;
        var texts = new List<ModerationText>();
        if (product is not null)
            texts.AddRange(ModerationTexts.Product(product.Name, product.NicheCategory, product.MainKeywords,
                product.InputDescription, product.DesiredDesignText, product.CustomPrompt));
        texts.Add(new ModerationText("the subject", row.CustomSubject));
        texts.Add(new ModerationText("the art style", row.CustomArtStyle));
        texts.Add(new ModerationText("the mood", row.CustomMoodTone));
        texts.Add(new ModerationText("the instructions", row.CustomInstructions ?? ReadInstructions(run.Job.Config)));
        if (template is { IsSystemTemplate: false })
            texts.Add(new ModerationText("your design template", template.BasePrompt));
        var verdict = await moderation.CheckTextAsync(texts,
            new ModerationContext(run.Job.UserId, ModerationFeatures.DesignGeneration, ModerationDirection.Input,
                ModerationSubjects.ProductPrompt, row.Id),
            cancellationToken);
        return verdict.IsBlocked ? ModerationPolicy.BlockedMessage(verdict) : null;
    }

    private async Task<HashSet<Guid>> ThinRowsAsync(BatchJob job, IEnumerable<BatchJobProduct> rows,
        IReadOnlyDictionary<Guid, Product> productById, CancellationToken cancellationToken)
    {
        var thin = new HashSet<Guid>();
        var jobInstructions = ReadInstructions(job.Config);
        foreach (var row in rows)
        {
            if (row.ProductId is not Guid productId || !productById.TryGetValue(productId, out var product)) continue;
            // The Seller's own prompt is all there is to design from: it is thin when it is only a few words.
            if (HasCustomPrompt(product))
            {
                // Instructions added to it describe the design as well.
                var instructions = row.CustomInstructions ?? jobInstructions ?? string.Empty;
                if (ArtworkPromptRules.IsThinCustomPrompt($"{product.CustomPrompt} {instructions}")) thin.Add(row.Id);
                continue;
            }
            var defaults = await PromptDefaultsResolver.ResolveAsync(product, designTemplates, styleArtPresets, cancellationToken);
            if (ArtworkPromptRules.IsThin(WithSellerChanges(defaults, row, jobInstructions))) thin.Add(row.Id);
        }
        return thin;
    }

    /// <summary>
    /// The phrase each row's designs print (null for a design that prints no words), worked out from the same pieces the
    /// stored prompt was made of, read again now, as <see cref="ThinRowsAsync"/> does. A row whose product is gone is
    /// left out, and its designs are not checked.
    /// </summary>
    private async Task<Dictionary<Guid, string?>> PrintedPhrasesAsync(BatchJob job, IEnumerable<BatchJobProduct> rows,
        IReadOnlyDictionary<Guid, Product> productById, IReadOnlyDictionary<Guid, AiPrompt> promptByRow, CancellationToken cancellationToken)
    {
        var phrases = new Dictionary<Guid, string?>();
        var jobInstructions = ReadInstructions(job.Config);
        foreach (var row in rows)
        {
            if (row.ProductId is not Guid productId || !productById.TryGetValue(productId, out var product)
                || !promptByRow.TryGetValue(row.Id, out var prompt))
                continue;
            if (!ArtworkPromptRules.PrintsExactPhrase(prompt.SystemPrompt))
            {
                phrases[row.Id] = null;
                continue;
            }
            var defaults = await PromptDefaultsResolver.ResolveAsync(product, designTemplates, styleArtPresets, cancellationToken);
            var phrase = WithSellerChanges(defaults, row, jobInstructions).Subject.Trim();
            phrases[row.Id] = phrase.Length > 0 ? phrase : null;
        }
        return phrases;
    }

    // What every product of a job being processed shares. PrintedPhrases is null when the text of designs is not checked.
    // With UseSystemKeys the images are made on the platform's keys, and ApiKey (the Seller's own, null without one) only
    // once those are used up for the day.
    private sealed record JobRun(BatchJob Job, IImageGenerationProvider ImageProvider, string? ApiKey, string AspectRatio, int VariationCount,
        bool? RequireApproval, string ReviewedStatus, JobStop Stop, IReadOnlyDictionary<Guid, string?>? PrintedPhrases = null,
        bool UseSystemKeys = false, bool AllowOwnKey = true);

    // The designs a product already has in the job when it is generated again: the new ones are numbered after them,
    // and the product keeps them, so it does not fail when none of the new ones can be made.
    private sealed record RowHistory(int LastVariation, bool HasApproved);

    // Set once the provider turns the account away (no credits, a refused key): the job asks for no further image.
    private sealed class JobStop
    {
        private string? reason;

        public string? Reason => Volatile.Read(ref reason);

        // True for the image that stopped the job; the ones that meet the same refusal later change nothing.
        public bool TrySet(string reason) => Interlocked.CompareExchange(ref this.reason, reason, null) is null;
    }

    // Every repository here shares one DbContext, which two images must never use at the same moment: while a
    // job's images are made side by side, each read or write of it waits its turn here.
    private readonly SemaphoreSlim dbGate = new(1, 1);

    private async Task<T> WithDbAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken)
    {
        await dbGate.WaitAsync(cancellationToken);
        try
        {
            return await work();
        }
        finally
        {
            dbGate.Release();
        }
    }

    private Task WithDbAsync(Func<Task> work, CancellationToken cancellationToken) =>
        WithDbAsync(async () =>
        {
            await work();
            return true;
        }, cancellationToken);

    // Makes every variation of one product, side by side, then records how the product came out.
    private async Task ProcessRowAsync(JobRun run, BatchJobProduct row, AiPrompt? prompt, Product? product, DesignTemplate? template,
        bool enrich, RowHistory? history, int variationCount, SemaphoreSlim imageSlots, CancellationToken cancellationToken)
    {
        var job = run.Job;
        if (prompt is null)
        {
            await WithDbAsync(async () =>
            {
                var now = timeProvider.GetUtcNow().UtcDateTime;
                row.Status = BatchJobProductStatuses.Failed;
                row.ErrorMessage = "No synthesized prompt was found for this product.";
                row.CompletedAt = now;
                row.UpdatedAt = now;
                await batchJobProducts.UpdateAsync(row, cancellationToken: cancellationToken);
                job.FailedProducts = (job.FailedProducts ?? 0) + 1;
                job.ProcessedProducts = (job.ProcessedProducts ?? 0) + 1;
                await batchJobs.UpdateAsync(job, cancellationToken: cancellationToken);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }, cancellationToken);
            return;
        }

        // A graphic printed on its own needs no backdrop: a provider that can leave it transparent is asked to, any
        // other is asked for a plain white one that is cut out afterwards.
        var graphicPrint = product is not null && GraphicPrintTypes.Contains(product.ProductType);
        var transparent = graphicPrint && run.ImageProvider.SupportsTransparentBackground;
        var cutOut = graphicPrint && !transparent;
        if (enrich)
            await WithDbAsync(() => LogAsync(run.Job.Id, row.Id, "info", "prompt_enriched",
                "The product has little detail, so the provider fills out the prompt itself.", cancellationToken), cancellationToken);
        // Which lettering belongs in the artwork is decided by the template the prompt was made from, so prompts
        // stored before this rule existed get it too when they are retried. Each design of the product gets its own
        // request: with a phrase template, its number decides where the featured illustration goes.
        var ownPrompt = HasCustomPrompt(product);
        // The template's negative terms, unless the Seller wrote their own: those are already in the stored prompt. A
        // design made from the Seller's own prompt has no template to take them from, so it avoids the usual faults.
        var avoid = ownPrompt
            ? ArtworkPromptRules.CustomAvoidInstruction(prompt.SystemPrompt)
            : ArtworkPromptRules.AvoidInstruction(template?.NegativePrompt);
        DesignRequest RequestFor(int design)
        {
            var instructions = new List<string>
            {
                prompt.GeneratedPrompt,
                ArtworkPromptRules.LetteringInstruction(prompt.SystemPrompt, graphicPrint, ownPrompt, design),
                ArtworkPromptRules.UnbrandedInstruction
            };
            if (row.CustomNegativeTerms is null && avoid.Length > 0)
                instructions.Add(avoid);
            if (product is not null && ProductTraits.PersonUseOf(product.ProductType) == PersonUse.OnHead)
            {
                instructions.Add(CapInstruction);
                instructions.Add(EmbroideryInstruction);
            }
            if (graphicPrint) instructions.Add(transparent ? TransparentGraphicPrintInstruction : GraphicPrintInstruction);
            else if (string.IsNullOrWhiteSpace(prompt.SystemPrompt)) instructions.Add(FullBleedArtworkInstruction);
            return new(string.Join("\n", instructions), ArtworkPromptRules.IllustrationPlacement(prompt.SystemPrompt, ownPrompt, design));
        }

        // Everything the seller wrote that went into this product's prompt is checked once more before any image is
        // asked for: text saved before the guardrail existed, or imported with the keyword filter only, is checked
        // here in full. A blocked product gets no image, as if the provider had blocked every one.
        if (await ModerateRowAsync(run, row, product, template, cancellationToken) is { } blocked)
        {
            await WithDbAsync(async () =>
            {
                await LogAsync(job.Id, row.Id, "warning", "generation_blocked", "Content policy: " + blocked, cancellationToken);
                await CompleteRowAsync(run, row, product,
                    Enumerable.Range(0, variationCount).Select(_ => new VariationOutcome(false, blocked)).ToArray(),
                    history, cancellationToken);
            }, cancellationToken);
            return;
        }

        // Until now the product was only waiting its turn. Saved with the log entry of its first image.
        if (product is not null)
        {
            await WithDbAsync(async () =>
            {
                product.ProcessingStatus = BatchJobProductStatuses.GeneratingImage;
                product.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
                await products.UpdateAsync(product, cancellationToken: cancellationToken);
            }, cancellationToken);
        }

        var lastVariation = history?.LastVariation ?? 0;
        var outcomes = await Task.WhenAll(Enumerable.Range(0, variationCount).Select(variation =>
            GenerateVariationAsync(run, row, prompt, RequestFor(lastVariation + variation), enrich, transparent, cutOut, variation,
                variationCount, lastVariation, imageSlots, cancellationToken)));

        await WithDbAsync(() => CompleteRowAsync(run, row, product, outcomes, history, cancellationToken), cancellationToken);
        await NotifyChangedAsync(job);
    }

    // How one requested design came out: saved, or not made, with the provider's reason when it blocked it (a safety or
    // copyright check), which the Seller is shown.
    // What one design is asked for with: the full request prompt, and where it puts the featured illustration (kept with
    // the image, to compare how each place comes out), when it says.
    private sealed record DesignRequest(string Prompt, string? Placement);

    // `Held`: the design was kept but its content check could not run, so it waits for the Seller even when approval is
    // automatic (approving it checks it again).
    private sealed record VariationOutcome(bool Saved, string? BlockedReason = null, bool Held = false)
    {
        public static readonly VariationOutcome Made = new(true);
        public static readonly VariationOutcome MadeUnchecked = new(true, Held: true);
        public static readonly VariationOutcome Lost = new(false);
    }

    /// <summary>
    /// Makes one image once a slot is free and saves it, and says how it went. Only the provider call, the
    /// cut-out and the upload run alongside other images; everything written goes through WithDbAsync.
    /// </summary>
    /// <param name="variationCount">How many designs the product is getting this time.</param>
    /// <param name="lastVariation">The highest variation number the product already has in the job; the new one follows it.</param>
    private async Task<VariationOutcome> GenerateVariationAsync(JobRun run, BatchJobProduct row, AiPrompt prompt, DesignRequest request,
        bool enrich, bool transparent, bool cutOut, int variation, int variationCount, int lastVariation, SemaphoreSlim imageSlots,
        CancellationToken cancellationToken)
    {
        var job = run.Job;

        await imageSlots.WaitAsync(cancellationToken);
        try
        {
            // The provider already turned the account away: asking again would only be refused again.
            if (run.Stop.Reason is not null) return VariationOutcome.Lost;

            // Saved with the log entry: the job's update time tells other workers it is still being worked on.
            await WithDbAsync(async () =>
            {
                job.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
                await batchJobs.UpdateAsync(job, cancellationToken: cancellationToken);
                await LogAsync(job.Id, row.Id, "info", "generation_started",
                    $"Requesting image {variation + 1}/{variationCount} from the provider.", cancellationToken);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }, cancellationToken);

            var started = timeProvider.GetUtcNow();

            // Hard cap for the provider's part of one image (the request, any waiting for it and its download), so
            // nothing can hang the job forever. Started only now: the time spent waiting for a slot does not count.
            using var providerTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            providerTimeout.CancelAfter(settings.Value.ProviderTimeout);

            // An image that needs no cut-out here can go from the provider straight to storage.
            var linkProvider = cutOut ? null : run.ImageProvider as IImageLinkProvider;
            ImageGenerationResult result;
            Guid? quotaReservationId = null;
            var timedOut = false;
            try
            {
                var quota = await WithDbAsync(async () =>
                {
                    var plan = await entitlements.GetAsync(run.Job.UserId, cancellationToken);
                    if (!plan.UsesOnlySystemKeys) return Result.Success<Guid?>(null);
                    if (systemPlanUsage is null)
                        return Result.Failure<Guid?>(SystemPlanUsage.ConfigurationMissing("design image"));
                    return await systemPlanUsage.ReserveAsync(run.Job.UserId, "design",
                        PlanFeatures.DailyDesignImageCap, PlanFeatures.MonthlyDesignImages, cancellationToken);
                }, cancellationToken);
                if (quota.IsFailure)
                {
                    // Stop further variations in this run so remaining slots do not repeatedly hit the exhausted quota.
                    run.Stop.TrySet(quota.Error.Message);
                    result = ImageGenerationResult.Failed(quota.Error.Message, run.ImageProvider.Provider);
                }
                else
                {
                    quotaReservationId = quota.Value;
                    result = await GenerateImageAsync(run, request.Prompt, transparent, enrich, linkProvider, providerTimeout.Token);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                timedOut = ex is OperationCanceledException;
                // Never let one provider failure strand the whole job in "running".
                result = ImageGenerationResult.Failed(timedOut
                    ? "Image generation timed out."
                    : $"Unexpected provider error: {ex.Message}", "unknown");
            }
            var elapsedSeconds = (decimal)(timeProvider.GetUtcNow() - started).TotalSeconds;

            if (!result.IsSuccess)
            {
                // Keep reservation on uncertain timeouts to prevent double-dipping; release on definite provider errors.
                if (!timedOut && quotaReservationId is not null && systemPlanUsage is not null)
                    await systemPlanUsage.ReleaseAsync(quotaReservationId, CancellationToken.None);

                var stopsJob = result.StopsJob && run.Stop.TrySet(result.ErrorMessage ?? "The provider refused the account.");
                await WithDbAsync(async () =>
                {
                    await LogAsync(job.Id, row.Id, "warning",
                        result.IsBlocked ? "generation_blocked" : "generation_failed",
                        result.ErrorMessage ?? "Unknown error", cancellationToken);
                    if (stopsJob)
                        await LogAsync(job.Id, null, "error", "generation_stopped",
                            $"{ImageGenerationProviders.Label(run.ImageProvider.Provider)} is unavailable, so no further image is requested: "
                            + run.Stop.Reason, cancellationToken);
                }, cancellationToken);
                return result.IsBlocked
                    ? new VariationOutcome(false, result.ErrorMessage ?? "The provider blocked the image.")
                    : VariationOutcome.Lost;
            }

            var cutOutStarted = timeProvider.GetTimestamp();
            // Null while the image is still at the provider, behind its link.
            var imageBytes = result.ImageBytes;
            var mimeType = result.MimeType;
            if (cutOut)
                (imageBytes, mimeType) = CutOutBackground(result.ImageBytes!, result.MimeType!);
            var cutOutTime = timeProvider.GetElapsedTime(cutOutStarted);

            // Keyed by the image's own id (created before upload) so each file maps 1:1 to its row
            // and a later regenerate with the same prompt can never overwrite an existing image.
            var designImageId = Guid.NewGuid();

            var storageKey = $"design-images/{designImageId:N}";

            // Storing the image and the platform's own look at it run side by side, so the image only waits for the slower
            // of the two. Its row is written once both are done: nothing links to the file before it has passed.
            using var uploadTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            uploadTimeout.CancelAfter(settings.Value.UploadTimeout);

            // With a link, storage fetches its own copy, and the file is only read here for the content check, which the
            // design has to wait for. The OCR of its text reads the stored file later, in the background.
            var checksImage = moderation is not null && (result.ImageUrl is null || await moderation.ChecksImagesAsync(cancellationToken));
            var reading = linkProvider is not null && result.ImageUrl is not null && checksImage
                ? ReadDesignAsync(linkProvider, result, uploadTimeout.Token)
                : Task.FromResult<DesignRead?>(null);
            var uploading = result.ImageUrl is { } link
                ? UploadDesignFromLinkAsync(link, storageKey, uploadTimeout.Token)
                : UploadDesignAsync(imageBytes!, mimeType!, storageKey, uploadTimeout.Token);

            TimeSpan? readTime = null;
            ModerationVerdict verdict;
            try
            {
                if (await reading is { } read)
                    (imageBytes, mimeType, readTime) = (read.Bytes, read.MimeType, read.Took);
                // An image that could not be read is recorded as not checked, so approving it checks the stored file.
                verdict = !checksImage
                    ? ModerationVerdict.Allowed(ModerationDeciders.Disabled)
                    : await moderation!.CheckImageAsync(imageBytes ?? Array.Empty<byte>(), mimeType ?? "image/png",
                        new ModerationContext(job.UserId, ModerationFeatures.DesignGeneration, ModerationDirection.Output,
                            ModerationSubjects.DesignImage, designImageId), cancellationToken);
            }
            catch
            {
                // Stopped before an answer, as when the job is cancelled: the file never passed, so it does not stay.
                await uploading;
                await DiscardDesignFileAsync(job, row, storageKey);
                throw;
            }
            var upload = await uploading;

            // A blocked image is dropped like one the provider blocked, its file included, even after a failed upload that
            // may still have landed. One that could not be checked is kept but waits for approval, which checks it again.
            if (verdict.IsBlocked)
            {
                await DiscardDesignFileAsync(job, row, storageKey);
                var message = ModerationPolicy.BlockedMessage(verdict);
                await WithDbAsync(() => LogAsync(job.Id, row.Id, "warning", "generation_blocked",
                    "Content policy: " + message, cancellationToken), cancellationToken);
                return new VariationOutcome(false, message);
            }
            var outputCheck = verdict.Decision;

            // Storage could not fetch it from the link: the file goes through this server instead.
            if (upload.Stored is null && result.ImageUrl is not null && linkProvider is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var retryTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                retryTimeout.CancelAfter(settings.Value.UploadTimeout);
                if (imageBytes is null && await ReadDesignAsync(linkProvider, result, retryTimeout.Token) is { } again)
                    (imageBytes, mimeType, readTime) = (again.Bytes, again.MimeType, again.Took);
                if (imageBytes is not null)
                {
                    var fetchTime = upload.Took;
                    var sent = await UploadDesignAsync(imageBytes, mimeType ?? "image/png", storageKey, retryTimeout.Token);
                    upload = sent with { Took = fetchTime + sent.Took };
                }
            }

            if (upload.Stored is not { } uploaded)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await WithDbAsync(() => LogAsync(job.Id, row.Id, "error", "upload_failed",
                    upload.Error ?? "Image upload failed.", cancellationToken), cancellationToken);
                return VariationOutcome.Lost;
            }
            var uploadTime = upload.Took;
            var timing = result.ImageUrl is null ? result : result with { DownloadTime = readTime ?? TimeSpan.Zero };
            var (storedBytes, storedType) = (imageBytes, mimeType);

            // Saved right away, so the image shows up while the others are still being made.
            await WithDbAsync(async () =>
            {
                var usageRecord = new ApiUsageRecord
                {
                    Id = Guid.NewGuid(),
                    UserId = job.UserId,
                    BatchJobId = job.Id,
                    ProductId = row.ProductId,
                    Provider = run.ImageProvider.Provider,
                    Feature = "image_generation",
                    ModelName = result.ModelUsed,
                    RequestUnits = 1,
                    CostUsd = result.EstimatedCostUsd,
                    Status = "success",
                    CreatedAt = timeProvider.GetUtcNow().UtcDateTime
                };
                await apiUsageRecords.AddAsync(usageRecord, cancellationToken: cancellationToken);

                var (width, height) = uploaded.WidthPx > 0 && uploaded.HeightPx > 0
                    ? (uploaded.WidthPx, uploaded.HeightPx)
                    : storedBytes is not null ? TryReadPngDimensions(storedBytes) : (0, 0);
                await designImages.AddAsync(new DesignImage
                {
                    Id = designImageId,
                    ProductId = row.ProductId!.Value,
                    AiPromptId = prompt.Id,
                    BatchJobId = job.Id,
                    BatchJobProductId = row.Id,
                    ApiUsageRecordId = usageRecord.Id,
                    ImageGeneratorModel = result.ModelUsed,
                    StorageProvider = "cloudinary",
                    StorageKey = storageKey,
                    ImageUrl = uploaded.Url,
                    ImageWidthPx = width,
                    ImageHeightPx = height,
                    FileFormat = uploaded.Format ?? FileExtension(storedType),
                    FileSizeMb = Math.Round((uploaded.SizeBytes ?? storedBytes?.Length ?? 0) / 1024m / 1024m, 3),
                    // An image the content check could not look at is never approved automatically.
                    ApprovalStatus = run.RequireApproval == false && outputCheck != ModerationDecision.Unchecked
                        ? ApprovalStatuses.Approved
                        : ApprovalStatuses.Pending,
                    // 1-based: the column's DB default is 1, so EF drops a 0 and the DB stores 1 instead. A product generated
                    // again numbers its new designs after the ones it keeps.
                    VariationIndex = lastVariation + variation + 1,
                    GenerationTimeSeconds = elapsedSeconds,
                    GenerationMetadata = GenerationMetadata(result, request.Placement),
                    CreatedAt = timeProvider.GetUtcNow().UtcDateTime
                }, cancellationToken: cancellationToken);
                await LogTimingAsync(job.Id, row.Id, variation + 1, variationCount,
                    TimeSpan.FromSeconds((double)elapsedSeconds), timing, cutOutTime, uploadTime, cancellationToken);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }, cancellationToken);
            await NotifyChangedAsync(job);

            // Its text is read in the background once it is saved: the result warns the Seller, it never holds the image
            // back, and a full queue only means this design goes unchecked.
            if (textCheckQueue is not null && run.PrintedPhrases is { } phrases && phrases.TryGetValue(row.Id, out var phrase))
                textCheckQueue.TryEnqueue(new DesignTextCheckRequest(designImageId, storedBytes, phrase, storedBytes is null ? storageKey : null));
            return outputCheck == ModerationDecision.Unchecked ? VariationOutcome.MadeUnchecked : VariationOutcome.Made;
        }
        finally
        {
            imageSlots.Release();
        }
    }

    // What became of one design's upload. It never throws, so the content check beside it always gets its answer in.
    private sealed record DesignUpload(PublicImageUploadResult? Stored, string? Error, TimeSpan Took);

    private async Task<DesignUpload> UploadDesignAsync(byte[] imageBytes, string mimeType, string storageKey, CancellationToken cancellationToken)
    {
        var started = timeProvider.GetTimestamp();
        try
        {
            using var stream = new MemoryStream(imageBytes, writable: false);
            // Gemini returns JPEG, so the stored size comes from the upload rather than the bytes.
            var stored = await publicImages.UploadImageWithMetadataAsync(
                new UploadFileDto($"{Guid.NewGuid()}.{FileExtension(mimeType)}", mimeType, stream.Length, stream),
                storageKey,
                cancellationToken);
            return new DesignUpload(stored, null, timeProvider.GetElapsedTime(started));
        }
        catch (Exception ex)
        {
            return new DesignUpload(null, ex is OperationCanceledException ? "Image upload timed out." : ex.Message,
                timeProvider.GetElapsedTime(started));
        }
    }

    private async Task<DesignUpload> UploadDesignFromLinkAsync(string link, string storageKey, CancellationToken cancellationToken)
    {
        var started = timeProvider.GetTimestamp();
        try
        {
            var stored = await publicImages.UploadImageFromUrlAsync(link, storageKey, cancellationToken);
            return new DesignUpload(stored, null, timeProvider.GetElapsedTime(started));
        }
        catch (Exception ex)
        {
            return new DesignUpload(null, ex is OperationCanceledException ? "Image upload timed out." : ex.Message,
                timeProvider.GetElapsedTime(started));
        }
    }

    // The image behind the provider's link, or null when it could not be read. It never throws.
    private sealed record DesignRead(byte[] Bytes, string MimeType, TimeSpan Took);

    private async Task<DesignRead?> ReadDesignAsync(IImageLinkProvider provider, ImageGenerationResult linked, CancellationToken cancellationToken)
    {
        var started = timeProvider.GetTimestamp();
        try
        {
            var read = await provider.DownloadLinkAsync(linked, cancellationToken);
            return read.ImageBytes is { } bytes
                ? new DesignRead(bytes, read.MimeType ?? "image/png", timeProvider.GetElapsedTime(started))
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // Removes a file that did not pass the content check from public storage, even while the job is being cancelled.
    // Deleting a file that never arrived does nothing. One it could not delete is logged, so it can be removed by hand.
    private async Task DiscardDesignFileAsync(BatchJob job, BatchJobProduct row, string storageKey)
    {
        const int attempts = 2;
        Exception? failure = null;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            using var timeout = new CancellationTokenSource(settings.Value.UploadTimeout);
            try
            {
                await publicImages.DeleteImageAsync(storageKey, timeout.Token);
                return;
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        }
        await WithDbAsync(() => LogAsync(job.Id, row.Id, "error", "design_file_not_deleted",
            $"The file {storageKey} did not pass the content check and could not be deleted: {failure?.Message}",
            CancellationToken.None), CancellationToken.None);
    }

    // A product keeps one approved design. Automatic approval approves every design as it is made, so once the product is
    // done the first of the new ones stays approved and the others, earlier ones included, are rejected.
    private async Task KeepOneApprovedDesignAsync(BatchJobProduct row, int lastVariation, CancellationToken cancellationToken)
    {
        // Tracked reads: this job's own new images are already tracked, so a no-tracking copy could not be updated.
        var approved = await designImages.FindAsync(
            image => image.BatchJobProductId == row.Id && image.DeletedAt == null && image.ApprovalStatus == ApprovalStatuses.Approved,
            cancellationToken);
        var kept = approved.Where(image => image.VariationIndex > lastVariation)
            .OrderBy(image => image.VariationIndex).ThenBy(image => image.CreatedAt).FirstOrDefault();
        if (kept is null) return;
        foreach (var image in approved.Where(image => image.Id != kept.Id))
        {
            image.ApprovalStatus = ApprovalStatuses.Rejected;
            await designImages.UpdateAsync(image, cancellationToken: cancellationToken);
        }
    }

    // Records how one product came out once all its variations are done. Called through WithDbAsync.
    private async Task CompleteRowAsync(JobRun run, BatchJobProduct row, Product? product, IReadOnlyList<VariationOutcome> outcomes,
        RowHistory? history, CancellationToken cancellationToken)
    {
        var job = run.Job;
        var successCount = outcomes.Count(outcome => outcome.Saved);
        // A product generated again keeps its earlier designs, so it only fails when it has none at all; it counts as
        // approved while one of its designs is (SetImageApprovalAsync's rule), the new ones being approved automatically
        // or left for review.
        var hasDesigns = successCount > 0 || history is not null;
        // Automatic approval only approves the designs whose content check ran: a product whose new designs all wait
        // (the check was unavailable) needs the Seller's review, like a job without automatic approval.
        var heldCount = outcomes.Count(outcome => outcome.Saved && outcome.Held);
        var hasApproved = history?.HasApproved == true
            || (successCount > heldCount && run.ReviewedStatus == BatchJobProductStatuses.Approved);
        var status = !hasDesigns ? BatchJobProductStatuses.Failed
            : hasApproved ? BatchJobProductStatuses.Approved
            : BatchJobProductStatuses.ImageReviewRequired;
        row.Status = status;
        row.ErrorMessage = RowMessage(outcomes, run.Stop.Reason, keptEarlier: history is not null);
        row.CompletedAt = timeProvider.GetUtcNow().UtcDateTime;
        row.UpdatedAt = row.CompletedAt;
        await batchJobProducts.UpdateAsync(row, cancellationToken: cancellationToken);
        if (successCount == 0 && history is not null)
            await LogAsync(job.Id, row.Id, "warning", "regenerate_failed",
                run.Stop.Reason ?? "No new design could be made; the earlier ones are kept.", cancellationToken);
        if (run.RequireApproval == false && successCount > 0)
            await KeepOneApprovedDesignAsync(row, history?.LastVariation ?? 0, cancellationToken);
        if (run.RequireApproval == false && heldCount > 0 && !hasApproved)
            await LogAsync(job.Id, row.Id, "warning", "approval_held",
                "The content check could not look at this product's designs, so they were not approved automatically. Review them in Design approval.",
                cancellationToken);

        if (product is not null)
        {
            product.ProcessingStatus = status;
            product.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
            await products.UpdateAsync(product, cancellationToken: cancellationToken);
        }

        if (successCount > 0) await IncrementImagesGeneratedAsync(job.UserId, successCount, cancellationToken);

        job.ProcessedProducts = (job.ProcessedProducts ?? 0) + 1;
        if (!hasDesigns) job.FailedProducts = (job.FailedProducts ?? 0) + 1;
        job.ProgressPercentage = job.TotalProducts is > 0
            ? Math.Round(100m * job.ProcessedProducts.Value / job.TotalProducts.Value, 0)
            : job.ProgressPercentage;
        job.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
        await batchJobs.UpdateAsync(job, cancellationToken: cancellationToken);

        // Persist per-row: partial progress survives even if a later row throws or the process stops.
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// What the Seller is told about a product once its designs are done: why it has none, or how many the provider
    /// blocked (a safety or copyright check, such as a real brand or character), so they can change the prompt. Null when
    /// every design was made, or when the only ones lost simply failed and the product kept earlier designs.
    /// </summary>
    private static string? RowMessage(IReadOnlyList<VariationOutcome> outcomes, string? stopReason, bool keptEarlier)
    {
        var requested = outcomes.Count;
        var saved = outcomes.Count(outcome => outcome.Saved);
        var blocked = outcomes.Where(outcome => outcome.BlockedReason is not null).ToList();
        var reason = blocked.Count > 0 ? Sentence(blocked[0].BlockedReason!) : null;

        if (saved == 0 && !keptEarlier)
        {
            // A product left without images because the provider refused the account says why, rather than the generic reason.
            if (stopReason is not null) return stopReason;
            if (reason is null) return "All requested variations failed or were blocked.";
            return blocked.Count == requested
                ? $"{reason} Change the prompt and generate it again."
                : $"No design could be made: {blocked.Count} of {requested} were blocked. {reason}";
        }
        if (reason is null) return null;

        var designs = $"{blocked.Count} of {requested} {(keptEarlier ? "new " : string.Empty)}design{(requested == 1 ? string.Empty : "s")}";
        return $"{designs} {(blocked.Count == 1 ? "was" : "were")} blocked. {reason}";
    }

    private static string Sentence(string text)
    {
        var trimmed = text.Trim();
        return trimmed.EndsWith('.') || trimmed.EndsWith('!') || trimmed.EndsWith('?') ? trimmed : $"{trimmed}.";
    }

    public async Task<Result<BatchJobDetailDto>> GetJobAsync(Guid batchJobId, CancellationToken cancellationToken = default)
    {
        if (currentUser.TryGetUserId() is not Guid userId)
            return Result.Failure<BatchJobDetailDto>(DesignGenerationErrors.Unauthenticated("view"));

        var job = await batchJobs.Query()
            .SingleOrDefaultAsync(x => x.Id == batchJobId && x.UserId == userId && x.DeletedAt == null, cancellationToken);
        if (job is null) return Result.Failure<BatchJobDetailDto>(DesignGenerationErrors.JobNotFound());

        var batchName = await batches.Query().Where(b => b.Id == job.BatchId).Select(b => b.Name).SingleOrDefaultAsync(cancellationToken) ?? string.Empty;

        var rows = await batchJobProducts.Query()
            .Where(r => r.BatchJobId == job.Id)
            .OrderBy(r => r.SequenceOrder)
            .ToListAsync(cancellationToken);
        var productIds = rows.Where(r => r.ProductId.HasValue).Select(r => r.ProductId!.Value).ToList();
        var productInfo = await products.Query().Where(p => productIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, p.ProductType, p.DesiredDesignText, p.CustomPrompt, p.DesignTemplateId })
            .ToDictionaryAsync(p => p.Id, cancellationToken);
        var images = await designImages.Query()
            .Where(i => i.BatchJobId == job.Id && i.DeletedAt == null)
            .OrderBy(i => i.VariationIndex)
            .ThenBy(i => i.CreatedAt)
            .ToListAsync(cancellationToken);
        var imagesByRow = images.Where(i => i.BatchJobProductId.HasValue)
            .GroupBy(i => i.BatchJobProductId!.Value)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<GeneratedImageDto>)g
                .Select(i => new GeneratedImageDto(i.Id, i.ImageUrl, i.VariationIndex, i.ImageWidthPx, i.ImageHeightPx, i.ApprovalStatus,
                    DesignTextCheckDto.From(DesignTextCheck.FromMetadata(i.GenerationMetadata))))
                .ToList());

        var rowDtos = rows.Select(r =>
        {
            var info = r.ProductId.HasValue && productInfo.TryGetValue(r.ProductId.Value, out var found) ? found : null;
            return new BatchJobProductResultDto(
                r.Id, r.ProductId, info?.Name ?? string.Empty, info?.ProductType ?? string.Empty,
                r.SequenceOrder, r.Status, r.ErrorMessage,
                imagesByRow.TryGetValue(r.Id, out var list) ? list : [],
                info?.DesiredDesignText, info?.CustomPrompt, info?.DesignTemplateId, r.CustomInstructions);
        }).ToList();

        var counters = new BatchJobCountersDto(
            rows.Count(r => r.Status is BatchJobProductStatuses.Pending or BatchJobProductStatuses.Queued),
            rows.Count(r => r.Status == BatchJobProductStatuses.GeneratingImage),
            rows.Count(r => r.Status is BatchJobProductStatuses.ImageReviewRequired or BatchJobProductStatuses.Approved),
            rows.Count(r => r.Status == BatchJobProductStatuses.Failed));

        var (variationCount, aspectRatio) = ReadConfig(job.Config);
        return Result.Success(new BatchJobDetailDto(
            job.Id, job.BatchId, batchName, job.Status,
            job.TotalProducts ?? rows.Count, job.ProcessedProducts ?? 0, job.FailedProducts ?? 0,
            job.ProgressPercentage ?? 0, job.StartedAt, job.CompletedAt,
            variationCount, aspectRatio, counters, rowDtos, ReadRequireApproval(job.Config), ReadWorkflowId(job.Config),
            TextCheckPending(images), ReadImageProvider(job.Config)));
    }

    // The text check runs after a design is saved, so it can still be going when the job is done. A design not
    // checked within TextCheckWaitMinutes is taken as never checked (queue full, or the API restarted).
    private bool TextCheckPending(IEnumerable<DesignImage> images)
    {
        if (textCheckQueue is null) return false;
        var since = timeProvider.GetUtcNow().UtcDateTime.AddMinutes(-TextCheckWaitMinutes);
        return images.Any(i => i.CreatedAt > since && DesignTextCheck.FromMetadata(i.GenerationMetadata) is null);
    }

    public async Task<Result<IReadOnlyList<BatchJobSummaryDto>>> ListJobsForBatchAsync(Guid batchId, CancellationToken cancellationToken = default)
    {
        if (currentUser.TryGetUserId() is not Guid userId)
            return Result.Failure<IReadOnlyList<BatchJobSummaryDto>>(DesignGenerationErrors.Unauthenticated("view"));

        if (!await batches.Query().AnyAsync(b => b.Id == batchId && b.UserId == userId && b.DeletedAt == null, cancellationToken))
            return Result.Failure<IReadOnlyList<BatchJobSummaryDto>>(DesignGenerationErrors.BatchNotFound());

        var list = await batchJobs.Query()
            .Where(j => j.BatchId == batchId && j.UserId == userId && j.DeletedAt == null)
            .OrderByDescending(j => j.CreatedAt)
            .Select(j => new { j.Id, j.Status, j.TotalProducts, j.ProcessedProducts, j.FailedProducts, j.CreatedAt, j.StartedAt, j.Config })
            .ToListAsync(cancellationToken);
        // The workflow sits inside the config JSON, so it is read here rather than in the query.
        return Result.Success<IReadOnlyList<BatchJobSummaryDto>>(list
            .Select(j => new BatchJobSummaryDto(j.Id, j.Status, j.TotalProducts ?? 0, j.ProcessedProducts ?? 0, j.FailedProducts ?? 0,
                j.CreatedAt, j.StartedAt, ReadWorkflowId(j.Config)))
            .ToList());
    }

    // One job processes many products with the same DbContext. The usage row must therefore be
    // loaded (or created) once and the same instance reused: querying again would return a second
    // instance with the same key, which EF refuses to track ("another instance ... already tracked").
    private UsageStatistic? cachedUsage;

    private async Task IncrementImagesGeneratedAsync(Guid userId, int count, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);

        if (cachedUsage is null || cachedUsage.UserId != userId)
        {
            cachedUsage = await usageStatistics.Query()
                .SingleOrDefaultAsync(u => u.UserId == userId && u.BillingPeriodStart <= today && u.BillingPeriodEnd >= today, cancellationToken);

            if (cachedUsage is null)
            {
                var subscription = await subscriptions.GetActiveWithPlanAsync(userId, cancellationToken);
                var (periodStart, periodEnd) = UsagePeriod.Containing(today, subscription?.RenewalDate ?? today.AddMonths(1));
                cachedUsage = new UsageStatistic
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    BillingPeriodStart = periodStart,
                    BillingPeriodEnd = periodEnd,
                    ImagesGenerated = count,
                    UpdatedAt = now,
                    CreatedAt = now
                };
                // A brand-new row must only be Added: calling UpdateAsync on it before it is saved would
                // make EF emit an UPDATE for a row that does not exist yet ("affected 0 row(s)").
                await usageStatistics.AddAsync(cachedUsage, cancellationToken: cancellationToken);
                return;
            }
        }

        cachedUsage.ImagesGenerated = (cachedUsage.ImagesGenerated ?? 0) + count;
        cachedUsage.UpdatedAt = now;
        await usageStatistics.UpdateAsync(cachedUsage, cancellationToken: cancellationToken);
    }

    public async Task FailJobAsync(Guid batchJobId, string reason, CancellationToken cancellationToken = default)
    {
        var job = await batchJobs.Query().SingleOrDefaultAsync(x => x.Id == batchJobId, cancellationToken);
        if (job is null || job.Status is BatchJobStatuses.Completed or BatchJobStatuses.PartiallyCompleted or BatchJobStatuses.Failed)
            return;

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var stuck = await batchJobProducts.Query()
            .Where(x => x.BatchJobId == job.Id && x.Status == BatchJobProductStatuses.GeneratingImage)
            .ToListAsync(cancellationToken);
        foreach (var row in stuck)
        {
            row.Status = BatchJobProductStatuses.Failed;
            row.ErrorMessage = reason;
            row.CompletedAt = now;
            row.UpdatedAt = now;
            await batchJobProducts.UpdateAsync(row, cancellationToken: cancellationToken);
        }

        job.FailedProducts = Math.Max(job.FailedProducts ?? 0, stuck.Count);
        job.Status = BatchJobStatuses.Failed;
        job.CompletedAt = now;
        job.UpdatedAt = now;
        await batchJobs.UpdateAsync(job, cancellationToken: cancellationToken);
        await LogAsync(job.Id, null, "error", "job_failed", reason, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task LogAsync(Guid batchJobId, Guid? batchJobProductId, string level, string eventType, string message, CancellationToken cancellationToken) =>
        await batchJobLogs.AddAsync(new BatchJobLog
        {
            Id = Guid.NewGuid(),
            BatchJobId = batchJobId,
            BatchJobProductId = batchJobProductId,
            LogLevel = level,
            EventType = eventType,
            Message = message,
            CreatedAt = timeProvider.GetUtcNow().UtcDateTime
        }, cancellationToken: cancellationToken);

    /// <summary>
    /// Records where the time of one image went, so a slow job can be explained from its log: the provider
    /// call, removing the backdrop, and storing the image.
    /// </summary>
    private async Task LogTimingAsync(Guid batchJobId, Guid batchJobProductId, int variation, int variationCount,
        TimeSpan provider, ImageGenerationResult result, TimeSpan cutOut, TimeSpan upload, CancellationToken cancellationToken)
    {
        var details = new JsonObject
        {
            ["providerMs"] = (long)provider.TotalMilliseconds,
            ["cutOutMs"] = (long)cutOut.TotalMilliseconds,
            ["uploadMs"] = (long)upload.TotalMilliseconds,
        };
        if (result.ImageUrl is not null) details["storedFromLink"] = true;
        // A provider that answers with a link reports making the image and downloading it apart.
        var providerParts = string.Empty;
        if (result.GenerateTime is TimeSpan generate && result.DownloadTime is TimeSpan download)
        {
            details["generateMs"] = (long)generate.TotalMilliseconds;
            details["downloadMs"] = (long)download.TotalMilliseconds;
            providerParts = FormattableString.Invariant($" (generate {generate.TotalSeconds:0.0}s, download {download.TotalSeconds:0.0}s)");
        }

        await batchJobLogs.AddAsync(new BatchJobLog
        {
            Id = Guid.NewGuid(),
            BatchJobId = batchJobId,
            BatchJobProductId = batchJobProductId,
            LogLevel = "debug",
            EventType = ImageTimingEvent,
            Message = FormattableString.Invariant(
                $"Image {variation}/{variationCount}: provider {provider.TotalSeconds:0.0}s{providerParts}, cut-out {cutOut.TotalSeconds:0.0}s, upload {upload.TotalSeconds:0.0}s."),
            Details = details.ToJsonString(),
            DurationMs = (int)(provider + cutOut + upload).TotalMilliseconds,
            CreatedAt = timeProvider.GetUtcNow().UtcDateTime
        }, cancellationToken: cancellationToken);
    }

    // Which prompt rules made the image, and what the provider reports about how it made it (its seed, and the prompt it
    // drew from when it rewrote the one it was sent), kept with the image so it can be compared, looked into or made again.
    // The OCR check of its text is added later, by DesignTextCheckService.
    private static string GenerationMetadata(ImageGenerationResult result, string? placement)
    {
        var metadata = new JsonObject { ["promptVersion"] = DesignPromptVersions.Current };
        if (result.Seed is long seed) metadata["seed"] = seed;
        if (result.ProviderPrompt is { } providerPrompt) metadata["providerPrompt"] = providerPrompt;
        if (placement is not null) metadata["illustrationPlacement"] = placement;
        return metadata.ToJsonString();
    }

    // Connected, checked and not expired: a key a job can be started with.
    private static bool IsUsableKey(ApiKey key, string provider, DateTime now) =>
        string.Equals(key.ServiceProvider, provider, StringComparison.OrdinalIgnoreCase)
        && key.IsActive == true && key.LastCheckSucceeded == true
        && (!key.ExpiresAt.HasValue || key.ExpiresAt > now);

    // Whether a Seller's images are made on the platform's keys: their plan includes it and the platform has keys for
    // the provider.
    private async Task<bool> UsesSystemKeysAsync(Guid userId, string provider, CancellationToken cancellationToken) =>
        systemKeys?.HasKeys(provider) == true
        && (await entitlements.GetAsync(userId, cancellationToken)).IsEnabled(PlanFeatures.SystemImageKeys);

    /// <summary>
    /// BR51: what a run of <paramref name="images"/> images needs to start. On the platform's keys, room under the plan's
    /// daily design image cap; otherwise a connected key of the Seller's own for the provider.
    /// </summary>
    private async Task<Error?> CheckImageKeyAsync(Guid userId, string provider, int images, DateTime now, CancellationToken cancellationToken)
    {
        if ((await entitlements.GetAsync(userId, cancellationToken))?.UsesOnlySystemKeys == true)
            return provider == ImageGenerationProviders.Ideogram && systemKeys?.HasKeys(provider) == true
                ? null : Error.Conflict("SystemImageProviderUnavailable", "This plan uses the APCS Ideogram key. Choose Ideogram or try again when the system key is available.");

        if (await UsesSystemKeysAsync(userId, provider, cancellationToken))
        {
            var cap = await entitlements.RequireDailyCapacityAsync(userId, PlanFeatures.DailyDesignImageCap, images, cancellationToken);
            return cap.IsFailure ? cap.Error : null;
        }

        var ownedKeys = await apiKeys.ListOwnedAsync(userId, cancellationToken);
        return ownedKeys.Any(key => IsUsableKey(key, provider, now)) ? null : DesignGenerationErrors.MissingApiKey(provider);
    }

    /// <summary>
    /// Makes one image on the selected Seller key or on the platform's keys in turn. A platform-key job stops when those
    /// keys are unavailable; the Seller may explicitly retry on their own key.
    /// </summary>
    private async Task<ImageGenerationResult> GenerateImageAsync(JobRun run, string prompt, bool transparent, bool enrich,
        IImageLinkProvider? byLink, CancellationToken cancellationToken)
    {
        var provider = run.ImageProvider;
        Task<ImageGenerationResult> Draw(string key) => byLink is not null
            ? byLink.GenerateLinkAsync(key, prompt, run.AspectRatio, transparent, enrich, cancellationToken)
            : provider.GenerateAsync(key, prompt, run.AspectRatio, transparent, enrich, cancellationToken);

        if (!run.UseSystemKeys || systemKeys is null)
            return await Draw(run.ApiKey!);

        return await systemKeys.GenerateImageAsync(provider.Provider, null, Draw, cancellationToken, run.AllowOwnKey);
    }

    // What the Seller is told when the server running the job cannot decrypt their key, and what to do about it.
    private static string UnreadableKeyMessage(string provider) =>
        $"The {ImageGenerationProviders.Label(provider)} API key could not be read on this server: it was saved through another "
        + "server. Enter the key again in API Keys, then retry the failed products.";

    /// <summary>
    /// Checks a design run against the Seller's plan: a plan must be in effect, the run must fit
    /// the plan's batch size and variation limit, automatic approval must be included when
    /// asked for, and the Seller's other running jobs must leave room under the concurrency limit.
    /// </summary>
    private async Task<Error?> CheckPlanAsync(
        Guid userId,
        Guid jobId,
        int productCount,
        int variationCount,
        bool? requireApproval,
        CancellationToken cancellationToken,
        bool newRun = true)
    {
        var plan = await entitlements.GetAsync(userId, cancellationToken);
        if (plan.MaxBatchSize >= 0 && productCount > plan.MaxBatchSize) return PlanErrors.BatchTooLarge(plan.MaxBatchSize);
        if (plan.Limit(PlanFeatures.DesignVariations) is int maxVariations && variationCount > maxVariations)
            return PlanErrors.TooManyVariations(maxVariations);
        if (requireApproval == false && !plan.IsEnabled(PlanFeatures.AutoApproval))
            return PlanErrors.FeatureLocked(PlanFeatures.AutoApproval);

        if (plan.MaxConcurrentJobs >= 0)
        {
            var running = await batchJobs.Query().CountAsync(x => x.UserId == userId && x.Id != jobId
                && x.DeletedAt == null && BatchJobStatuses.Active.Contains(x.Status.ToLower()), cancellationToken);
            if (running >= plan.MaxConcurrentJobs) return PlanErrors.TooManyConcurrentJobs(plan.MaxConcurrentJobs);
        }

        var designs = await entitlements.RequireFeatureAsync(userId, PlanFeatures.DesignImages, cancellationToken);
        if (designs.IsFailure) return designs.Error;

        // Free and the Pro trial count design runs, images and products; retrying failed images
        // counts only the images.
        var allowances = new List<(string Code, int Requested)>
        {
            (UsageAllowances.DesignImages, productCount * variationCount),
        };
        if (newRun)
        {
            allowances.Add((UsageAllowances.Products, productCount));
            allowances.Add((UsageAllowances.DesignRuns, 1));
        }
        foreach (var (code, requested) in allowances)
        {
            var allowance = await entitlements.RequireAllowanceAsync(userId, code, requested, cancellationToken);
            if (allowance.IsFailure) return allowance.Error;
        }

        return null;
    }

    private static string WriteConfig(string config, int variationCount, string aspectRatio, string? instructions, bool? requireApproval,
        Guid? workflowId, string imageProvider)
    {
        JsonObject root;
        try { root = JsonNode.Parse(config)?.AsObject() ?? new JsonObject(); }
        catch (System.Text.Json.JsonException) { root = new JsonObject(); }

        root[GenerationConfigKeys.VariationCount] = variationCount;
        root[GenerationConfigKeys.AspectRatio] = aspectRatio;
        root[GenerationConfigKeys.ImageProvider] = imageProvider;
        root.Remove("useOwnKeyRetry");
        if (string.IsNullOrWhiteSpace(instructions)) root.Remove(GenerationConfigKeys.Instructions);
        else root[GenerationConfigKeys.Instructions] = instructions.Trim();
        if (requireApproval is null) root.Remove(GenerationConfigKeys.RequireApproval);
        else root[GenerationConfigKeys.RequireApproval] = requireApproval.Value;
        if (workflowId is null) root.Remove(GenerationConfigKeys.WorkflowId);
        else root[GenerationConfigKeys.WorkflowId] = workflowId.Value.ToString();
        return root.ToJsonString();
    }

    /// <summary>
    /// A cancel request is a log row, not a job column: the worker rewrites the whole job row after
    /// every product, so a flag stored on the job would be overwritten before it was seen.
    /// It stays pending until the worker records that it honored it.
    /// </summary>
    private async Task<bool> CancelPendingAsync(Guid batchJobId, CancellationToken cancellationToken)
    {
        var events = await batchJobLogs.Query()
            .Where(log => log.BatchJobId == batchJobId && (log.EventType == CancelRequestedEvent || log.EventType == CancelHonoredEvent))
            .Select(log => new { log.EventType, log.CreatedAt })
            .ToListAsync(cancellationToken);
        var requestedAt = events.Where(e => e.EventType == CancelRequestedEvent).Max(e => e.CreatedAt);
        var honoredAt = events.Where(e => e.EventType == CancelHonoredEvent).Max(e => e.CreatedAt);
        return requestedAt is not null && (honoredAt is null || requestedAt > honoredAt);
    }

    // Fails one product that was still waiting when its job was cancelled; "Retry failed" can run it again.
    private async Task CancelRowAsync(BatchJob job, BatchJobProduct row, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        row.Status = BatchJobProductStatuses.Failed;
        row.ErrorMessage = CancelledMessage;
        row.CompletedAt = now;
        row.UpdatedAt = now;
        await batchJobProducts.UpdateAsync(row, cancellationToken: cancellationToken);

        if (row.ProductId.HasValue)
        {
            var product = await products.Query().SingleOrDefaultAsync(p => p.Id == row.ProductId.Value, cancellationToken);
            if (product is not null)
            {
                product.ProcessingStatus = BatchJobProductStatuses.Failed;
                product.UpdatedAt = now;
                await products.UpdateAsync(product, cancellationToken: cancellationToken);
            }
        }

        job.FailedProducts = (job.FailedProducts ?? 0) + 1;
        job.ProcessedProducts = (job.ProcessedProducts ?? 0) + 1;
        job.ProgressPercentage = job.TotalProducts is > 0
            ? Math.Round(100m * job.ProcessedProducts.Value / job.TotalProducts.Value, 0)
            : job.ProgressPercentage;
        job.UpdatedAt = now;
        await batchJobs.UpdateAsync(job, cancellationToken: cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private const int MaximumApprovalBatch = 500;

    public async Task<Result<ResetProductsResultDto>> ResetProductsAsync(
        Guid batchId,
        ResetProductsRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.TryGetUserId() is not Guid userId)
            return Result.Failure<ResetProductsResultDto>(DesignGenerationErrors.Unauthenticated("reset"));

        var requestedIds = request.ProductIds?.Distinct().ToList();
        if (requestedIds is not null && (requestedIds.Count is 0 or > MaximumApprovalBatch))
            return Result.Failure<ResetProductsResultDto>(Error.Validation($"Choose between 1 and {MaximumApprovalBatch} products."));

        if (!await batches.Query().AnyAsync(b => b.Id == batchId && b.UserId == userId && b.DeletedAt == null, cancellationToken))
            return Result.Failure<ResetProductsResultDto>(DesignGenerationErrors.BatchNotFound());
        // A running job is still writing the status of its products.
        if (await batchJobs.Query().AnyAsync(x => x.BatchId == batchId && x.DeletedAt == null
                && BatchJobStatuses.Active.Contains(x.Status.ToLower()), cancellationToken))
            return Result.Failure<ResetProductsResultDto>(DesignGenerationErrors.ActiveJobExists());

        var candidates = await products.Query()
            .Where(p => p.BatchId == batchId && p.UserId == userId && p.DeletedAt == null
                && (requestedIds == null || requestedIds.Contains(p.Id)))
            .ToListAsync(cancellationToken);
        if (requestedIds is not null && candidates.Count != requestedIds.Count)
            return Result.Failure<ResetProductsResultDto>(DesignGenerationErrors.ProductNotFound());

        // A product under review is resettable once nothing of it is left to decide: every design rejected.
        var underReviewIds = candidates
            .Where(p => p.ProcessingStatus == BatchJobProductStatuses.ImageReviewRequired)
            .Select(p => p.Id)
            .ToList();
        var undecidedIds = await designImages.Query()
            .Where(image => underReviewIds.Contains(image.ProductId) && image.DeletedAt == null
                && image.ApprovalStatus != ApprovalStatuses.Rejected)
            .Select(image => image.ProductId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var resettable = candidates
            .Where(p => p.ProcessingStatus == BatchJobProductStatuses.Failed
                || (p.ProcessingStatus == BatchJobProductStatuses.ImageReviewRequired && !undecidedIds.Contains(p.Id)))
            .ToList();

        // Products named one by one must all qualify; "every product" takes the ones that do.
        if (requestedIds is not null && resettable.Count != candidates.Count)
            return Result.Failure<ResetProductsResultDto>(DesignGenerationErrors.NotResettable());
        if (resettable.Count == 0)
            return Result.Failure<ResetProductsResultDto>(DesignGenerationErrors.NothingToReset());

        var now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (var product in resettable)
        {
            product.ProcessingStatus = BatchJobProductStatuses.Pending;
            product.UpdatedAt = now;
            await products.UpdateAsync(product, cancellationToken: cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(new ResetProductsResultDto(resettable.Count));
    }

    public async Task<Result<ImageApprovalResultDto>> SetImageApprovalAsync(
        Guid batchJobId,
        SetImageApprovalRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.TryGetUserId() is not Guid userId)
            return Result.Failure<ImageApprovalResultDto>(DesignGenerationErrors.Unauthenticated("review"));

        var status = request.Status?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!ApprovalStatuses.All.Contains(status))
            return Result.Failure<ImageApprovalResultDto>(Error.Validation($"Status must be one of: {string.Join(", ", ApprovalStatuses.All)}."));
        var requestedIds = request.DesignImageIds?.Distinct().ToList();
        if (requestedIds is not null && (requestedIds.Count is 0 or > MaximumApprovalBatch))
            return Result.Failure<ImageApprovalResultDto>(Error.Validation($"Choose between 1 and {MaximumApprovalBatch} images."));

        var job = await batchJobs.Query()
            .SingleOrDefaultAsync(x => x.Id == batchJobId && x.UserId == userId && x.DeletedAt == null, cancellationToken);
        if (job is null) return Result.Failure<ImageApprovalResultDto>(DesignGenerationErrors.JobNotFound());
        // Images keep arriving while the job runs, and a retry replaces failed ones, so decisions wait for the job to settle.
        if (job.Status is not (BatchJobStatuses.Completed or BatchJobStatuses.PartiallyCompleted))
            return Result.Failure<ImageApprovalResultDto>(DesignGenerationErrors.ApprovalNotAvailable());

        var images = await designImages.Query()
            .Where(image => image.BatchJobId == job.Id && image.DeletedAt == null)
            .ToListAsync(cancellationToken);

        var approving = status == ApprovalStatuses.Approved;
        List<DesignImage> targets;
        if (requestedIds is null)
        {
            var pending = images.Where(image => image.ApprovalStatus == ApprovalStatuses.Pending);
            // A product keeps one approved design: "every remaining one" approves the first design of each product
            // that has none approved yet.
            targets = approving
                ? pending
                    .Where(image => !images.Any(other => other.ProductId == image.ProductId && other.ApprovalStatus == ApprovalStatuses.Approved))
                    .GroupBy(image => image.ProductId)
                    .Select(group => group.OrderBy(image => image.VariationIndex).ThenBy(image => image.CreatedAt).First())
                    .ToList()
                : pending.ToList();
        }
        else
        {
            targets = images.Where(image => requestedIds.Contains(image.Id)).ToList();
            if (targets.Count != requestedIds.Count)
                return Result.Failure<ImageApprovalResultDto>(DesignGenerationErrors.ImageNotFound());
            if (approving && targets.GroupBy(image => image.ProductId).Any(group => group.Count() > 1))
                return Result.Failure<ImageApprovalResultDto>(DesignGenerationErrors.OneDesignPerProduct());
        }

        var changed = targets.Where(image => image.ApprovalStatus != status).ToList();
        if (approving && moderation is not null)
        {
            // A design kept while its content check was unavailable is checked again before it can be approved.
            foreach (var image in changed)
            {
                var storageKey = image.StorageKey;
                if (await moderation.EnsureApprovableAsync(
                        new ModerationContext(userId, ModerationFeatures.DesignGeneration, ModerationDirection.Output,
                            ModerationSubjects.DesignImage, image.Id),
                        mediaStorage is null || string.IsNullOrEmpty(storageKey)
                            ? null
                            : token => mediaStorage.ReadPublicImageAsync(storageKey, token),
                        cancellationToken) is { } notApprovable)
                    return Result.Failure<ImageApprovalResultDto>(notApprovable);
            }
        }
        foreach (var image in changed)
        {
            image.ApprovalStatus = status;
            await designImages.UpdateAsync(image, cancellationToken: cancellationToken);
        }

        // Approving a design chooses it for its product: the product's other designs are rejected.
        if (approving)
        {
            var chosenProducts = targets.Select(image => image.ProductId).ToHashSet();
            var chosenIds = targets.Select(image => image.Id).ToHashSet();
            foreach (var image in images.Where(image => chosenProducts.Contains(image.ProductId) && !chosenIds.Contains(image.Id)
                         && image.ApprovalStatus != ApprovalStatuses.Rejected))
            {
                image.ApprovalStatus = ApprovalStatuses.Rejected;
                await designImages.UpdateAsync(image, cancellationToken: cancellationToken);
                changed.Add(image);
            }
        }

        await RefreshReviewStatusAsync(images, changed, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success(new ImageApprovalResultDto(
            changed.Count,
            images.Count(image => image.ApprovalStatus == ApprovalStatuses.Pending),
            images.Count(image => image.ApprovalStatus == ApprovalStatuses.Approved),
            images.Count(image => image.ApprovalStatus == ApprovalStatuses.Rejected)));
    }

    // A product counts as approved while one of its images is, and goes back to waiting for review when
    // the last approved one is taken back. Products that failed or are still being generated are left alone.
    private async Task RefreshReviewStatusAsync(IReadOnlyList<DesignImage> images, IReadOnlyList<DesignImage> changed, CancellationToken cancellationToken)
    {
        var rowIds = changed.Where(image => image.BatchJobProductId.HasValue).Select(image => image.BatchJobProductId!.Value).Distinct().ToList();
        if (rowIds.Count == 0) return;

        var rows = await batchJobProducts.Query().Where(row => rowIds.Contains(row.Id)).ToListAsync(cancellationToken);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (var row in rows)
        {
            if (row.Status is not (BatchJobProductStatuses.ImageReviewRequired or BatchJobProductStatuses.Approved)) continue;

            var hasApproved = images.Any(image => image.BatchJobProductId == row.Id && image.ApprovalStatus == ApprovalStatuses.Approved);
            var status = hasApproved ? BatchJobProductStatuses.Approved : BatchJobProductStatuses.ImageReviewRequired;
            if (row.Status == status) continue;

            row.Status = status;
            row.UpdatedAt = now;
            await batchJobProducts.UpdateAsync(row, cancellationToken: cancellationToken);

            if (!row.ProductId.HasValue) continue;
            var product = await products.Query().SingleOrDefaultAsync(item => item.Id == row.ProductId.Value, cancellationToken);
            if (product is null) continue;
            product.ProcessingStatus = status;
            product.UpdatedAt = now;
            await products.UpdateAsync(product, cancellationToken: cancellationToken);
        }
    }

    public async Task<Result> CancelAsync(Guid batchJobId, CancellationToken cancellationToken = default)
    {
        if (currentUser.TryGetUserId() is not Guid userId)
            return Result.Failure(DesignGenerationErrors.Unauthenticated("cancel"));

        var job = await batchJobs.Query()
            .SingleOrDefaultAsync(x => x.Id == batchJobId && x.UserId == userId && x.DeletedAt == null, cancellationToken);
        if (job is null) return Result.Failure(DesignGenerationErrors.JobNotFound());
        if (job.Status is not (BatchJobStatuses.Queued or BatchJobStatuses.Running))
            return Result.Failure(DesignGenerationErrors.NotCancellable());

        // Asking twice changes nothing: the worker is already going to stop.
        if (!await CancelPendingAsync(job.Id, cancellationToken))
        {
            await LogAsync(job.Id, null, "info", CancelRequestedEvent, "Cancellation requested by the user.", cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }

    /// <summary>The job's approval mode: null for jobs started before approval existed.</summary>
    private static bool? ReadRequireApproval(string config)
    {
        try
        {
            return (bool?)JsonNode.Parse(config)?[GenerationConfigKeys.RequireApproval];
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The workflow the job was started from: null when it was started outside one.</summary>
    private static Guid? ReadWorkflowId(string config)
    {
        try
        {
            return Guid.TryParse((string?)JsonNode.Parse(config)?[GenerationConfigKeys.WorkflowId], out var workflowId) ? workflowId : null;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The job-level wording for products that have none of their own: null when the job has none.</summary>
    private static string? ReadInstructions(string config)
    {
        try
        {
            return (string?)JsonNode.Parse(config)?[GenerationConfigKeys.Instructions];
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The provider the job's images are made with: Gemini for jobs started before there was a choice.</summary>
    private static string ReadImageProvider(string config)
    {
        try
        {
            return (string?)JsonNode.Parse(config)?[GenerationConfigKeys.ImageProvider] is { Length: > 0 } provider
                ? provider
                : ImageGenerationProviders.Default;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return ImageGenerationProviders.Default;
        }
    }

    private static string SetOwnKeyRetry(string config, bool enabled)
    {
        JsonObject root;
        try { root = JsonNode.Parse(config)?.AsObject() ?? new JsonObject(); }
        catch (System.Text.Json.JsonException) { root = new JsonObject(); }
        if (enabled) root["useOwnKeyRetry"] = true;
        else root.Remove("useOwnKeyRetry");
        return root.ToJsonString();
    }

    private static bool ReadOwnKeyRetry(string config)
    {
        try { return (bool?)JsonNode.Parse(config)?["useOwnKeyRetry"] == true; }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException) { return false; }
    }

    // The one product being generated again and how many designs it gets: a product is only regenerated once its job
    // has finished, so there is never more than one at a time.
    private sealed record RegenerateRequest(Guid RowId, int VariationCount);

    private static string WriteRegenerate(string config, Guid rowId, int variationCount)
    {
        JsonObject root;
        try { root = JsonNode.Parse(config)?.AsObject() ?? new JsonObject(); }
        catch (System.Text.Json.JsonException) { root = new JsonObject(); }

        root.Remove("useOwnKeyRetry");

        root[GenerationConfigKeys.Regenerate] = new JsonObject
        {
            [GenerationConfigKeys.RegenerateRowId] = rowId.ToString(),
            [GenerationConfigKeys.VariationCount] = variationCount
        };
        return root.ToJsonString();
    }

    private static RegenerateRequest? ReadRegenerate(string config)
    {
        try
        {
            var node = JsonNode.Parse(config)?[GenerationConfigKeys.Regenerate];
            return Guid.TryParse((string?)node?[GenerationConfigKeys.RegenerateRowId], out var rowId)
                && (int?)node?[GenerationConfigKeys.VariationCount] is int count
                && count is >= GenerationConfigKeys.MinVariationCount and <= GenerationConfigKeys.MaxVariationCount
                ? new RegenerateRequest(rowId, count)
                : null;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static (int VariationCount, string AspectRatio) ReadConfig(string config)
    {
        try
        {
            var node = JsonNode.Parse(config);
            var variationCount = (int?)node?[GenerationConfigKeys.VariationCount] ?? GenerationConfigKeys.DefaultVariationCount;
            var aspectRatio = (string?)node?[GenerationConfigKeys.AspectRatio] ?? GenerationConfigKeys.DefaultAspectRatio;
            return (variationCount, aspectRatio);
        }
        catch (System.Text.Json.JsonException)
        {
            return (GenerationConfigKeys.DefaultVariationCount, GenerationConfigKeys.DefaultAspectRatio);
        }
    }

    private static string FileExtension(string? mimeType) => mimeType?.Split('/').LastOrDefault() ?? "png";

    /// <summary>
    /// Reads width/height straight out of a PNG header (bytes 16-23, big-endian) without a
    /// System.Drawing/ImageSharp dependency. Gemini's documented output format is PNG; any other
    /// format falls back to 0x0 rather than guessing.
    /// </summary>
    // A transparent PNG when the backdrop could be removed; otherwise the image exactly as generated.
    private (byte[] Bytes, string MimeType) CutOutBackground(byte[] bytes, string mimeType)
    {
        try
        {
            return backgroundRemover.RemoveBackground(bytes) is { } png ? (png, "image/png") : (bytes, mimeType);
        }
        catch (Exception)
        {
            // An image the processor can't read is still a valid design; keep it unchanged.
            return (bytes, mimeType);
        }
    }

    private static (int Width, int Height) TryReadPngDimensions(byte[] bytes)
    {
        const string pngSignature = "\x89PNG\r\n\x1a\n";
        if (bytes.Length < 24 || System.Text.Encoding.Latin1.GetString(bytes, 0, 8) != pngSignature)
            return (0, 0);

        var width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
        var height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
        return (width, height);
    }
}
