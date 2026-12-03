using FluentValidation;

namespace APCS.Application.Features.Commerce.Validators;

/// <summary>
/// Validates a Seller's research profile before it is saved: a profile with nothing in it cannot rank
/// the radar, and a price range must be non-negative and run from low to high.
/// </summary>
public sealed class SaveSellerResearchProfileValidator : AbstractValidator<SellerResearchProfileRequest>
{
    public SaveSellerResearchProfileValidator()
    {
        RuleFor(x => x)
            .Must(HasAnyField)
            .OverridePropertyName("Profile")
            .WithMessage("Fill in at least one field of the profile.");

        RuleFor(x => x.MinimumPrice)
            .GreaterThanOrEqualTo(0).When(x => x.MinimumPrice is not null)
            .WithMessage("The minimum price cannot be negative.");

        RuleFor(x => x.MaximumPrice)
            .GreaterThanOrEqualTo(0).When(x => x.MaximumPrice is not null)
            .WithMessage("The maximum price cannot be negative.");

        RuleFor(x => x.MaximumPrice)
            .GreaterThanOrEqualTo(x => x.MinimumPrice!.Value)
            .When(x => x.MinimumPrice is not null && x.MaximumPrice is not null)
            .WithMessage("The maximum price must not be lower than the minimum price.");
    }

    // Matches what is stored: blank text and blank list items are dropped when the profile is saved.
    private static bool HasAnyField(SellerResearchProfileRequest request) =>
        !string.IsNullOrWhiteSpace(request.ShopGoal)
        || HasAny(request.TargetAudiences)
        || HasAny(request.PreferredCategories)
        || HasAny(request.ExcludedCategories)
        || HasAny(request.PreferredKeywords)
        || request.MinimumPrice is not null
        || request.MaximumPrice is not null;

    private static bool HasAny(IReadOnlyCollection<string>? values) =>
        values?.Any(value => !string.IsNullOrWhiteSpace(value)) == true;
}
