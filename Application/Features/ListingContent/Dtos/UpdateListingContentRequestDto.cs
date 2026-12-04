namespace APCS.Application.Features.ListingContent.Dtos;

/// <summary>The seller's own title, description and tags for a product's listing.</summary>
/// <param name="ExpectedVersion">
/// The version the seller edited (<see cref="ListingContentResponseDto.VersionNumber"/>), or 0 for a product without a
/// listing yet. A listing written again since is not overwritten.
/// </param>
public sealed record UpdateListingContentRequestDto(string Title, string Description, IReadOnlyList<string> Tags, int ExpectedVersion);
