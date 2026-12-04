using APCS.Application.Features.ListingContent.Dtos;
using APCS.Application.Features.Shops.Common;
using FluentValidation;

namespace APCS.Application.Features.ListingContent.Validators;

/// <summary>Etsy's limits for the text of a listing, so what the seller saves can be sent as it is.</summary>
public sealed class UpdateListingContentValidator : AbstractValidator<UpdateListingContentRequestDto>
{
    public const int MaxDescriptionLength = 10000;

    public UpdateListingContentValidator()
    {
        RuleFor(x => x.Title).Must(title => !string.IsNullOrWhiteSpace(title)).WithMessage("Write a title.")
            .Must(title => (title ?? string.Empty).Trim().Length <= EtsyListingText.MaxTitleLength)
            .WithMessage($"Etsy allows at most {EtsyListingText.MaxTitleLength} characters in a title.");
        RuleFor(x => x.Description).Must(text => !string.IsNullOrWhiteSpace(text)).WithMessage("Write a description.")
            .Must(text => (text ?? string.Empty).Trim().Length <= MaxDescriptionLength)
            .WithMessage($"A description has at most {MaxDescriptionLength} characters.");
        RuleFor(x => x.Tags).NotNull()
            .Must(tags => tags is null || tags.Count <= EtsyListingText.MaxTags)
            .WithMessage($"Etsy allows at most {EtsyListingText.MaxTags} tags.")
            .Must(tags => tags is null || tags.Select(tag => (tag ?? string.Empty).Trim().ToLowerInvariant()).Distinct().Count() == tags.Count)
            .WithMessage("A tag is there twice.");
        RuleForEach(x => x.Tags).Must(tag => !string.IsNullOrWhiteSpace(tag)).WithMessage("A tag is empty.")
            .Must(tag => (tag ?? string.Empty).Trim().Length <= EtsyListingText.MaxTagLength)
            .WithMessage($"Etsy allows at most {EtsyListingText.MaxTagLength} characters in a tag.");
        RuleFor(x => x.ExpectedVersion).GreaterThanOrEqualTo(0);
    }
}
