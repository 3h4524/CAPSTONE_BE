using APCS.Application.Features.BatchMockups.Common;
using APCS.Domain.Entities;
using FluentAssertions;

namespace APCS.Application.UnitTests.Features.BatchMockups;

[TestClass]
public sealed class WrapPlacesTests
{
    private const string Area = """{"x":100,"y":100,"width":400,"height":400,"unit":"px"}""";

    // A mug with a photo of each place: the center is the template, the sides are its other views.
    private static (MockupTemplate Center, MockupTemplate Left, MockupTemplate Right) Mug()
    {
        var (centerId, leftId, rightId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        MockupTemplate Photo(Guid id, string place, IReadOnlyDictionary<string, Guid>? views, Guid? main) => new()
        {
            Id = id, Name = place, ProductType = "mug", BaseImageUrl = "u",
            PrintAreaConfig = MockupRules.WithViewLinks(WrapPlaces.With(Area, place), views, main),
        };
        return (Photo(centerId, WrapPlaces.Center, new Dictionary<string, Guid> { ["left"] = leftId, ["right"] = rightId }, null),
            Photo(leftId, WrapPlaces.Left, null, centerId), Photo(rightId, WrapPlaces.Right, null, centerId));
    }

    private static Dictionary<Guid, IReadOnlyList<string>> Chosen(Guid id, params string[] places) => new() { [id] = places };

    [TestMethod]
    public void Of_ReadsThePlaceAPhotoShows()
    {
        WrapPlaces.Of(WrapPlaces.With(Area, "left")).Should().Be("left");
        WrapPlaces.Of(Area).Should().BeNull();
        WrapPlaces.Of("""{"place":"behind"}""").Should().BeNull();
        WrapPlaces.Of("""{"place":3}""").Should().BeNull();
        WrapPlaces.Of("not json").Should().BeNull();
        WrapPlaces.Of(WrapPlaces.With(WrapPlaces.With(Area, "left"), null)).Should().BeNull();
    }

    [TestMethod]
    [DataRow("left,center,right", null, "left,right", DisplayName = "Both sides of the handle, unless chosen")]
    [DataRow("center", null, "center")]
    [DataRow("left,center", null, "left,center")]
    [DataRow("left,center,right", "center", "center")]
    [DataRow("left,center,right", "right,left,center", "left,center,right", DisplayName = "In the order they are on the print")]
    [DataRow("left,center", "right", "left,center", DisplayName = "A place the template no longer has")]
    public void Printed_IsWhatWasChosenOfThePlacesThereAre(string available, string? chosen, string expected) =>
        WrapPlaces.Printed(available.Split(','), chosen?.Split(',')).Should().Equal(expected.Split(','));

    [TestMethod]
    public void PrintedOnly_LeavesOutThePlacesNotPrinted_AndKeepsEveryOtherTemplate()
    {
        var (center, left, right) = Mug();
        var tee = new MockupTemplate { Id = Guid.NewGuid(), Name = "Tee", ProductType = "tshirt", BaseImageUrl = "u", PrintAreaConfig = Area };
        MockupTemplate[] all = [center, left, right, tee];

        WrapPlaces.PrintedOnly(all, new Dictionary<Guid, IReadOnlyList<string>>()).Should().Equal(left, right, tee);
        WrapPlaces.PrintedOnly(all, Chosen(center.Id, "center")).Should().Equal(center, tee);
        WrapPlaces.PrintedOnly(all, Chosen(center.Id, "left", "center", "right")).Should().Equal(center, left, right, tee);
    }

    [TestMethod]
    public void Leads_IsThePhotoWithTheHandleOnTheRight_ElseTheLeft_OfThosePrinted()
    {
        var (center, left, right) = Mug();
        MockupTemplate[] all = [center, left, right];

        WrapPlaces.Leads(all, new Dictionary<Guid, IReadOnlyList<string>>()).Should().Equal(right.Id);
        WrapPlaces.Leads(all, Chosen(center.Id, "left", "center")).Should().Equal(left.Id);
        WrapPlaces.Leads(all, Chosen(center.Id, "center")).Should().Equal(center.Id);
    }

    [TestMethod]
    public void MainOf_AndViewOf_KeepTheCenterAsTheTemplate()
    {
        WrapPlaces.MainOf(["right", "center", "left"]).Should().Be("center");
        WrapPlaces.MainOf(["right", "left"]).Should().Be("left");
        WrapPlaces.ViewOf("left").Should().Be(MockupRules.ViewLeft);
        WrapPlaces.ViewOf("right").Should().Be(MockupRules.ViewRight);
    }
}
