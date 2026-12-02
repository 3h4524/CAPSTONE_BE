using APCS.Application.Abstractions.Persistence;
using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.BatchMockups.Common;
using APCS.Application.Features.BatchMockups.Dtos.Response;
using APCS.Domain.Entities;
using FluentAssertions;
using MockQueryable.Moq;
using Moq;

namespace APCS.Application.UnitTests.Features.BatchMockups;

[TestClass]
public sealed class CurrentMockupsTests
{
    public TestContext TestContext { get; set; } = null!;

    private readonly Guid design = Guid.NewGuid();
    private readonly BatchJob job = new() { Id = Guid.NewGuid(), Name = "Job", Status = "completed", Config = "{}" };
    private readonly BatchJobProduct row;
    private readonly List<MockupTemplate> templates = [];
    private readonly MockupTemplate before;
    private readonly MockupTemplate now;

    public CurrentMockupsTests()
    {
        row = new BatchJobProduct { Id = Guid.NewGuid(), BatchJobId = job.Id };
        (before, now) = (Template(), Template());
        Select(now);
    }

    private MockupTemplate Template(string config = "{}")
    {
        var template = new MockupTemplate { Id = Guid.NewGuid(), Name = "T", ProductType = "mug", BaseImageUrl = "u", Kind = MockupRules.GarmentKind, PrintAreaConfig = config };
        templates.Add(template);
        return template;
    }

    private void Select(MockupTemplate template, string more = "") =>
        job.Config = "{\"mockupTemplateIds\":[\"" + template.Id + "\"]" + more + "}";

    private MockupImage Mockup(MockupTemplate? template, string? color = null) => new()
    {
        Id = Guid.NewGuid(), DesignImageId = design, BatchJobProductId = row.Id, MockupTemplateId = template?.Id, GarmentColor = color,
        SourceType = MockupSources.Generated, ContentHash = "hash", ApprovalStatus = "approved", CreatedAt = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
    };

    private CurrentMockups Create()
    {
        var (rows, jobs, all) = (new Mock<IRepository<BatchJobProduct>>(), new Mock<IRepository<BatchJob>>(), new Mock<IRepository<MockupTemplate>>());
        rows.Setup(x => x.Query()).Returns(() => new[] { row }.AsQueryable().BuildMock());
        jobs.Setup(x => x.Query()).Returns(() => new[] { job }.AsQueryable().BuildMock());
        all.Setup(x => x.Query()).Returns(() => templates.AsQueryable().BuildMock());
        return new CurrentMockups(rows.Object, jobs.Object, all.Object);
    }

    private Task<IReadOnlySet<Guid>> OutdatedAsync(params MockupImage[] rows) => Create().OutdatedAsync(rows, TestContext.CancellationToken);

    [TestMethod]
    public async Task OutdatedAsync_ATemplateTakenOut_LeavesItsMockups_AndThoseOfItsOtherSides()
    {
        var side = Template(MockupRules.WithViewLinks("{}", null, before.Id));
        var (old, oldSide, current) = (Mockup(before), Mockup(side), Mockup(now));

        (await OutdatedAsync(old, oldSide, current)).Should().BeEquivalentTo([old.Id, oldSide.Id]);
    }

    [TestMethod]
    public async Task OutdatedAsync_TheOtherSidesOfTheTemplateChosen_AreItsOwn() =>
        (await OutdatedAsync(Mockup(Template(MockupRules.WithViewLinks("{}", null, now.Id))))).Should().BeEmpty();

    [TestMethod]
    public async Task OutdatedAsync_WhatNoJobMakes_IsTheSellersToKeep()
    {
        var photo = Mockup(before);
        photo.SourceType = MockupSources.Uploaded;
        var byHand = Mockup(before);
        byHand.BatchJobProductId = null;
        var onModel = Template();
        onModel.Kind = MockupRules.ModelKind;
        var unknown = Mockup(before);
        unknown.BatchJobProductId = Guid.NewGuid();

        (await OutdatedAsync(photo, byHand, unknown, Mockup(onModel), Mockup(null))).Should().BeEmpty();
        (await OutdatedAsync()).Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("{}")]
    [DataRow("not json")]
    [DataRow("""{"mockupTemplateIds":"none"}""")]
    public async Task OutdatedAsync_AJobThatKeepsNoTemplates_TellsNothing(string config)
    {
        job.Config = config;

        (await OutdatedAsync(Mockup(before))).Should().BeEmpty();
    }

    [TestMethod]
    public async Task OutdatedAsync_AMockupMadeItsOwnWay_IsCurrentOnTheTemplateItWasMovedTo()
    {
        Select(now, ",\"mockupOverrides\":{\"" + MockupRules.SlotKey(design, now.Id, null) + "\":{\"mockupTemplateId\":\"" + before.Id + "\"}}");
        (await OutdatedAsync(Mockup(before))).Should().BeEmpty();

        // Another design's own way says nothing of this one.
        Select(now, ",\"mockupOverrides\":{\"" + MockupRules.SlotKey(Guid.NewGuid(), now.Id, null) + "\":{\"mockupTemplateId\":\"" + before.Id + "\"}}");
        (await OutdatedAsync(Mockup(before))).Should().HaveCount(1);
    }

    [TestMethod]
    public async Task OutdatedAsync_AMockupRemovedForItsDesign_IsLeft()
    {
        Select(now, ",\"mockupOverrides\":{\"" + MockupRules.SlotKey(design, now.Id, "#112233") + "\":{\"mockupTemplateId\":\"" + now.Id + "\",\"removed\":true}}");
        var (removed, kept) = (Mockup(now, "#112233"), Mockup(now, "#445566"));

        (await OutdatedAsync(removed, kept)).Should().Equal(removed.Id);
    }

    [TestMethod]
    public async Task OutdatedAsync_APlaceOfAMugNothingIsPrintedOn_IsLeft()
    {
        MockupTemplate Photo(string place, double x, Guid? main) => Template(MockupRules.WithViewLinks(
            WrapPlaces.With(MockupRules.WithCurve("{}", null, new MockupPrintBox(x, 0, 0.3, 1)), place), null, main));
        var center = Photo("center", 0.35, null);
        var (left, right) = (Photo("left", 0.05, center.Id), Photo("right", 0.65, center.Id));
        var root = new System.Text.Json.Nodes.JsonObject { ["mockupTemplateIds"] = new System.Text.Json.Nodes.JsonArray(center.Id.ToString()) };
        WrapLayouts.Write(root, new Dictionary<Guid, IReadOnlyList<WrapItemDto>> { [center.Id] = [new WrapItemDto(0.1, 0.1, 0.2, 0.8)] });
        job.Config = root.ToJsonString();
        var (onLeft, onCenter, onRight) = (Mockup(left), Mockup(center), Mockup(right));

        (await OutdatedAsync(onLeft, onCenter, onRight)).Should().BeEquivalentTo([onCenter.Id, onRight.Id]);
    }

    [TestMethod]
    public async Task CurrentAsync_KeepsTheEarlierSetup_UntilThePresentOneHasAMockup()
    {
        var current = Create();
        var (old, fresh) = (Mockup(before), Mockup(now));
        var ai = Mockup(null);
        ai.SourceType = MockupSources.AiGenerated;

        (await current.CurrentAsync([old, ai], TestContext.CancellationToken)).Should().Equal(old, ai);
        (await current.CurrentAsync([old, fresh, ai], TestContext.CancellationToken)).Should().Equal(fresh, ai);
        // What is sold is never of an earlier setup.
        (await current.SellableAsync([old, ai], TestContext.CancellationToken)).Should().Equal(ai);
    }

    [TestMethod]
    public async Task CurrentAsync_WithNobodyToTell_LeavesOutOnlyWhatWasMadeAgain()
    {
        ICurrentMockups? nobody = null;
        var (old, again, other) = (Mockup(now), Mockup(now), Mockup(before));
        again.CreatedAt = old.CreatedAt!.Value.AddMinutes(1);

        (await nobody.CurrentAsync([old, again, other], TestContext.CancellationToken)).Should().Equal(again, other);
        (await nobody.SellableAsync([old, again, other], TestContext.CancellationToken)).Should().Equal(again, other);
    }
}
