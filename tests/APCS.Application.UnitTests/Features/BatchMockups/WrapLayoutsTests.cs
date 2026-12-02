using System.Text.Json.Nodes;
using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.BatchMockups.Common;
using APCS.Application.Features.BatchMockups.Dtos.Response;
using FluentAssertions;

namespace APCS.Application.UnitTests.Features.BatchMockups;

[TestClass]
public sealed class WrapLayoutsTests
{
    private static readonly Dictionary<string, MockupPrintBox> Parts = new()
    {
        ["left"] = new MockupPrintBox(0.03, 0, 0.31, 1),
        ["center"] = new MockupPrintBox(0.345, 0, 0.31, 1),
        ["right"] = new MockupPrintBox(0.655, 0, 0.31, 1),
    };

    private static WrapItemDto At(double centerX, double width = 0.2) => new(centerX - width / 2, 0.1, width, 0.8);

    [TestMethod]
    public void Default_IsBothSidesOfTheHandle_ElseAllThePlacesThereAre()
    {
        WrapLayouts.Default(Parts).Should().Equal(new WrapItemDto(0.03, 0, 0.31, 1), new WrapItemDto(0.655, 0, 0.31, 1));
        WrapLayouts.Default(new Dictionary<string, MockupPrintBox> { ["center"] = Parts["center"] }).Should().Equal(new WrapItemDto(0.345, 0, 0.31, 1));
    }

    [TestMethod]
    [DataRow("0.2,0.8", "left,right")]
    [DataRow("0.5", "center")]
    [DataRow("0.34,0.35,0.36", "left,center", DisplayName = "The place whose middle is nearest")]
    [DataRow("0.99", "right", DisplayName = "Past the last place")]
    public void PlacesOf_AreThosePhotosACopyIsInTheMiddleOf(string centers, string expected) =>
        WrapLayouts.PlacesOf(centers.Split(',').Select(center => At(double.Parse(center, System.Globalization.CultureInfo.InvariantCulture))).ToList(), Parts).Should().Equal(expected.Split(','));

    [TestMethod]
    public void PlacesOf_OfAPattern_AreAll_AndNoneWithoutPlaces()
    {
        WrapLayouts.PlacesOf([At(0.2) with { Pattern = new WrapPatternDto(WrapLayouts.Grid) }], Parts).Should().Equal("left", "center", "right");
        WrapLayouts.PlacesOf([At(0.2)], new Dictionary<string, MockupPrintBox>()).Should().BeEmpty();
    }

    [TestMethod]
    public void Problem_RefusesWhatIsNotOnThePrint()
    {
        WrapLayouts.Problem([At(0.5)]).Should().BeNull();
        // Turned, it fits the print although the box it was turned from does not.
        WrapLayouts.Problem([new WrapItemDto(0.4, -0.2, 0.2, 1, 90)]).Should().BeNull();
        WrapLayouts.Problem(null).Should().NotBeNull();
        WrapLayouts.Problem([]).Should().NotBeNull();
        WrapLayouts.Problem(Enumerable.Repeat(At(0.5), WrapLayouts.MaximumItems + 1).ToList()).Should().NotBeNull();
        WrapLayouts.Problem([At(1.2)]).Should().NotBeNull();
        WrapLayouts.Problem([At(0.5, 0.01)]).Should().NotBeNull();
        WrapLayouts.Problem([At(0.5) with { Rotation = 500 }]).Should().NotBeNull();
        WrapLayouts.Problem([At(double.NaN)]).Should().NotBeNull();
    }

    [TestMethod]
    [DataRow("grid", 0.0, 0.5, true)]
    [DataRow("brick_horizontal", 1.0, 0.0, true)]
    [DataRow("brick_vertical", 3.0, 3.0, true)]
    [DataRow("honeycomb", 0.0, 0.0, false)]
    [DataRow("grid", -0.1, 0.0, false)]
    [DataRow("grid", 0.0, 3.1, false)]
    public void Problem_ChecksThePattern(string kind, double spacingX, double spacingY, bool accepted) =>
        (WrapLayouts.Problem([At(0.5) with { Pattern = new WrapPatternDto(kind, spacingX, spacingY) }]) is null).Should().Be(accepted);

    [TestMethod]
    public void Read_ReturnsWhatWasWritten_AndNothingFromABrokenConfig()
    {
        var id = Guid.NewGuid();
        var root = new JsonObject();
        IReadOnlyList<WrapItemDto> items = [At(0.2) with { Rotation = 12, Pattern = new WrapPatternDto(WrapLayouts.BrickVertical, 0.1, 0.2) }, At(0.8)];
        WrapLayouts.Write(root, new Dictionary<Guid, IReadOnlyList<WrapItemDto>> { [id] = items });

        WrapLayouts.Read(root.ToJsonString())[id].Should().Equal(items);
        WrapLayouts.Write(root, new Dictionary<Guid, IReadOnlyList<WrapItemDto>>());
        root.ContainsKey(WrapLayouts.ConfigKey).Should().BeFalse();
        WrapLayouts.Read(null).Should().BeEmpty();
        WrapLayouts.Read("[").Should().BeEmpty();
        WrapLayouts.Read("[]").Should().BeEmpty();
        WrapLayouts.Read("""{"mockupTemplateWraps":{"x":[],"ID":"none"}}""".Replace("ID", id.ToString())).Should().BeEmpty();
        WrapLayouts.Read("""{"mockupTemplateWraps":{"ID":[{"x":"far"}]}}""".Replace("ID", id.ToString())).Should().BeEmpty();
    }

    [TestMethod]
    public void Of_ADesignsOwnArrangement_ComesBeforeTheJobs()
    {
        var (design, template) = (Guid.NewGuid(), Guid.NewGuid());
        var root = new JsonObject { ["other"] = 1 };
        WrapLayouts.Write(root, new Dictionary<Guid, IReadOnlyList<WrapItemDto>> { [template] = [At(0.5)] });
        var job = root.ToJsonString();

        var own = WrapLayouts.WithDesign(job, design, template, [At(0.2)]);
        WrapLayouts.Of(own, design, template).Should().Equal(At(0.2));
        WrapLayouts.Of(own, Guid.NewGuid(), template).Should().Equal(At(0.5));
        WrapLayouts.Of(own, design, Guid.NewGuid()).Should().BeNull();

        var back = WrapLayouts.WithDesign(own, design, template, null);
        WrapLayouts.Of(back, design, template).Should().Equal(At(0.5));
        JsonNode.Parse(back)!.AsObject().ContainsKey(WrapLayouts.DesignsConfigKey).Should().BeFalse();
        JsonNode.Parse(back)!["other"]!.GetValue<int>().Should().Be(1);
    }

    [TestMethod]
    public void CopiesOf_FitsTheDesignIntoItsBox_AndKeepsItsMiddle()
    {
        var copy = WrapLayouts.CopiesOf([new WrapItemDto(0.25, 0.1, 0.5, 0.8, 15)], 100, 200, 1000, 500).Should().ContainSingle().Subject;

        // A box of 500 x 400 holds the design 200 wide and 400 high.
        copy.Should().Be(new WrapCopy(500, 250, 200, 400, 15));
    }

    [TestMethod]
    [DataRow("grid", 100.0, 50.0, true)]
    [DataRow("grid", 150.0, 50.0, false)]
    [DataRow("brick_horizontal", 100.0, 50.0, true)]
    [DataRow("brick_horizontal", 150.0, 150.0, true)]
    [DataRow("brick_horizontal", 100.0, 150.0, false)]
    [DataRow("brick_vertical", 200.0, 100.0, true)]
    [DataRow("brick_vertical", 200.0, 50.0, false)]
    public void CopiesOf_APattern_RepeatsItOverThePrint(string kind, double x, double y, bool there)
    {
        // Copies of 100 x 100 around one in the middle of (100, 50), on a print of 400 x 200.
        var copies = WrapLayouts.CopiesOf([new WrapItemDto(0.125, 0, 0.25, 0.5, 0, new WrapPatternDto(kind))], 10, 10, 400, 200).ToList();

        copies.Any(copy => Math.Abs(copy.X - x) < 0.01 && Math.Abs(copy.Y - y) < 0.01).Should().Be(there);
        // Those that reach past an edge are there too.
        copies.Should().Contain(copy => copy.X <= 0).And.Contain(copy => copy.X >= 400).And.Contain(copy => copy.Y >= 200);
        copies.Should().OnlyContain(copy => copy.Width == 100 && copy.Height == 100);
    }

    [TestMethod]
    public void CopiesOf_APattern_LeavesTheGapsAskedFor()
    {
        var copies = WrapLayouts.CopiesOf([new WrapItemDto(0.125, 0, 0.25, 0.5, 0, new WrapPatternDto(WrapLayouts.Grid, 0.5, 1))], 10, 10, 400, 200).ToList();

        copies.Should().Contain(copy => copy.X == 250 && copy.Y == 50).And.Contain(copy => copy.X == 100 && copy.Y == 250);
        copies.Should().NotContain(copy => copy.X == 200);
    }

    [TestMethod]
    public void SheetOf_NamesAllItIsMadeOf()
    {
        var design = Guid.NewGuid();
        IReadOnlyList<WrapItemDto> items = [At(0.5) with { Pattern = new WrapPatternDto(WrapLayouts.Grid, 0.1) }];
        var sheet = WrapLayouts.SheetOf(design, items, 2.74);

        sheet.StorageKey.Should().StartWith($"design-images/{design:N}-wrap-");
        (sheet.WidthPx, sheet.HeightPx).Should().Be((2700, 985));
        WrapLayouts.SheetOf(design, [items[0] with { }], 2.74).StorageKey.Should().Be(sheet.StorageKey);
        new[]
        {
            WrapLayouts.SheetOf(design, items, 2.5), WrapLayouts.SheetOf(design, [items[0] with { X = 0.41 }], 2.74),
            WrapLayouts.SheetOf(design, [items[0] with { Pattern = new WrapPatternDto(WrapLayouts.BrickHorizontal, 0.1) }], 2.74),
            WrapLayouts.SheetOf(Guid.NewGuid(), items, 2.74),
        }.Select(other => other.StorageKey).Append(sheet.StorageKey).Should().OnlyHaveUniqueItems();
    }

    [TestMethod]
    public void AspectOf_IsTheWholePrints()
    {
        var curve = MockupRules.WithCurve("{}", new MockupCurve(632, 627, 746, 935, 88, 28, 56, 0.8543), new MockupPrintBox(0.344, 0, 0.312, 1));

        WrapLayouts.AspectOf(curve).Should().Be(2.74);
        WrapLayouts.AspectOf("{}").Should().BeNull();
    }
}
