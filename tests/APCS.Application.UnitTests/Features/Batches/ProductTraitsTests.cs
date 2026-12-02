using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.Batches;
using APCS.Application.Features.BatchMockups.Common;
using FluentAssertions;

namespace APCS.Application.UnitTests.Features.Batches;

[TestClass]
public sealed class ProductTraitsTests
{
    [TestMethod]
    [DataRow("tshirt", PersonUse.Worn)]
    [DataRow("hoodie", PersonUse.Worn)]
    [DataRow(" Tote_Bag ", PersonUse.Carried)]
    [DataRow("mug", PersonUse.None)]
    [DataRow("poster", PersonUse.None)]
    [DataRow("phone_case", PersonUse.None)]
    [DataRow("T-Shirt", PersonUse.Worn, DisplayName = "A type of before the list is still a garment")]
    [DataRow(null, PersonUse.Worn)]
    public void PersonUseOf_SaysHowAPersonIsShownWithTheProduct(string? productType, PersonUse expected) =>
        ProductTraits.PersonUseOf(productType).Should().Be(expected);

    [TestMethod]
    public void EveryProductTypeOnSale_IsPlacedOnAPersonOrNot_OnPurpose()
    {
        string[] lines = [ProductLines.Apparel, ProductLines.Bags, ProductLines.Drinkware, ProductLines.WallArt, ProductLines.PhoneCases];

        lines.SelectMany(ProductLines.TypesOf).Where(ProductTraits.GoesOnAPerson).Should().BeEquivalentTo("tshirt", "hoodie", "tote_bag");
    }

    [TestMethod]
    public void WornGarmentOf_OnlyACarriedProductIsLookedForAsABag()
    {
        MockupRules.WornGarmentOf("tote_bag").Should().Be(WornGarment.Bag);
        MockupRules.WornGarmentOf("hoodie").Should().Be(WornGarment.UpperBody);
        MockupRules.WornGarmentOf(null).Should().Be(WornGarment.UpperBody);
    }

    [TestMethod]
    public void NotOnAPersonMessage_NamesTheProductAsTheSellerReadsIt() =>
        ProductTraits.NotOnAPersonMessage("phone_case").Should().Be("a phone case is not worn or carried by a person, so it gets no model photo.");
}
