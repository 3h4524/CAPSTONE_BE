using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.BatchMockups.Common;
using APCS.Application.Features.ListingContent;
using APCS.Application.Features.Shops;
using APCS.Application.Features.Shops.Dtos.Response;
using APCS.Application.Features.WorkflowProducts.Dtos.Request;
using APCS.Application.Features.WorkflowProducts.Dtos.Response;
using APCS.Application.Features.Workflows;
using APCS.Common.Models;
using APCS.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace APCS.Application.Features.WorkflowProducts;

/// <summary>
/// The products the seller's workflows made, across batches and workflows: one per design of a batch product, read from
/// the newest run of that design.
/// </summary>
public interface IWorkflowProductService
{
    Task<Result<PagedResult<WorkflowProductSummaryDto>>> ListAsync(ListWorkflowProductsRequestDto request, CancellationToken cancellationToken = default);

    Task<Result<WorkflowProductFiltersDto>> GetFiltersAsync(CancellationToken cancellationToken = default);

    Task<Result<WorkflowProductDetailDto>> GetAsync(Guid runId, CancellationToken cancellationToken = default);

    /// <summary>Sends the product's saved listing to the Printify product the run made (and on to its Etsy listing).</summary>
    Task<Result<PrintifyProductDto>> PushListingAsync(Guid runId, CancellationToken cancellationToken = default);
}

public sealed class WorkflowProductService(
    ICurrentUser currentUser,
    IRepository<WorkflowRun> runs,
    IRepository<WorkflowNodeRun> nodes,
    IRepository<MockupImage> mockups,
    IRepository<DesignImage> designs,
    IRepository<ListingTitle> titles,
    IRepository<PromoVideo> videos,
    IListingContentService listingContent,
    IPrintifyService printify,
    IMediaStorage storage,
    ICurrentMockups? currentMockups = null,
    IRepository<BatchJobProduct>? jobProducts = null) : IWorkflowProductService
{
    public const int MaxPageSize = 60;

    private static readonly string[] InProgress = ["queued", "running"];
    private static readonly string[] NeedsAction = ["waiting_for_input", "waiting_for_review"];

    public async Task<Result<PagedResult<WorkflowProductSummaryDto>>> ListAsync(ListWorkflowProductsRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not Guid userId)
            return Result.Failure<PagedResult<WorkflowProductSummaryDto>>(Unauthenticated());
        if (!string.IsNullOrWhiteSpace(request.Status) && !WorkflowProductStatuses.All.Contains(request.Status))
            return Result.Failure<PagedResult<WorkflowProductSummaryDto>>(Error.Validation(
                $"Status must be one of: {string.Join(", ", WorkflowProductStatuses.All)}."));

        var query = Latest(userId);
        if (request.BatchId is { } batchId) query = query.Where(run => run.Product.BatchId == batchId);
        if (request.WorkflowId is { } workflowId) query = query.Where(run => run.WorkflowId == workflowId);
        if (!string.IsNullOrWhiteSpace(request.ProductType))
        {
            var type = request.ProductType.Trim().ToLower();
            query = query.Where(run => run.Product.ProductType.ToLower() == type);
        }
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim().ToLower();
            query = query.Where(run => run.Product.Name.ToLower().Contains(term) || run.Product.Batch.Name.ToLower().Contains(term));
        }
        query = request.Status switch
        {
            WorkflowProductStatuses.InProgress => query.Where(run => InProgress.Contains(run.Status)),
            WorkflowProductStatuses.NeedsAction => query.Where(run => NeedsAction.Contains(run.Status)),
            WorkflowProductStatuses.Completed or WorkflowProductStatuses.Failed or WorkflowProductStatuses.Cancelled =>
                query.Where(run => run.Status == request.Status),
            WorkflowProductStatuses.Published => query.Where(run => run.WorkflowNodeRuns.Any(node =>
                node.NodeType == WorkflowCapabilityRegistry.PrintifyStep && node.Status == "succeeded")),
            _ => query,
        };

        var pageSize = Math.Clamp(request.PageSize, 1, MaxPageSize);
        var pageNumber = Math.Max(1, request.PageNumber);
        var total = await query.CountAsync(cancellationToken);
        var rows = await Project(query.OrderByDescending(run => run.CreatedAt).ThenBy(run => run.Id)
            .Skip((pageNumber - 1) * pageSize).Take(pageSize)).ToListAsync(cancellationToken);
        var built = await BuildAsync(rows, cancellationToken);
        return Result.Success(new PagedResult<WorkflowProductSummaryDto>(built.Select(item => item.Summary).ToArray(), total, pageNumber, pageSize));
    }

    public async Task<Result<WorkflowProductFiltersDto>> GetFiltersAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not Guid userId)
            return Result.Failure<WorkflowProductFiltersDto>(Unauthenticated());
        var rows = await Latest(userId)
            .Select(run => new { run.Product.BatchId, BatchName = run.Product.Batch.Name, run.WorkflowId, WorkflowName = run.Workflow.Name, run.Product.ProductType })
            .ToListAsync(cancellationToken);
        var batches = rows.GroupBy(row => row.BatchId)
            .Select(group => new WorkflowProductOptionDto(group.Key, group.First().BatchName, group.Count()))
            .OrderBy(option => option.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var workflows = rows.GroupBy(row => row.WorkflowId)
            .Select(group => new WorkflowProductOptionDto(group.Key, group.First().WorkflowName, group.Count()))
            .OrderBy(option => option.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var types = rows.Select(row => row.ProductType.Trim().ToLowerInvariant()).Distinct().Order(StringComparer.Ordinal).ToArray();
        return Result.Success(new WorkflowProductFiltersDto(batches, workflows, types));
    }

    public async Task<Result<WorkflowProductDetailDto>> GetAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not Guid userId)
            return Result.Failure<WorkflowProductDetailDto>(Unauthenticated());
        var row = await Project(Owned(userId).Where(run => run.Id == runId)).SingleOrDefaultAsync(cancellationToken);
        if (row is null)
            return Result.Failure<WorkflowProductDetailDto>(NotFound());

        var built = (await BuildAsync([row], cancellationToken)).Single();
        var input = await runs.Query().Where(run => run.Id == runId)
            .Select(run => new WorkflowProductInputDto(run.Product.InputDescription, run.Product.DesiredDesignText, run.Product.MainKeywords,
                run.Product.NicheCategory, run.Product.TargetAudience, run.Product.StylePreset, run.Product.ColorPreference))
            .SingleAsync(cancellationToken);
        var listing = await listingContent.GetAsync(row.ProductId, cancellationToken);
        var sharing = await Latest(userId).CountAsync(run => run.ProductId == row.ProductId && run.Id != runId, cancellationToken);
        var runVideos = await videos.Query()
            .Where(video => video.WorkflowRunId == runId && video.DeletedAt == null && video.StorageKey != null && video.Status == "completed")
            .OrderBy(video => video.ApprovalStatus == "approved" ? 0 : 1).ThenByDescending(video => video.CreatedAt)
            .Select(video => new { video.Id, video.StorageKey, video.StorageVersion, video.ThumbnailStorageKey, video.ThumbnailStorageVersion,
                video.Mode, video.ApprovalStatus, video.VideoDurationSeconds, video.AspectRatio, video.CreatedAt })
            .ToListAsync(cancellationToken);
        var steps = built.Steps
            .OrderBy(step => Array.IndexOf(WorkflowCapabilityRegistry.RunOrder, step.NodeType) is var order && order < 0 ? int.MaxValue : order)
            .Select(step => new WorkflowProductStepDto(step.NodeType, step.Status, step.Stage, step.Progress, step.Error))
            .ToArray();

        return Result.Success(new WorkflowProductDetailDto(
            built.Summary,
            built.Design is { } design ? new WorkflowProductDesignDto(design.Id, design.ImageUrl, design.WidthPx, design.HeightPx, design.ApprovalStatus) : null,
            built.Mockups.Select(mockup => new WorkflowProductMockupDto(mockup.Id, Sign(mockup), mockup.Role, mockup.GarmentColor,
                Approved(mockup) ? "approved" : mockup.ApprovalStatus == "approved" ? "pending" : mockup.ApprovalStatus, mockup.MockupWidthPx, mockup.MockupHeightPx,
                mockup.MetadataRevision, mockup.SourceType, mockup.MockupTemplateId, mockup.DesignImageId)).ToArray(),
            runVideos.Select(video => new WorkflowProductVideoDto(video.Id, storage.SignRead(video.StorageKey!, "video", video.StorageVersion),
                video.ThumbnailStorageKey is null ? null : storage.SignRead(video.ThumbnailStorageKey, "image", video.ThumbnailStorageVersion),
                video.Mode, video.ApprovalStatus, video.VideoDurationSeconds, video.AspectRatio, Utc(video.CreatedAt))).ToArray(),
            listing.IsSuccess ? listing.Value : null,
            sharing,
            steps,
            input,
            row.BatchJobId ?? await NewestJobAsync(row.ProductId, cancellationToken)));
    }

    public async Task<Result<PrintifyProductDto>> PushListingAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not Guid userId)
            return Result.Failure<PrintifyProductDto>(Unauthenticated());
        var run = await Owned(userId).Where(row => row.Id == runId).Select(row => new { row.ProductId }).SingleOrDefaultAsync(cancellationToken);
        if (run is null)
            return Result.Failure<PrintifyProductDto>(NotFound());
        var output = await nodes.Query()
            .Where(node => node.WorkflowRunId == runId && node.NodeType == WorkflowCapabilityRegistry.PrintifyStep)
            .Select(node => node.OutputSnapshot)
            .FirstOrDefaultAsync(cancellationToken);
        if (ReadPublish(output)?.PrintifyProductId is not { } printifyProductId)
            return Result.Failure<PrintifyProductDto>(Error.Validation(
                "This product is not on Printify yet. Its listing is saved here and goes to Printify with the next Push to Printify."));
        return await printify.UpdateListingTextAsync(run.ProductId, printifyProductId, cancellationToken);
    }

    /// <summary>The newest design job the product is in: its mock-ups are the ones a run of the whole batch used.</summary>
    private async Task<Guid?> NewestJobAsync(Guid productId, CancellationToken cancellationToken) => jobProducts is null
        ? null
        : await jobProducts.Query()
            .Where(row => row.ProductId == productId && row.BatchJob.DeletedAt == null)
            .OrderByDescending(row => row.BatchJob.CreatedAt)
            .Select(row => (Guid?)row.BatchJobId)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>The seller's runs whose product and batch still exist.</summary>
    private IQueryable<WorkflowRun> Owned(Guid userId) => runs.Query()
        .Where(run => run.UserId == userId && run.Product.UserId == userId && run.Product.DeletedAt == null && run.Product.Batch.DeletedAt == null);

    /// <summary>
    /// The newest run of each design of each product: a design run again shows once, as it is now. A run of one product
    /// (from before runs were started per design) has no design key and stands for the product.
    /// </summary>
    private IQueryable<WorkflowRun> Latest(Guid userId) => Owned(userId)
        .Where(run => !runs.Query().Any(other => other.ProductId == run.ProductId
            && (other.ArtworkGroupKey ?? string.Empty) == (run.ArtworkGroupKey ?? string.Empty)
            && other.CreatedAt > run.CreatedAt));

    private static IQueryable<RunRow> Project(IQueryable<WorkflowRun> query) => query.Select(run => new RunRow(
        run.Id, run.ProductId, run.Product.Name, run.Product.ProductType, run.Product.BatchId, run.Product.Batch.Name,
        run.WorkflowId, run.Workflow.Name, run.RunGroupId, run.RunGroup == null ? null : run.RunGroup.BatchJobId,
        run.ArtworkGroupKey, run.Status, run.ErrorMessage, run.CreatedAt, run.UpdatedAt, run.CompletedAt));

    private async Task<IReadOnlyList<Built>> BuildAsync(IReadOnlyList<RunRow> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0) return [];
        var runIds = rows.Select(row => row.RunId).ToArray();
        var productIds = rows.Select(row => row.ProductId).Distinct().ToArray();

        var steps = (await nodes.Query().Where(node => runIds.Contains(node.WorkflowRunId))
                .Select(node => new StepRow(node.WorkflowRunId, node.NodeType, node.Status, node.Stage, node.Progress, node.ErrorMessage,
                    node.NodeType == WorkflowCapabilityRegistry.PrintifyStep ? node.OutputSnapshot : null))
                .ToListAsync(cancellationToken))
            .ToLookup(step => step.RunId);
        // As the mock-up review lists them: stored ones only, the newest of each, none an earlier setup left behind.
        var listed = await mockups.Query()
            .Where(mockup => productIds.Contains(mockup.ProductId) && mockup.DeletedAt == null
                && (mockup.SourceType != MockupSources.Generated || mockup.ContentHash != null))
            .ToListAsync(cancellationToken);
        var current = (await currentMockups.CurrentAsync(MockupSources.Current(listed), cancellationToken))
            .Where(mockup => AiStudioFrameIdentity.Read(mockup.Regions) is null)
            .ToLookup(mockup => mockup.ProductId);
        var designRows = (await designs.Query().Where(design => productIds.Contains(design.ProductId) && design.DeletedAt == null)
                .Select(design => new DesignRow(design.Id, design.ProductId, design.ImageUrl, design.ImageWidthPx, design.ImageHeightPx,
                    design.ApprovalStatus, design.VariationIndex, design.IsFinal == true, design.CreatedAt))
                .ToListAsync(cancellationToken))
            .ToLookup(design => design.ProductId);
        var listingTitles = (await titles.Query().Where(title => productIds.Contains(title.ListingContent.ProductId))
                .Select(title => new { title.ListingContent.ProductId, title.VersionNumber, title.CurrentTitle })
                .ToListAsync(cancellationToken))
            .GroupBy(title => title.ProductId)
            .ToDictionary(group => group.Key, group => group.MaxBy(title => title.VersionNumber)!.CurrentTitle);
        var withVideo = (await videos.Query()
                .Where(video => video.WorkflowRunId != null && runIds.Contains(video.WorkflowRunId.Value) && video.DeletedAt == null
                    && video.StorageKey != null && video.Status == "completed")
                .Select(video => video.WorkflowRunId!.Value).Distinct().ToListAsync(cancellationToken))
            .ToHashSet();

        return rows.Select(row =>
        {
            var design = DesignOf(row, designRows[row.ProductId].ToArray());
            var key = row.ArtworkGroupKey ?? design?.Id.ToString();
            var own = current[row.ProductId].Where(mockup => key is null || (mockup.ArtworkGroupKey ?? row.ProductId.ToString()) == key).ToArray();
            var approved = own.Where(Approved).ToArray();
            var cover = SceneSourceResolver.Hero(approved) ?? SceneSourceResolver.Hero(own);
            var runSteps = steps[row.RunId].ToArray();
            var printifyStep = runSteps.FirstOrDefault(step => step.NodeType == WorkflowCapabilityRegistry.PrintifyStep);
            var publish = ReadPublish(printifyStep?.Output);
            var summary = new WorkflowProductSummaryDto(
                row.RunId, row.ProductId, row.ProductName, row.ProductType, row.BatchId, row.BatchName, row.WorkflowId, row.WorkflowName,
                row.RunGroupId, row.BatchJobId, row.ArtworkGroupKey,
                design is null ? null : Math.Max(1, design.VariationIndex),
                cover is not null ? Sign(cover) : design?.ImageUrl,
                approved.Length > 0 ? approved.Length : own.Length,
                row.Status, CurrentStep(row.Status, runSteps), row.Error,
                listingTitles.GetValueOrDefault(row.ProductId), withVideo.Contains(row.RunId),
                printifyStep is null ? null : new WorkflowProductPublishDto(printifyStep.Status, printifyStep.Stage, publish?.PrintifyProductId,
                    publish?.EtsyUrl, printifyStep.Error, publish?.Warnings ?? []),
                Utc(row.CreatedAt)!.Value, Utc(row.UpdatedAt)!.Value, Utc(row.CompletedAt));
            // The detail shows every mock-up of the design, approved first.
            var shown = own.OrderBy(mockup => Approved(mockup) ? 0 : 1).ThenBy(mockup => mockup.Role == "Hero" ? 0 : 1)
                .ThenBy(mockup => mockup.CreatedAt).ToArray();
            return new Built(summary, design, shown, runSteps);
        }).ToArray();
    }

    /// <summary>
    /// The design a run is of: the one its key names; for a run of one product, its approved design (the final one first),
    /// else its newest.
    /// </summary>
    private static DesignRow? DesignOf(RunRow row, IReadOnlyList<DesignRow> productDesigns)
    {
        if (row.ArtworkGroupKey is { } key)
            return Guid.TryParse(key, out var id) ? productDesigns.FirstOrDefault(design => design.Id == id) : null;
        return productDesigns.Where(design => design.ApprovalStatus == "approved")
                .OrderByDescending(design => design.IsFinal).ThenByDescending(design => design.CreatedAt).FirstOrDefault()
            ?? productDesigns.OrderByDescending(design => design.CreatedAt).FirstOrDefault();
    }

    /// <summary>The step a run is at: its line of steps first, since Push to Printify goes its own way beside it.</summary>
    private static string? CurrentStep(string runStatus, IReadOnlyList<StepRow> steps) => runStatus == "completed"
        ? null
        : steps.Where(step => step.Status != "succeeded")
            .OrderBy(step => step.NodeType == WorkflowCapabilityRegistry.PrintifyStep ? 1 : 0)
            .ThenBy(step => Array.IndexOf(WorkflowCapabilityRegistry.RunOrder, step.NodeType) is var order && order < 0 ? int.MaxValue : order)
            .FirstOrDefault()?.NodeType;

    private static PublishNodeState? ReadPublish(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        try { return WorkflowJson.Read<PublishNodeState>(output); }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Approved as it looks now: a mock-up moved after its approval waits for another look.</summary>
    private static bool Approved(MockupImage mockup) => mockup.ApprovalStatus == "approved" && mockup.ApprovedRevision == mockup.MetadataRevision;

    private string Sign(MockupImage mockup) => storage.SignRead(mockup.StorageKey, "image", mockup.StorageVersion);

    private static DateTimeOffset? Utc(DateTime? value) => value is { } time ? new DateTimeOffset(DateTime.SpecifyKind(time, DateTimeKind.Utc)) : null;

    private static Error Unauthenticated() => Error.Unauthorized("WorkflowProducts.Unauthenticated", "Please sign in to see your products.");

    private static Error NotFound() => Error.NotFound("WorkflowProducts.NotFound", "The product was not found.");

    private sealed record RunRow(Guid RunId, Guid ProductId, string ProductName, string ProductType, Guid BatchId, string BatchName,
        Guid WorkflowId, string WorkflowName, Guid? RunGroupId, Guid? BatchJobId, string? ArtworkGroupKey, string Status, string? Error,
        DateTime CreatedAt, DateTime UpdatedAt, DateTime? CompletedAt);

    private sealed record StepRow(Guid RunId, string NodeType, string Status, string? Stage, int Progress, string? Error, string? Output);

    private sealed record DesignRow(Guid Id, Guid ProductId, string ImageUrl, int WidthPx, int HeightPx, string ApprovalStatus,
        int VariationIndex, bool IsFinal, DateTime? CreatedAt);

    private sealed record Built(WorkflowProductSummaryDto Summary, DesignRow? Design, IReadOnlyList<MockupImage> Mockups, IReadOnlyList<StepRow> Steps);
}
