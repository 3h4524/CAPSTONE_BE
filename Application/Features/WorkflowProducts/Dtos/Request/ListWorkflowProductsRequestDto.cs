namespace APCS.Application.Features.WorkflowProducts.Dtos.Request;

/// <summary>Which of the seller's workflow products to list, and which page of them.</summary>
/// <param name="Search">Part of the product's or its batch's name.</param>
/// <param name="Status">One of <see cref="WorkflowProductStatuses"/>; empty lists every one.</param>
public sealed record ListWorkflowProductsRequestDto(
    int PageNumber = 1,
    int PageSize = 24,
    string? Search = null,
    Guid? BatchId = null,
    Guid? WorkflowId = null,
    string? ProductType = null,
    string? Status = null);

/// <summary>
/// The groups the status filter offers, each standing for run states (or, for published, a finished Printify push; for not
/// started, an approved design of a workflow's design job that was never run).
/// </summary>
public static class WorkflowProductStatuses
{
    public const string InProgress = "in_progress";
    public const string NeedsAction = "needs_action";
    public const string Completed = "completed";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";
    public const string Published = "published";
    public const string NotStarted = "not_started";

    public static readonly string[] All = [InProgress, NeedsAction, Completed, Failed, Cancelled, Published, NotStarted];
}
