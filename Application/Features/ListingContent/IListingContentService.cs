using APCS.Application.Features.ListingContent.Common;
using APCS.Application.Features.ListingContent.Dtos;
using APCS.Common.Models;

namespace APCS.Application.Features.ListingContent;

public interface IListingContentService
{
    /// <param name="observer">When given, the answer is streamed to it as it is written, followed by the outcome.</param>
    Task<Result<ListingContentResponseDto>> GenerateAsync(
        Guid productId,
        CancellationToken cancellationToken = default,
        ListingSeoFeedbackDto? seoFeedback = null,
        IListingGenerationObserver? observer = null);

    Task<Result<ListingRetrievalEvaluationResponse>> EvaluateRetrievalForAdminAsync(
        Guid productId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The product's listing for a workflow step: the one it has when it was written from the product as it is now (or the
    /// seller edited it), so running a workflow again neither writes nor counts it twice; else a new one.
    /// </summary>
    /// <param name="observer">When given, a new listing is streamed to it as it is written; it always gets the outcome.</param>
    Task<Result<ListingContentResponseDto>> GetOrGenerateAsync(
        Guid productId,
        CancellationToken cancellationToken = default,
        IListingGenerationObserver? observer = null);

    Task<Result<ListingContentResponseDto>> GetAsync(
        Guid productId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the seller's own title, description and tags as the listing's next version, kept by later runs of a workflow
    /// instead of a new listing; a product without a listing gets one.
    /// </summary>
    Task<Result<ListingContentResponseDto>> UpdateAsync(
        Guid productId,
        UpdateListingContentRequestDto request,
        CancellationToken cancellationToken = default);

    Task<Result<ListingSeoScoreResponseDto>> EvaluateSeoAsync(
        Guid productId,
        CancellationToken cancellationToken = default);
}
