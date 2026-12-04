using APCS.Application.Features.Commerce;
using APCS.Application.Features.Commerce.Validators;
using FluentAssertions;

namespace APCS.Application.UnitTests.Features.Commerce.Validators;

[TestClass]
public sealed class SaveSellerResearchProfileValidatorTests
{
    private static readonly SaveSellerResearchProfileValidator Validator = new();

    private static SellerResearchProfileRequest Request(
        string? shopGoal = null,
        IReadOnlyCollection<string>? audiences = null,
        IReadOnlyCollection<string>? keywords = null,
        decimal? minimum = null,
        decimal? maximum = null) =>
        new(shopGoal, audiences ?? [], [], [], keywords ?? [], minimum, maximum);

    [TestMethod]
    public void Validate_WithShopGoalOnly_IsValid() =>
        Validator.Validate(Request(shopGoal: "Find gift niches")).IsValid.Should().BeTrue();

    [TestMethod]
    public void Validate_WithOneKeywordOnly_IsValid() =>
        Validator.Validate(Request(keywords: ["hoodie"])).IsValid.Should().BeTrue();

    [TestMethod]
    public void Validate_WithPriceOnly_IsValid() =>
        Validator.Validate(Request(minimum: 0)).IsValid.Should().BeTrue();

    [TestMethod]
    public void Validate_WithEqualMinimumAndMaximum_IsValid() =>
        Validator.Validate(Request(minimum: 25, maximum: 25)).IsValid.Should().BeTrue();

    [TestMethod]
    public void Validate_WithNothingFilledIn_FailsOnProfile() =>
        Validator.Validate(Request()).Errors.Should().ContainSingle(error => error.PropertyName == "Profile");

    [TestMethod]
    public void Validate_WithOnlyBlankTextAndBlankListItems_FailsOnProfile() =>
        Validator.Validate(Request(shopGoal: "   ", audiences: ["", "  "]))
            .Errors.Should().ContainSingle(error => error.PropertyName == "Profile");

    [TestMethod]
    public void Validate_WithNullLists_FailsOnProfile() =>
        Validator.Validate(new SellerResearchProfileRequest(null, null, null, null, null, null, null))
            .Errors.Should().ContainSingle(error => error.PropertyName == "Profile");

    [TestMethod]
    [DataRow(-1d, null, "MinimumPrice")]
    [DataRow(null, -1d, "MaximumPrice")]
    [DataRow(80d, 20d, "MaximumPrice")]
    public void Validate_WithInvalidPriceRange_FailsOnExpectedProperty(double? minimum, double? maximum, string propertyName)
    {
        var result = Validator.Validate(Request(
            shopGoal: "Find gift niches",
            minimum: minimum is null ? null : (decimal)minimum,
            maximum: maximum is null ? null : (decimal)maximum));

        result.Errors.Should().Contain(error => error.PropertyName == propertyName);
    }
}
