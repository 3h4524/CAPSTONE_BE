using APCS.Application.Features.ListingContent.Dtos;

namespace APCS.Application.Features.WorkflowProducts.Dtos.Response;

/// <summary>
/// One product a workflow made: one design of a batch product and the run that made it (its newest run, when the design
/// was run more than once), or an approved design of a workflow's design job that was never run.
/// </summary>
/// <param name="RunId">The run that made it; null for a design never run (<c>RunStatus</c> is <c>not_started</c>).</param>
/// <param name="RunGroupId">The group of runs the design was run in, started for the whole batch; null for a run of one product.</param>
/// <param name="BatchJobId">The design job of that group, which the workflow page opens the run with.</param>
/// <param name="ArtworkGroupKey">The design the run made its mock-ups and video of; null for a run of one product.</param>
/// <param name="DesignNumber">The number of the design among the product's designs (Design 1, 2...); null for photos the seller uploaded.</param>
/// <param name="PreviewUrl">The design's main mock-up, else the design itself.</param>
/// <param name="CurrentStep">The step the run is at; null once every step is done.</param>
/// <param name="Printify">Where the run's Push to Printify is; null for a workflow without that step.</param>
public sealed record WorkflowProductSummaryDto(
    Guid? RunId,
    Guid ProductId,
    string ProductName,
    string ProductType,
    Guid BatchId,
    string BatchName,
    Guid WorkflowId,
    string WorkflowName,
    Guid? RunGroupId,
    Guid? BatchJobId,
    string? ArtworkGroupKey,
    int? DesignNumber,
    string? PreviewUrl,
    int MockupCount,
    string RunStatus,
    string? CurrentStep,
    string? RunError,
    string? ListingTitle,
    bool HasVideo,
    WorkflowProductPublishDto? Printify,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CompletedAt);

/// <param name="Status">The step's status: <c>pending</c>, <c>running</c>, <c>succeeded</c>, <c>failed</c>...</param>
public sealed record WorkflowProductPublishDto(string Status, string? Stage, string? PrintifyProductId, string? EtsyUrl, string? Error,
    IReadOnlyList<string> Warnings);

/// <summary>What the filters can choose from: only batches, workflows and product types the seller has products of.</summary>
public sealed record WorkflowProductFiltersDto(
    IReadOnlyList<WorkflowProductOptionDto> Batches,
    IReadOnlyList<WorkflowProductOptionDto> Workflows,
    IReadOnlyList<string> ProductTypes);

public sealed record WorkflowProductOptionDto(Guid Id, string Name, int Count);

/// <summary>Everything one workflow product is made of, and where it came from.</summary>
/// <param name="Listing">The product's listing; null when none was written. All designs of the product share it.</param>
/// <param name="DesignsSharingListing">How many other designs of the same product a workflow made, which use the same listing.</param>
/// <param name="MockupJobId">The design job whose mock-ups these are, to move the design on one: the run group's, else (a run of the whole
/// batch) the newest job of the product. Null for a product no design job made.</param>
public sealed record WorkflowProductDetailDto(
    WorkflowProductSummaryDto Summary,
    WorkflowProductDesignDto? Design,
    IReadOnlyList<WorkflowProductMockupDto> Mockups,
    IReadOnlyList<WorkflowProductVideoDto> Videos,
    ListingContentResponseDto? Listing,
    int DesignsSharingListing,
    IReadOnlyList<WorkflowProductStepDto> Steps,
    WorkflowProductInputDto Input,
    Guid? MockupJobId = null);

public sealed record WorkflowProductDesignDto(Guid Id, string Url, int WidthPx, int HeightPx, string ApprovalStatus);

/// <param name="Revision">The mock-up as it is now: a review names it, so one changed meanwhile is not approved unseen.</param>
/// <param name="SourceType">generated when made from a template (the only kind whose design can be moved), else uploaded or AI.</param>
public sealed record WorkflowProductMockupDto(Guid Id, string Url, string Role, string? Color, string ApprovalStatus, int WidthPx, int HeightPx,
    long Revision, string SourceType, Guid? MockupTemplateId, Guid? DesignImageId);

public sealed record WorkflowProductVideoDto(Guid Id, string Url, string? ThumbnailUrl, string Mode, string ApprovalStatus, int DurationSeconds,
    string AspectRatio, DateTimeOffset? CreatedAt);

public sealed record WorkflowProductStepDto(string NodeType, string Status, string? Stage, int Progress, string? Error);

/// <summary>What the seller wrote for the product in its batch.</summary>
public sealed record WorkflowProductInputDto(string Description, string? DesignText, string? Keywords, string? Niche, string? Audience,
    string? Style, string? Colors);
