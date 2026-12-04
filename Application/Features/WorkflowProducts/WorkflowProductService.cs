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
/// the newest run of that design. A design a workflow's design job made and approved that was never run is one too, not
/// started: its design and mock-ups are there to edit before it is run.
/// </summary>
public interface IWorkflowProductService
{
    Task<Result<PagedResult<WorkflowProductSummaryDto>>> ListAsync(ListWorkflowProductsRequestDto request, CancellationToken cancellationToken = default);

    Task<Result<WorkflowProductFiltersDto>> GetFiltersAsync(CancellationToken cancellationToken = default);

    Task<Result<WorkflowProductDetailDto>> GetAsync(Guid runId, CancellationToken cancellationToken = default);

    /// <summary>A design a workflow's design job made and approved that was never run.</summary>
    Task<Result<WorkflowProductDetailDto>> GetNotStartedAsync(Guid designId, CancellationToken cancellationToken = default);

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
    IRepository<BatchJobProduct>? jobProducts = null,
    IRepository<Workflow>? workflows = null) : IWorkflowProductService
{
    public const int MaxPageSize = 60;

    private static readonly string[] InProgress = ["queued", "running"];
    private static readonly string[] NeedsAction = ["waiting_for_input", "waiting_for_review"];
    private const string ApprovedStatus = "approved";
    /// <summary>The setting a design job started from a workflow keeps the workflow under.</summary>
    private const string WorkflowIdKey = "workflowId";

    public async Task<Result<PagedResult<WorkflowProductSummaryDto>>> ListAsync(ListWorkflowProductsRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not Guid userId)
            return Result.Failure<PagedResult<WorkflowProductSummaryDto>>(Unauthenticated());
        if (!string.IsNullOrWhiteSpace(request.Status) && !WorkflowProductStatuses.All.Contains(request.Status))
            return Result.Failure<PagedResult<WorkflowProductSummaryDto>>(Error.Validation(
                $"Status must be one of: {string.Join(", ", WorkflowProductStatuses.All)}."));

        var notStartedOnly = request.Status == WorkflowProductStatuses.NotStarted;
        var withNotStarted = string.IsNullOrWhiteSpace(request.Status) || notStartedOnly;
        var ran = notStartedOnly
            ? []
            : (await FilterRuns(Latest(userId), request).Select(run => new { run.Id, run.CreatedAt }).ToListAsync(cancellationToken))
                .Select(run => new Entry(run.Id, null, run.CreatedAt));
        var waiting = withNotStarted
            ? Filter(await NotStartedAsync(userId, null, null, cancellationToken), request).Select(design => new Entry(null, design, design.CreatedAt))
            : [];
        // Newest first across both: a design never run sits where it was made.
        var entries = ran.Concat(waiting)
            .OrderByDescending(entry => entry.CreatedAt).ThenBy(entry => entry.RunId ?? entry.NotStarted!.DesignId)
            .ToArray();

        var pageSize = Math.Clamp(request.PageSize, 1, MaxPageSize);
        var pageNumber = Math.Max(1, request.PageNumber);
        var page = entries.Skip((pageNumber - 1) * pageSize).Take(pageSize).ToArray();
        var pageRunIds = page.Where(entry => entry.RunId is not null).Select(entry => entry.RunId!.Value).ToArray();
        var rows = pageRunIds.Length == 0
            ? []
            : await Project(runs.Query().Where(run => pageRunIds.Contains(run.Id))).ToListAsync(cancellationToken);
        var builtRuns = (await BuildAsync(rows, cancellationToken)).ToDictionary(item => item.Summary.RunId!.Value);
        var builtDesigns = (await BuildNotStartedAsync(page.Where(entry => entry.NotStarted is not null).Select(entry => entry.NotStarted!).ToArray(),
            cancellationToken)).ToDictionary(item => item.Design!.Id);
        var items = page.Select(entry => entry.RunId is { } runId ? builtRuns[runId].Summary : builtDesigns[entry.NotStarted!.DesignId].Summary)
            .ToArray();
        return Result.Success(new PagedResult<WorkflowProductSummaryDto>(items, entries.Length, pageNumber, pageSize));
    }

    private static IQueryable<WorkflowRun> FilterRuns(IQueryable<WorkflowRun> query, ListWorkflowProductsRequestDto request)
    {
        if (request.BatchId is { } batchId) query = query.Where(run => run.Product.BatchId == batchId);
        if (request.WorkflowId is { } workflowId) query = query.Where(run => run.WorkflowId == workflowId);
        // Translated to SQL's lower(); a StringComparison is not.
#pragma warning disable CA1862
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
#pragma warning restore CA1862
        return request.Status switch
        {
            WorkflowProductStatuses.InProgress => query.Where(run => InProgress.Contains(run.Status)),
            WorkflowProductStatuses.NeedsAction => query.Where(run => NeedsAction.Contains(run.Status)),
            WorkflowProductStatuses.Completed or WorkflowProductStatuses.Failed or WorkflowProductStatuses.Cancelled =>
                query.Where(run => run.Status == request.Status),
            WorkflowProductStatuses.Published => query.Where(run => run.WorkflowNodeRuns.Any(node =>
                node.NodeType == WorkflowCapabilityRegistry.PrintifyStep && node.Status == "succeeded")),
            _ => query,
        };
    }

    /// <summary>The designs never run that the same filters keep.</summary>
    private static IEnumerable<NotStartedDesign> Filter(IEnumerable<NotStartedDesign> designs, ListWorkflowProductsRequestDto request)
    {
        if (request.BatchId is { } batchId) designs = designs.Where(design => design.BatchId == batchId);
        if (request.WorkflowId is { } workflowId) designs = designs.Where(design => design.WorkflowId == workflowId);
        if (!string.IsNullOrWhiteSpace(request.ProductType))
        {
            var type = request.ProductType.Trim();
            designs = designs.Where(design => string.Equals(design.ProductType.Trim(), type, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim();
            designs = designs.Where(design => design.ProductName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || design.BatchName.Contains(term, StringComparison.OrdinalIgnoreCase));
        }
        return designs;
    }

    public async Task<Result<WorkflowProductFiltersDto>> GetFiltersAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not Guid userId)
            return Result.Failure<WorkflowProductFiltersDto>(Unauthenticated());
        var rows = (await Latest(userId)
                .Select(run => new FilterRow(run.Product.BatchId, run.Product.Batch.Name, run.WorkflowId, run.Workflow.Name, run.Product.ProductType))
                .ToListAsync(cancellationToken))
            .Concat((await NotStartedAsync(userId, null, null, cancellationToken))
                .Select(design => new FilterRow(design.BatchId, design.BatchName, design.WorkflowId, design.WorkflowName, design.ProductType)))
            .ToArray();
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
        var sharing = await Latest(userId).CountAsync(run => run.ProductId == row.ProductId && run.Id != runId, cancellationToken)
            + (await NotStartedAsync(userId, row.ProductId, null, cancellationToken)).Count;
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
            built.Mockups.Select(MockupDto).ToArray(),
            runVideos.Select(video => new WorkflowProductVideoDto(video.Id, storage.SignRead(video.StorageKey!, "video", video.StorageVersion),
                video.ThumbnailStorageKey is null ? null : storage.SignRead(video.ThumbnailStorageKey, "image", video.ThumbnailStorageVersion),
                video.Mode, video.ApprovalStatus, video.VideoDurationSeconds, video.AspectRatio, Utc(video.CreatedAt))).ToArray(),
            listing.IsSuccess ? listing.Value : null,
            sharing,
            steps,
            input,
            row.BatchJobId ?? await NewestJobAsync(row.ProductId, cancellationToken)));
    }

    public async Task<Result<WorkflowProductDetailDto>> GetNotStartedAsync(Guid designId, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not Guid userId)
            return Result.Failure<WorkflowProductDetailDto>(Unauthenticated());
        if ((await NotStartedAsync(userId, null, designId, cancellationToken)).SingleOrDefault() is not { } design)
            return Result.Failure<WorkflowProductDetailDto>(NotFound());

        var built = (await BuildNotStartedAsync([design], cancellationToken)).Single();
        var input = await designs.Query().Where(row => row.Id == designId)
            .Select(row => new WorkflowProductInputDto(row.Product.InputDescription, row.Product.DesiredDesignText, row.Product.MainKeywords,
                row.Product.NicheCategory, row.Product.TargetAudience, row.Product.StylePreset, row.Product.ColorPreference))
            .SingleAsync(cancellationToken);
        var listing = await listingContent.GetAsync(design.ProductId, cancellationToken);
        var sharing = await Latest(userId).CountAsync(run => run.ProductId == design.ProductId, cancellationToken)
            + (await NotStartedAsync(userId, design.ProductId, null, cancellationToken)).Count(other => other.DesignId != designId);

        return Result.Success(new WorkflowProductDetailDto(
            built.Summary,
            new WorkflowProductDesignDto(design.DesignId, design.ImageUrl, design.WidthPx, design.HeightPx, design.ApprovalStatus),
            built.Mockups.Select(MockupDto).ToArray(),
            [],
            listing.IsSuccess ? listing.Value : null,
            sharing,
            [],
            input,
            design.JobId));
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

    /// <summary>
    /// The approved designs that a workflow's design job made and no run was started for, by the product's newest such job:
    /// a run group starts only when the seller goes on past the designs, so a job stopped there has products but no runs. A
    /// product run as one (before runs were started per design) counts as run for all its designs.
    /// </summary>
    private async Task<IReadOnlyList<NotStartedDesign>> NotStartedAsync(Guid userId, Guid? productId, Guid? designId,
        CancellationToken cancellationToken)
    {
        if (jobProducts is null || workflows is null) return [];
        // The job's settings are a jsonb column, which SQL's LIKE does not take: the workflow is read from them below.
        var jobs = await jobProducts.Query()
            .Where(row => row.ProductId != null && (productId == null || row.ProductId == productId)
                && row.BatchJob.UserId == userId && row.BatchJob.DeletedAt == null
                && row.Product!.UserId == userId && row.Product.DeletedAt == null && row.Product.Batch.DeletedAt == null)
            .Select(row => new
            {
                ProductId = row.ProductId!.Value, row.BatchJobId, row.BatchJob.Config, row.BatchJob.CreatedAt,
                row.Product!.Name, row.Product.ProductType, row.Product.BatchId, BatchName = row.Product.Batch.Name,
            })
            .ToListAsync(cancellationToken);
        var newest = jobs.GroupBy(job => job.ProductId)
            .Select(group => group.OrderByDescending(job => job.CreatedAt).ThenByDescending(job => job.BatchJobId).First())
            .Select(job => (Job: job, WorkflowId: WorkflowOf(job.Config)))
            .Where(item => item.WorkflowId is not null)
            .ToDictionary(item => item.Job.ProductId);
        if (newest.Count == 0) return [];

        var productIds = newest.Keys.ToArray();
        var workflowIds = newest.Values.Select(item => item.WorkflowId!.Value).Distinct().ToArray();
        var workflowNames = await workflows.Query()
            .Where(workflow => workflowIds.Contains(workflow.Id) && workflow.UserId == userId && workflow.DeletedAt == null)
            .ToDictionaryAsync(workflow => workflow.Id, workflow => workflow.Name, cancellationToken);
        var ranKeys = await runs.Query().Where(run => productIds.Contains(run.ProductId))
            .Select(run => new { run.ProductId, run.ArtworkGroupKey })
            .ToListAsync(cancellationToken);
        var ranWhole = ranKeys.Where(run => run.ArtworkGroupKey == null).Select(run => run.ProductId).ToHashSet();
        var ranDesigns = ranKeys.Where(run => run.ArtworkGroupKey != null).Select(run => run.ArtworkGroupKey!).ToHashSet();
        var approved = await designs.Query()
            .Where(design => productIds.Contains(design.ProductId) && design.DeletedAt == null && design.ApprovalStatus == ApprovedStatus
                && (designId == null || design.Id == designId))
            .Select(design => new { design.Id, design.ProductId, design.ImageUrl, design.ImageWidthPx, design.ImageHeightPx, design.ApprovalStatus,
                design.VariationIndex, design.CreatedAt })
            .ToListAsync(cancellationToken);

        return approved
            .Where(design => !ranWhole.Contains(design.ProductId) && !ranDesigns.Contains(MockupSources.ArtworkGroupKey(design.Id)))
            .Select(design => (Design: design, Job: newest[design.ProductId]))
            .Where(item => workflowNames.ContainsKey(item.Job.WorkflowId!.Value))
            .Select(item => new NotStartedDesign(item.Design.Id, item.Design.ProductId, item.Job.Job.Name, item.Job.Job.ProductType,
                item.Job.Job.BatchId, item.Job.Job.BatchName, item.Job.Job.BatchJobId, item.Job.WorkflowId!.Value,
                workflowNames[item.Job.WorkflowId!.Value], item.Design.VariationIndex, item.Design.ImageUrl, item.Design.ImageWidthPx,
                item.Design.ImageHeightPx, item.Design.ApprovalStatus, item.Design.CreatedAt ?? item.Job.Job.CreatedAt ?? DateTime.MinValue))
            .ToArray();
    }

    /// <summary>The workflow a design job was started from, as its settings name it.</summary>
    private static Guid? WorkflowOf(string config)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(config);
            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && document.RootElement.TryGetProperty(WorkflowIdKey, out var value)
                && value.ValueKind == System.Text.Json.JsonValueKind.String && Guid.TryParse(value.GetString(), out var id)
                    ? id
                    : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// What a design never run shows: its mock-ups as its job makes them now, the newest of each template and color whether
    /// stored yet or not (a composite is stored only when a run reaches Mockup Approval).
    /// </summary>
    private async Task<IReadOnlyList<Built>> BuildNotStartedAsync(IReadOnlyList<NotStartedDesign> items, CancellationToken cancellationToken)
    {
        if (items.Count == 0) return [];
        var productIds = items.Select(item => item.ProductId).Distinct().ToArray();
        var designIds = items.Select(item => (Guid?)item.DesignId).ToArray();
        var made = await mockups.Query()
            .Where(mockup => productIds.Contains(mockup.ProductId) && mockup.DeletedAt == null && mockup.SourceType == MockupSources.Generated
                && designIds.Contains(mockup.DesignImageId) && (mockup.ContentHash != null || mockup.MockupImageUrl != null))
            .ToListAsync(cancellationToken);
        var newestOfSlot = made
            .GroupBy(mockup => (mockup.DesignImageId, mockup.MockupTemplateId, Color: (mockup.VariantKey ?? mockup.GarmentColor)?.ToUpperInvariant()))
            .Select(slot => slot.OrderByDescending(mockup => mockup.CreatedAt).ThenByDescending(mockup => mockup.Id).First())
            .ToArray();
        var current = (await currentMockups.CurrentAsync(newestOfSlot, cancellationToken)).ToLookup(mockup => mockup.DesignImageId);
        var listingTitles = (await titles.Query().Where(title => productIds.Contains(title.ListingContent.ProductId))
                .Select(title => new { title.ListingContent.ProductId, title.VersionNumber, title.CurrentTitle })
                .ToListAsync(cancellationToken))
            .GroupBy(title => title.ProductId)
            .ToDictionary(group => group.Key, group => group.MaxBy(title => title.VersionNumber)!.CurrentTitle);

        return items.Select(item =>
        {
            var own = current[item.DesignId]
                .OrderBy(mockup => Approved(mockup) ? 0 : 1).ThenBy(mockup => mockup.Role == MockupSources.DefaultRole ? 0 : 1)
                .ThenBy(mockup => mockup.CreatedAt).ToArray();
            var cover = SceneSourceResolver.Hero(own);
            var summary = new WorkflowProductSummaryDto(
                null, item.ProductId, item.ProductName, item.ProductType, item.BatchId, item.BatchName, item.WorkflowId, item.WorkflowName,
                null, item.JobId, MockupSources.ArtworkGroupKey(item.DesignId), Math.Max(1, item.VariationIndex),
                cover is not null ? MockupUrl(cover) : item.ImageUrl, own.Length, WorkflowProductStatuses.NotStarted, null, null,
                listingTitles.GetValueOrDefault(item.ProductId), false, null,
                Utc(item.CreatedAt)!.Value, Utc(item.CreatedAt)!.Value, null);
            var design = new DesignRow(item.DesignId, item.ProductId, item.ImageUrl, item.WidthPx, item.HeightPx, item.ApprovalStatus,
                item.VariationIndex, false, item.CreatedAt);
            return new Built(summary, design, own, []);
        }).ToArray();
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

    /// <summary>A stored mock-up's own file, else (a composite not stored yet) the link it is rendered at.</summary>
    private string MockupUrl(MockupImage mockup) => mockup.ContentHash == null && mockup.MockupImageUrl is { } link ? link : Sign(mockup);

    private WorkflowProductMockupDto MockupDto(MockupImage mockup) => new(mockup.Id, MockupUrl(mockup), mockup.Role, mockup.GarmentColor,
        Approved(mockup) ? ApprovedStatus : mockup.ApprovalStatus == ApprovedStatus ? "pending" : mockup.ApprovalStatus,
        mockup.MockupWidthPx, mockup.MockupHeightPx, mockup.MetadataRevision, mockup.SourceType, mockup.MockupTemplateId, mockup.DesignImageId);

    private static DateTimeOffset? Utc(DateTime? value) => value is { } time ? new DateTimeOffset(DateTime.SpecifyKind(time, DateTimeKind.Utc)) : null;

    private static Error Unauthenticated() => Error.Unauthorized("WorkflowProducts.Unauthenticated", "Please sign in to see your products.");

    private static Error NotFound() => Error.NotFound("WorkflowProducts.NotFound", "The product was not found.");

    private sealed record RunRow(Guid RunId, Guid ProductId, string ProductName, string ProductType, Guid BatchId, string BatchName,
        Guid WorkflowId, string WorkflowName, Guid? RunGroupId, Guid? BatchJobId, string? ArtworkGroupKey, string Status, string? Error,
        DateTime CreatedAt, DateTime UpdatedAt, DateTime? CompletedAt);

    private sealed record StepRow(Guid RunId, string NodeType, string Status, string? Stage, int Progress, string? Error, string? Output);

    private sealed record DesignRow(Guid Id, Guid ProductId, string ImageUrl, int WidthPx, int HeightPx, string ApprovalStatus,
        int VariationIndex, bool IsFinal, DateTime? CreatedAt);

    private sealed record Entry(Guid? RunId, NotStartedDesign? NotStarted, DateTime CreatedAt);

    private sealed record FilterRow(Guid BatchId, string BatchName, Guid WorkflowId, string WorkflowName, string ProductType);

    private sealed record NotStartedDesign(Guid DesignId, Guid ProductId, string ProductName, string ProductType, Guid BatchId, string BatchName,
        Guid JobId, Guid WorkflowId, string WorkflowName, int VariationIndex, string ImageUrl, int WidthPx, int HeightPx, string ApprovalStatus,
        DateTime CreatedAt);

    private sealed record Built(WorkflowProductSummaryDto Summary, DesignRow? Design, IReadOnlyList<MockupImage> Mockups, IReadOnlyList<StepRow> Steps);
}
