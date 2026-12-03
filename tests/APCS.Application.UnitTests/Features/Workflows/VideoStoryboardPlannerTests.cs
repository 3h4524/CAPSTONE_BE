using APCS.Application.Features.Workflows;
using APCS.Application.Features.BatchMockups.Common;
using APCS.Domain.Entities;
using FluentAssertions;

namespace APCS.Application.UnitTests.Features.Workflows;

[TestClass]
public sealed class VideoStoryboardPlannerTests
{
    private readonly VideoStoryboardPlanner _planner = new();

    [TestMethod]
    [DataRow("tshirt")]
    [DataRow("hoodie")]
    [DataRow("mug")]
    [DataRow("poster")]
    [DataRow("tote_bag")]
    [DataRow("phone_case")]
    public void Plan_SixProductProfiles_ProducesSmoothConstantScaleStandardScenes(string productType)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct(productType);
        var asset = fixture.AddAsset(product);
        var result = _planner.Plan(product, [asset], new(TextOverlay: "Original artwork"));

        result.IsSuccess.Should().BeTrue();
        result.Value.Scenes.Should().HaveCount(2);
        // No transition is chosen, and the default is none, so the scenes fill the video without overlapping.
        result.Value.Scenes.Sum(x => x.DurationFrames).Should().Be(360);
        result.Value.OutputDurationFrames.Should().Be(360);
        result.Value.Scenes.Select(x => x.Transition).Should().Equal("none", "none");
        result.Value.Scenes.Select(x => x.SceneOrder).Should().Equal(0, 1);
        foreach (var scene in result.Value.Scenes)
        {
            scene.GenerationStrategy.Should().Be("standard");
            scene.SourceRevision.Should().Be(3);
            scene.SourceHash.Should().Be(asset.ContentHash);
            // The fixture's mock-up is 9:16 like the default output, so it fills the frame uncropped.
            scene.Crop.Should().Be(new Region(0, 0, 1, 1));
            scene.EndCrop.Should().Be(scene.Crop);
            scene.Text.Should().Be("Original artwork");
            scene.Warnings.Should().BeEmpty();
        }
        result.Value.Scenes[0].StartScale.Should().Be(1);
        result.Value.Scenes[0].EndScale.Should().Be(1.1);
        result.Value.Scenes[1].StartScale.Should().Be(1);
        result.Value.Scenes[1].EndScale.Should().Be(1.1);
    }

    [TestMethod]
    [DataRow(5)]
    [DataRow(13)]
    [DataRow(15)]
    public void Plan_FourScenes_DistributesAllFramesWithoutChangingDuration(int duration)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var assets = new[] { fixture.AddAsset(product, "Lifestyle"), fixture.AddAsset(product, "ArtworkDetail"), fixture.AddAsset(product, "Hero"), fixture.AddAsset(product, "AlternativeAngle") };
        var result = _planner.Plan(product, assets, new(Template: "product_showcase", DurationSeconds: duration));
        result.Value.Scenes.Select(x => x.Role).Should().Equal("Hero", "AlternativeAngle", "Lifestyle", "ArtworkDetail");
        // The default transition is none: no overlap to add (Plan_StandardScenes_UsesSelectedTransitionAtEveryBoundary covers it).
        result.Value.Scenes.Sum(x => x.DurationFrames).Should().Be(duration * 30);
        result.Value.OutputDurationFrames.Should().Be(duration * 30);
        result.Value.TransitionOverlapFrames.Should().Be(0);
        result.Value.Scenes.Max(x => x.DurationFrames).Should().BeLessThanOrEqualTo(result.Value.Scenes.Min(x => x.DurationFrames) + 1);
    }

    [TestMethod]
    [DataRow("none", 0)]
    [DataRow("fade", 12)]
    [DataRow("swipe", 12)]
    [DataRow("zoom", 12)]
    [DataRow("flash", 12)]
    [DataRow("whip_pan", 12)]
    [DataRow("blur", 12)]
    [DataRow("cut", 0)]
    public void Plan_StandardScenes_UsesSelectedTransitionAtEveryBoundary(string transition, int overlap)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var assets = new[] { fixture.AddAsset(product), fixture.AddAsset(product, "AlternativeAngle"),
            fixture.AddAsset(product, "Lifestyle"), fixture.AddAsset(product, "ArtworkDetail") };

        var result = _planner.Plan(product, assets, new(Template: "product_showcase", DurationSeconds: 12,
            StandardOptions: new(Transition: transition)));

        result.IsSuccess.Should().BeTrue();
        var normalized = transition == "cut" ? "none" : transition;
        result.Value.Scenes.Select(x => x.Transition).Should().Equal("none", normalized, normalized, normalized);
        result.Value.TransitionOverlapFrames.Should().Be(overlap);
        result.Value.OutputDurationFrames.Should().Be(360);
        result.Value.Scenes.Sum(x => x.DurationFrames).Should().Be(360);
    }

    [TestMethod]
    [DataRow(null, true)]
    [DataRow("pop", true)]
    [DataRow("typewriter", true)]
    [DataRow("glitch", true)]
    [DataRow("explode", false)]
    public void Plan_TextOverlay_AcceptsTheCompositionsAnimationsOnly(string? animation, bool accepted)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var asset = fixture.AddAsset(product);
        var overlay = new VideoOverlay("title", "headline", "New drop", 0, 60, .5, .2, "center", "bold", .06, "#FFFFFF", "#FF3D7F", animation);

        var result = _planner.Plan(product, [asset], new(VideoEdit: new VideoEditConfig(Overlays: [overlay])));

        result.IsSuccess.Should().Be(accepted);
        if (accepted) result.Value.VideoEdit!.Overlays![0].Animation.Should().Be(animation);
    }

    [TestMethod]
    public void VideoOverlay_WithoutAnimation_SerializesAsBefore()
    {
        var overlay = new VideoOverlay("title", "headline", "New drop", 0, 60, .5, .2, "center", "bold", .06, "#FFFFFF", "#111827");

        System.Text.Json.JsonSerializer.Serialize(overlay).Should().NotContain("Animation");
    }

    [TestMethod]
    public void Plan_StandardAutoTemplate_UsesNeutralInternalTemplate()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var hero = fixture.AddAsset(product);
        var detail = fixture.AddAsset(product, "ArtworkDetail");
        _planner.Plan(product, [hero, detail], new()).Value.Template.Should().Be("product_showcase");
        hero.VariantKey = "red";
        detail.VariantKey = "blue";
        _planner.Plan(product, [hero, detail], new()).Value.Template.Should().Be("product_showcase");
        _planner.Plan(product, [hero], new()).Value.Template.Should().Be("product_showcase");
    }

    [TestMethod]
    public void Plan_StandardSceneTimeline_UsesTheSelectedImagesAndCameraMovements()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var first = fixture.AddAsset(product);
        var second = fixture.AddAsset(product, "AlternativeAngle");
        var config = new GenerateVideoConfig(Mode: "standard", DurationSeconds: 5,
            AiScenes:
            [
                new(MockupId: second.Id, DurationSeconds: 3, Mode: "standard", StandardMotionPreset: "pan_left"),
                new(MockupId: first.Id, DurationSeconds: 2, Mode: "standard", StandardMotionPreset: "zoom_out")
            ]);

        var result = _planner.Plan(product, [first, second], config);

        result.IsSuccess.Should().BeTrue();
        result.Value.Mode.Should().Be("standard");
        result.Value.Scenes.Select(scene => scene.MockupId).Should().Equal(second.Id, first.Id);
        result.Value.Scenes.Select(scene => scene.Motion).Should().Equal("pan_left", "zoom_out");
        result.Value.Scenes.Select(scene => scene.DurationFrames).Should().Equal(90, 60);
    }

    [TestMethod]
    public void Plan_RotatingShowcasePack_TurnsEverySceneAlternatingTheDirection()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var asset = fixture.AddAsset(product);
        // The scenes of the "standard_rotate_showcase" video pack (migrations/*_standard_rotate_showcase_video_pack.sql).
        AiVideoSceneOptions Scene(int seconds, string motion, bool first) =>
            new(MockupId: asset.Id, DurationSeconds: seconds, Mode: "standard", StandardMotionPreset: motion,
                TransitionIn: first ? "cut" : "fade", TransitionDurationFrames: first ? 0 : 10);
        var config = new GenerateVideoConfig(Mode: "standard", Template: "standard_rotate_showcase", TemplateVersion: 1, DurationSeconds: 14,
            AiScenes: [Scene(4, "rotate_zoom_cw", true), Scene(3, "rotate_ccw", false), Scene(3, "rotate_cw", false), Scene(4, "rotate_zoom_ccw", false)]);

        var result = _planner.Plan(product, [asset], config);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        result.Value.Mode.Should().Be("standard");
        result.Value.Scenes.Select(scene => scene.Motion).Should().Equal("rotate_zoom_cw", "rotate_ccw", "rotate_cw", "rotate_zoom_ccw");
        result.Value.Scenes.Select(scene => Math.Sign(scene.EndRotation - scene.StartRotation)).Should().Equal(1, -1, 1, -1);
        result.Value.Scenes.Select(scene => scene.EndScale > scene.StartScale).Should().Equal(true, false, false, true);
    }

    [TestMethod]
    public void Plan_VersionTwoSingleUnmarkedAsset_PreservesTheSelectedCameraMotion()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var asset = fixture.AddAsset(product);
        asset.Regions = "{}";

        var result = _planner.Plan(product, [asset], new(TemplateVersion: 2));

        result.Value.TemplateVersion.Should().Be(2);
        result.Value.Scenes.Should().HaveCount(2).And.OnlyContain(scene =>
            scene.MockupId == asset.Id &&
            scene.Crop == new Region(0, 0, 1, 1) && scene.EndCrop == new Region(0, 0, 1, 1));
        result.Value.Scenes.Select(scene => scene.Motion).Should().Equal("zoom", "static");
        result.Value.Scenes.Select(scene => scene.EndScale).Should().Equal(1.1, 1);
    }

    [TestMethod]
    public void Plan_VersionTwoStandard_DoesNotPrioritizeDetailImages()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var hero = fixture.AddAsset(product);
        var markedDetail = fixture.AddAsset(product);
        markedDetail.Regions = WorkflowJson.Write(new MockupRegions(Detail: new(.25, .25, .5, .5)));

        var result = _planner.Plan(product, [hero, markedDetail], new(TemplateVersion: 2));

        result.Value.Template.Should().Be("product_showcase");
        result.Value.Scenes.Select(scene => scene.MockupId).Should().Contain(hero.Id).And.Contain(markedDetail.Id);
    }

    [TestMethod]
    public void Plan_VersionTwoStandard_IgnoresLegacyVariantTemplate()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var redHero = fixture.AddAsset(product); redHero.VariantKey = "red";
        var redAngle = fixture.AddAsset(product, "AlternativeAngle"); redAngle.VariantKey = "red";
        var blue = fixture.AddAsset(product, "Variant"); blue.VariantKey = "blue";

        var result = _planner.Plan(product, [redAngle, blue, redHero], new(Template: "variant_showcase", TemplateVersion: 2));

        result.IsSuccess.Should().BeTrue();
        result.Value.Template.Should().Be("product_showcase");
    }

    [TestMethod]
    public void Plan_VersionTwoStandard_IgnoresLegacyTemplateRequirements()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var asset = fixture.AddAsset(product);

        _planner.Plan(product, [asset], new(Template: "design_detail", TemplateVersion: 2)).IsSuccess.Should().BeTrue();
        _planner.Plan(product, [asset], new(Template: "variant_showcase", TemplateVersion: 2)).IsSuccess.Should().BeTrue();
    }

    [TestMethod]
    public void CreateScene_VersionTwoUnsafePan_FallsBackWithoutClippingProtectedProduct()
    {
        var asset = WorkflowTestData.Asset(Guid.NewGuid());
        asset.Regions = WorkflowJson.Write(new MockupRegions(Product: new(.02, .2, .96, .6)));

        var scene = _planner.CreateScene(asset, "tshirt", new(StandardOptions: new("pan_left"), TemplateVersion: 2), 0, 180);

        scene.Motion.Should().Be("contain_gentle");
        scene.EndCrop.Should().Be(scene.Crop);
        scene.Warnings.Should().Contain("Motion reduced to preserve product/artwork bounds.");
    }

    [TestMethod]
    public void Plan_ManualSelectionAndOrder_ExcludesOtherAssetsAndHonorsExactOrder()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var hero = fixture.AddAsset(product);
        var angle = fixture.AddAsset(product, "AlternativeAngle");
        var omitted = fixture.AddAsset(product, "Lifestyle");
        var result = _planner.Plan(product, [hero, angle, omitted], new(AssetSelection: "manual", SelectedMockupIds: [hero.Id, angle.Id], SceneOrder: [angle.Id, hero.Id]));
        result.Value.Scenes.Select(x => x.MockupId).Should().Equal(angle.Id, hero.Id);
        result.Value.Scenes.Should().NotContain(x => x.MockupId == omitted.Id);
    }

    [TestMethod]
    public void Plan_StandardSceneCustomFraming_UsesConfiguredEndpointsForEachApprovedSource()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var hero = fixture.AddAsset(product);
        var detail = fixture.AddAsset(product, "ArtworkDetail");
        var heroStart = new Region(.1, .1, .8, .8);
        var heroEnd = new Region(.15, .15, .7, .7);
        var detailStart = new Region(.12, .1, .76, .8);
        var detailEnd = new Region(.2, .15, .6, .7);
        var config = new GenerateVideoConfig(Template: "product_showcase", TemplateVersion: 2,
            AssetSelection: "manual", SelectedMockupIds: [hero.Id, detail.Id], SceneOrder: [detail.Id, hero.Id],
            StandardScenes: [new(detail.Id, detailStart, detailEnd), new(hero.Id, heroStart, heroEnd)]);

        var result = _planner.Plan(product, [hero, detail], config);

        result.IsSuccess.Should().BeTrue();
        result.Value.Scenes.Should().HaveCount(2);
        result.Value.Scenes.Select(scene => scene.MockupId).Should().Equal(detail.Id, hero.Id);
        result.Value.Scenes[0].Crop.Should().Be(detailStart);
        result.Value.Scenes[0].EndCrop.Should().Be(detailEnd);
        result.Value.Scenes[1].Crop.Should().Be(heroStart);
        result.Value.Scenes[1].EndCrop.Should().Be(heroEnd);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Plan_StandardSceneCustomFraming_PreservesExplicitEndpoints(bool clipsAtStart)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var hero = fixture.AddAsset(product);
        var fullImage = new Region(0, 0, 1, 1);
        var clippedProduct = new Region(.1, .1, .3, .3);
        var config = new GenerateVideoConfig(TemplateVersion: 2,
            StandardScenes: [new(hero.Id,
                clipsAtStart ? clippedProduct : fullImage,
                clipsAtStart ? fullImage : clippedProduct)]);

        var result = _planner.Plan(product, [hero], config);

        result.IsSuccess.Should().BeTrue();
        var expectedStart = clipsAtStart ? clippedProduct : fullImage;
        var expectedEnd = clipsAtStart ? fullImage : clippedProduct;
        result.Value.Scenes[0].Crop.Should().Be(expectedStart);
        result.Value.Scenes[0].EndCrop.Should().Be(expectedEnd);
    }

    [TestMethod]
    public void Plan_StandardMode_IgnoresLegacyVariantShowcaseTemplate()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var red = fixture.AddAsset(product); red.VariantKey = "red";
        var blue = fixture.AddAsset(product, "Variant"); blue.VariantKey = "blue";

        var result = _planner.Plan(product, [red, blue], new(Template: "variant_showcase", TemplateVersion: 2));

        result.IsSuccess.Should().BeTrue();
        result.Value.Template.Should().Be("product_showcase");
    }

    [TestMethod]
    public void Plan_ApprovedGeneratedVideoScene_IsEligibleOnlyAtCurrentApprovedRevision()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var frame = fixture.AddAsset(product, "VideoScene");
        frame.SourceType = MockupSources.AiGenerated;
        frame.ApprovalStatus = "pending";
        frame.ApprovedRevision = null;
        var config = new GenerateVideoConfig(AssetSelection: "manual", SelectedMockupIds: [frame.Id], SceneOrder: [frame.Id]);

        var pending = _planner.Plan(product, [frame], config);
        pending.IsSuccess.Should().BeFalse();
        pending.Error.Code.Should().Be("WaitingForInput");

        frame.ApprovalStatus = "approved";
        frame.ApprovedRevision = frame.MetadataRevision;
        var approved = _planner.Plan(product, [frame], config);

        approved.IsSuccess.Should().BeTrue();
        approved.Value.Scenes.Should().HaveCount(2).And.OnlyContain(scene => scene.MockupId == frame.Id);
    }

    [TestMethod]
    public void Plan_UnapprovedDeletedStaleAndForeignAssets_WaitsForValidInput()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var unapproved = fixture.AddAsset(product); unapproved.ApprovalStatus = "pending";
        var deleted = fixture.AddAsset(product); deleted.DeletedAt = WorkflowTestData.Now.UtcDateTime;
        var stale = fixture.AddAsset(product); stale.MetadataRevision++;
        var foreign = WorkflowTestData.Asset(Guid.NewGuid());
        var result = _planner.Plan(product, [unapproved, deleted, stale, foreign], new());
        result.Error.Code.Should().Be("WaitingForInput");
    }

    [TestMethod]
    public void Plan_DifferentArtworkGroups_RejectsMixedDesignVideo()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var hero = fixture.AddAsset(product);
        var other = fixture.AddAsset(product); other.ArtworkGroupKey = "other";
        _planner.Plan(product, [hero, other], new()).Error.Message.Should().Contain("share an artwork group");
    }

    [TestMethod]
    public void Plan_UnavailableSceneOrder_RejectsWithoutSubstitutingAsset()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var asset = fixture.AddAsset(product);
        _planner.Plan(product, [asset], new(SceneOrder: [Guid.NewGuid()])).Error.Message.Should().Contain("unavailable mockup");
    }

    [TestMethod]
    public void Plan_Fingerprint_IsDeterministicAndChangesWithRevisionOrConfiguration()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var asset = fixture.AddAsset(product);
        var initial = _planner.Plan(product, [asset], new()).Value.Fingerprint;
        _planner.Plan(product, [asset], new()).Value.Fingerprint.Should().Be(initial);
        _planner.Plan(product, [asset], new(TextOverlay: "Changed")).Value.Fingerprint.Should().NotBe(initial);
        asset.MetadataRevision++; asset.ApprovedRevision++;
        _planner.Plan(product, [asset], new()).Value.Fingerprint.Should().NotBe(initial);
    }

    [TestMethod]
    public void CreateScene_ProtectedProductOutsideVerticalCrop_UsesStaticContainWithWarning()
    {
        var asset = WorkflowTestData.Asset(Guid.NewGuid());
        asset.MockupWidthPx = 2160; asset.MockupHeightPx = 2160;
        asset.Regions = WorkflowJson.Write(new MockupRegions(Product: new(0, .2, 1, .6)));
        var scene = _planner.CreateScene(asset, "tshirt", new(), 0, 180);
        scene.Motion.Should().Be("static");
        scene.Crop.Should().Be(new Region(0, 0, 1, 1));
        scene.EndCrop.Should().Be(scene.Crop);
        scene.Warnings.Should().Contain(x => x.Contains("clip the protected region"));
    }

    [TestMethod]
    public void CreateScene_MissingRegionsAndLowResolution_PreservesSelectedMotionAndReportsResolutionWarning()
    {
        var asset = WorkflowTestData.Asset(Guid.NewGuid());
        asset.MockupWidthPx = 500; asset.MockupHeightPx = 900; asset.Regions = "{}";
        var scene = _planner.CreateScene(asset, "mug", new(), 0, 180);
        scene.Motion.Should().Be("zoom");
        scene.EndCrop.Should().Be(scene.Crop);
        scene.EndScale.Should().Be(1.1);
        scene.Warnings.Should().Contain(x => x.Contains("Low-resolution"));
    }

    [TestMethod]
    public void CreateScene_ZoomUsesConstantScaleWhenTheBaseFrameContainsTheProtectedRegion()
    {
        var asset = WorkflowTestData.Asset(Guid.NewGuid());
        asset.Regions = WorkflowJson.Write(new MockupRegions(Product: new(0, 0, 1, 1)));
        var scene = _planner.CreateScene(asset, "poster", new(), 0, 180);
        scene.Motion.Should().Be("zoom");
        scene.EndCrop.Should().Be(scene.Crop);
        scene.StartScale.Should().Be(1);
        scene.EndScale.Should().Be(1.1);
        scene.Warnings.Should().BeEmpty();
    }

    [TestMethod]
    public void CreateScene_StaticPreset_LeavesCameraPathUnchanged()
    {
        var asset = WorkflowTestData.Asset(Guid.NewGuid());
        asset.MockupWidthPx = 2160; asset.MockupHeightPx = 2160;
        asset.Regions = WorkflowJson.Write(new MockupRegions(Product: new(.4, .2, .2, .6)));
        var scene = _planner.CreateScene(asset, "poster", new(StandardOptions: new("static")), 0, 180);
        scene.Motion.Should().Be("static");
        scene.EndCrop.Should().Be(scene.Crop);
    }

    [TestMethod]
    [DataRow("zoom", true)]
    [DataRow("zoom_out", false)]
    public void CreateScene_ZoomPresets_ChangeScaleInRequestedDirection(string preset, bool zoomIn)
    {
        var asset = WorkflowTestData.Asset(Guid.NewGuid());
        var scene = _planner.CreateScene(asset, "tshirt", new(StandardOptions: new(preset)), 0, 180);

        scene.Motion.Should().Be(preset);
        scene.Crop.Should().Be(new Region(0, 0, 1, 1));
        scene.EndCrop.Should().Be(scene.Crop);
        scene.StartScale.Should().Be(zoomIn ? 1 : 1.1);
        scene.EndScale.Should().Be(zoomIn ? 1.1 : 1);
        scene.Warnings.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("pan", 1, 0)]
    [DataRow("pan_left", -1, 0)]
    [DataRow("pan_up", 0, -1)]
    [DataRow("pan_down", 0, 1)]
    [DataRow("diagonal_up_right", 1, -1)]
    [DataRow("diagonal_up_left", -1, -1)]
    [DataRow("diagonal_down_right", 1, 1)]
    [DataRow("diagonal_down_left", -1, 1)]
    public void CreateScene_PanPresets_MoveCameraInRequestedDirection(string preset, int horizontal, int vertical)
    {
        var asset = WorkflowTestData.Asset(Guid.NewGuid());
        var scene = _planner.CreateScene(asset, "tshirt", new(StandardOptions: new(preset)), 0, 180);

        scene.Motion.Should().Be(preset);
        scene.Crop.Width.Should().BeApproximately(1d / 1.2d, 1e-9);
        scene.EndCrop.Width.Should().BeApproximately(1d / 1.2d, 1e-9);
        Math.Sign(scene.EndCrop.X - scene.Crop.X).Should().Be(horizontal);
        Math.Sign(scene.EndCrop.Y - scene.Crop.Y).Should().Be(vertical);
        scene.Warnings.Should().BeEmpty();
    }

    [TestMethod]
    public void CreateScene_PanWouldClipProtectedProduct_UsesStaticContain()
    {
        var asset = WorkflowTestData.Asset(Guid.NewGuid());
        asset.Regions = WorkflowJson.Write(new MockupRegions(Product: new(.02, .2, .96, .6)));

        var scene = _planner.CreateScene(asset, "tshirt", new(StandardOptions: new("pan_left")), 0, 180);

        scene.Motion.Should().Be("static");
        scene.Crop.Should().Be(new Region(0, 0, 1, 1));
        scene.EndCrop.Should().Be(scene.Crop);
        scene.Warnings.Should().Contain("Motion reduced to preserve product/artwork bounds.");
    }

    [TestMethod]
    public void Plan_VariedMotion_UsesDifferentPresetsAcrossFourScenes()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var assets = new[] { fixture.AddAsset(product, "Hero"), fixture.AddAsset(product, "AlternativeAngle"),
            fixture.AddAsset(product, "Lifestyle"), fixture.AddAsset(product, "ArtworkDetail") };

        var result = _planner.Plan(product, assets, new(StandardOptions: new("varied"), SceneOrder: assets.Select(x => x.Id).ToArray()));

        result.IsSuccess.Should().BeTrue();
        result.Value.Scenes.Select(x => x.Motion).Should().Equal("zoom", "pan_left", "diagonal_up_right", "zoom_out");
        result.Value.Scenes.Should().OnlyContain(x =>
            (x.Crop != x.EndCrop || x.StartScale != x.EndScale) && x.Warnings.Count == 0);
    }

    [TestMethod]
    public void Plan_PerSceneMotion_OverridesOnlySelectedPositions()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var assets = new[] { fixture.AddAsset(product, "Hero"), fixture.AddAsset(product, "AlternativeAngle"),
            fixture.AddAsset(product, "Lifestyle") };

        var result = _planner.Plan(product, assets, new(StandardOptions: new("varied"), SceneOrder: assets.Select(x => x.Id).ToArray(),
            SceneMotionPresets: ["pan_down", null, "zoom_out"]));

        result.Value.Scenes.Select(x => x.Motion).Should().Equal("pan_down", "pan_left", "zoom_out");
        result.Value.Scenes.Select(x => x.MockupId).Should().Equal(assets.Select(x => x.Id));
    }

    [TestMethod]
    public void Plan_SingleAiShot_ReplacesOnlyChosenSceneAndPreservesTotalFrames()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var hero = fixture.AddAsset(product);
        var angle = fixture.AddAsset(product, "AlternativeAngle");
        var lifestyle = fixture.AddAsset(product, "Lifestyle");
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 13,
            SceneOrder: [hero.Id, angle.Id, lifestyle.Id], TextOverlay: "Keep standard text",
            AiShotOptions: new(SceneIndex: 1, MockupId: angle.Id), StandardOptions: new(Transition: "fade"));

        var result = _planner.Plan(product, [hero, angle, lifestyle], config);

        result.IsSuccess.Should().BeTrue();
        var board = result.Value;
        board.Mode.Should().Be("ai_shot");
        board.Scenes.Select(x => x.GenerationStrategy).Should().Equal("standard", "ai_shot", "standard");
        board.Scenes.Select(x => x.DurationFrames).Should().Equal(105, 180, 105);
        board.OutputDurationFrames.Should().Be(390);
        board.TransitionOverlapFrames.Should().Be(12);
        board.Scenes.Select(x => x.Transition).Should().Equal("none", "fade", "fade");
        board.Scenes[1].MockupId.Should().Be(angle.Id);
        board.Scenes[1].Text.Should().Be("Keep standard text");
        board.Scenes[0].Text.Should().Be("Keep standard text");
        board.AiShots.Should().ContainSingle().Which.Should().Match<AiShotPlan>(x =>
            x.SceneOrder == 1 && x.MockupId == angle.Id && x.DurationSeconds == 6 &&
            x.Model == AiVideoModel.ModelName && x.ProviderKey == AiVideoModel.ProviderKey &&
            x.Resolution == AiVideoModel.Resolution && x.PricePerSecondUsd == AiVideoModel.PricePerSecondUsd);
    }

    [TestMethod]
    [DataRow(8, 1, "fade", 0, 240)]
    [DataRow(15, 2, "fade", 12, 480)]
    [DataRow(15, 2, "none", 0, 480)]
    [DataRow(15, 2, "cut", 0, 480)]
    public void Plan_FullAiVideo_UsesSelectedTransitionAndActualOutputFrames(int duration, int clipCount, string transition, int overlap, int outputFrames)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var hero = fixture.AddAsset(product);
        var angle = fixture.AddAsset(product, "AlternativeAngle");
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: duration, StandardOptions: new(Transition: transition),
            AiShotOptions: new(Coverage: "full_video", FullSceneMockupIds: [hero.Id, angle.Id]));

        var result = _planner.Plan(product, [hero, angle], config);

        result.IsSuccess.Should().BeTrue();
        result.Value.Mode.Should().Be("ai_shot");
        result.Value.Scenes.Should().HaveCount(clipCount).And.OnlyContain(x =>
            x.GenerationStrategy == "ai_shot" && x.DurationFrames == 240 && x.Motion == "static");
        result.Value.AiShots.Should().HaveCount(clipCount).And.OnlyContain(x => x.DurationSeconds == 8);
        result.Value.TransitionOverlapFrames.Should().Be(overlap);
        result.Value.OutputDurationFrames.Should().Be(outputFrames);
        result.Value.Scenes.Sum(x => x.DurationFrames).Should().Be(outputFrames);
        if (clipCount == 1) result.Value.Scenes.Select(x => x.Transition).Should().Equal("none");
        else result.Value.Scenes.Select(x => x.Transition).Should().Equal("none", transition == "cut" ? "none" : transition);
        if (clipCount == 2) result.Value.Scenes.Select(x => x.MockupId).Should().Equal(hero.Id, angle.Id);
    }

    [TestMethod]
    [DataRow("none", 0)]
    [DataRow("fade", 12)]
    [DataRow("swipe", 12)]
    [DataRow("zoom", 12)]
    [DataRow("flash", 12)]
    [DataRow("whip_pan", 12)]
    [DataRow("blur", 12)]
    [DataRow("cut", 0)]
    public void Plan_MultipleAiScenes_UsesSelectedTransitionAtEveryBoundary(string transition, int overlap)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product);
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 12,
            AiScenes: [new(MockupId: source.Id, DurationSeconds: 4), new(MockupId: source.Id, DurationSeconds: 4),
                new(MockupId: source.Id, DurationSeconds: 4)], StandardOptions: new(Transition: transition));

        var result = _planner.Plan(product, [source], config);

        result.IsSuccess.Should().BeTrue();
        var normalized = transition == "cut" ? "none" : transition;
        result.Value.Scenes.Select(x => x.Transition).Should().Equal("none", normalized, normalized);
        result.Value.TransitionOverlapFrames.Should().Be(overlap);
        result.Value.OutputDurationFrames.Should().Be(360);
        result.Value.Scenes.Sum(x => x.DurationFrames).Should().Be(result.Value.OutputDurationFrames);
    }

    [TestMethod]
    public void Plan_ChangingTransition_ReusesAiClipsAndChangesStoryboardFingerprint()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product);
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 8,
            AiScenes: [new(MockupId: source.Id, DurationSeconds: 4), new(MockupId: source.Id, DurationSeconds: 4)],
            StandardOptions: new(Transition: "fade"));

        var withFade = _planner.Plan(product, [source], config).Value;
        var withNone = _planner.Plan(product, [source], config with { StandardOptions = config.StandardOptions! with { Transition = "none" } }).Value;

        withFade.Fingerprint.Should().NotBe(withNone.Fingerprint);
        withFade.AiShots!.Select(shot => shot.Fingerprint).Should().Equal(withNone.AiShots!.Select(shot => shot.Fingerprint));
        withFade.OutputDurationFrames.Should().Be(240);
        withNone.OutputDurationFrames.Should().Be(240);
    }

    [TestMethod]
    public void Plan_AiShotSourceRevisionOrPromptChange_ChangesClipAndStoryboardFingerprints()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var asset = fixture.AddAsset(product);
        var config = new GenerateVideoConfig(Mode: "ai_shot", AiShotOptions: new(MockupId: asset.Id));
        var original = _planner.Plan(product, [asset], config).Value;
        var prompted = _planner.Plan(product, [asset], config with { AiShotOptions = config.AiShotOptions! with { Prompt = "Slow tracking" } }).Value;
        asset.ContentHash = new string('b', 64);
        asset.MetadataRevision++;
        asset.ApprovedRevision++;
        var changedSource = _planner.Plan(product, [asset], config).Value;

        prompted.Fingerprint.Should().NotBe(original.Fingerprint);
        prompted.AiShots![0].Fingerprint.Should().NotBe(original.AiShots![0].Fingerprint);
        changedSource.Fingerprint.Should().NotBe(original.Fingerprint);
        changedSource.AiShots![0].Fingerprint.Should().NotBe(original.AiShots![0].Fingerprint);
    }

    [TestMethod]
    public void Plan_SquareAiCrop_MakesTheClipSquareAndMovingTheCropOnlyChangesComposition()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product);
        var scene = new AiVideoSceneOptions(MockupId: source.Id, DurationSeconds: 5);
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 5, AiScenes: [scene]);
        var portrait = _planner.Plan(product, [source], config).Value;
        var square = _planner.Plan(product, [source], config with { OutputFormat = "square" }).Value;
        var moved = _planner.Plan(product, [source], config with { OutputFormat = "square", AiScenes = [scene with { AiCropPosition = new(.5, .2) }] }).Value;

        square.AspectRatio.Should().Be("1:1");
        square.Width.Should().Be(1080);
        square.Height.Should().Be(1080);
        moved.Scenes[0].AiCropPosition.Should().Be(new Point(.5, .2));
        moved.Fingerprint.Should().NotBe(square.Fingerprint);
        // The clip is made in the output's own ratio, so a square video needs another clip than a portrait one.
        square.AiShots![0].Fingerprint.Should().NotBe(portrait.AiShots![0].Fingerprint);
        moved.AiShots![0].Fingerprint.Should().Be(square.AiShots![0].Fingerprint);
    }

    [TestMethod]
    [DataRow("portrait", "9:16")]
    [DataRow("square", "1:1")]
    [DataRow("landscape", "16:9")]
    [DataRow("classic_landscape", "4:3")]
    [DataRow("classic_portrait", "3:4")]
    public void AiSourceAspect_MiniMax_IsTheOutputRatio(string format, string expected)
    {
        VideoOutputFormats.AiSourceAspect(format).Should().Be(expected);
        VideoOutputFormats.Resolve(format).AspectRatio.Should().Be(expected);
        VideoOutputFormats.SupportsAiAspect(expected).Should().BeTrue();
    }

    [TestMethod]
    [DataRow("portrait", "9:16")]
    [DataRow("square", "9:16")]
    [DataRow("classic_portrait", "9:16")]
    [DataRow("landscape", "16:9")]
    [DataRow("classic_landscape", "16:9")]
    public void AiSourceAspect_Veo_KeepsToTheTwoRatiosVeoKnows(string format, string expected) =>
        VideoOutputFormats.AiSourceAspect(format, VeoVideoModel.ProviderKey).Should().Be(expected);

    [TestMethod]
    public void Resolve_ClassicFormats_HaveEvenSizesInTheirRatio()
    {
        VideoOutputFormats.Resolve("classic_landscape").Should().Be(new VideoOutputSpec("classic_landscape", 1440, 1080, "4:3"));
        VideoOutputFormats.Resolve("classic_portrait").Should().Be(new VideoOutputSpec("classic_portrait", 1080, 1440, "3:4"));
        VideoOutputFormats.IsSupported("classic_landscape").Should().BeTrue();
        VideoOutputFormats.NeedsAllFormats("square").Should().BeFalse();
        VideoOutputFormats.NeedsAllFormats("classic_portrait").Should().BeTrue();
    }

    [TestMethod]
    public void Plan_MaterialDetailOnAMockupWithoutAMarkedDetail_UsesTheChosenMockup()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var hero = fixture.AddAsset(product);
        var result = _planner.Plan(product, [hero], new(Mode: "ai_shot",
            AiShotOptions: new(Concept: "material_detail", MockupId: hero.Id)));
        result.IsSuccess.Should().BeTrue();
        result.Value.AiShots!.Should().OnlyContain(shot => shot.MockupId == hero.Id);
    }

    [TestMethod]
    [DataRow("Lifestyle", false)]
    [DataRow("Hero", false)]
    [DataRow("Lifestyle", true)]
    [DataRow("Hero", true)]
    public void Plan_LifestyleConcept_NeedsNoImageRightsConfirmation(string role, bool rights)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product, role);
        var result = _planner.Plan(product, [source], new(Mode: "ai_shot",
            AiShotOptions: new(Concept: "lifestyle_motion", MockupId: source.Id, RightsConfirmed: rights)));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
    }

    [TestMethod]
    public void Plan_FullLifestyleShot_UsesEverySelectedImageOnceRightsAreConfirmed()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var lifestyle = fixture.AddAsset(product, "Lifestyle");
        var hero = fixture.AddAsset(product);
        var result = _planner.Plan(product, [lifestyle, hero], new(Mode: "ai_shot", DurationSeconds: 15,
            AiShotOptions: new(Coverage: "full_video", Concept: "product_in_use", MockupId: lifestyle.Id,
                RightsConfirmed: true, FullSceneMockupIds: [lifestyle.Id, hero.Id])));
        result.IsSuccess.Should().BeTrue();
        result.Value.AiShots!.Select(shot => shot.MockupId).Should().Equal(lifestyle.Id, hero.Id);
    }

    [TestMethod]
    public void Plan_ApprovedStudioFrame_IsUsedForEveryShowcaseSceneWithSafeMotion()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product);
        var frame = CreateStudioFrame(source);
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 8,
            AiScenes: [new(MockupId: source.Id), new(MockupId: source.Id, CameraMovement: "pan_right")], AiStudioMode: "studio",
            AiStudioLayout: AiStudioFrameIdentity.HangingWindow, AiStudioSourceMockupId: source.Id, AiStudioFrameId: frame.Id);

        var result = _planner.Plan(product, [source, frame], config);

        result.IsSuccess.Should().BeTrue();
        result.Value.Scenes.Should().HaveCount(2).And.OnlyContain(scene => scene.MockupId == frame.Id &&
            scene.SourceHash == frame.ContentHash && scene.CompiledPrompt!.Contains("keep its reviewed studio set and background stable"));
        result.Value.Scenes[0].CompiledPrompt.Should().Contain("use the supplied keyframe as the exact first frame only");
        result.Value.Scenes[0].AiPromptTrace!.Parts.Single(part => part.Key == "template_guardrails").Content
            .Should().EndWith("No floating product, invented viewpoint, orbit, camera roll, snap zoom or sudden reframing.");
        result.Value.AiShots!.Select(shot => shot.Fingerprint).Should().OnlyHaveUniqueItems();
    }

    [TestMethod]
    public void Plan_ProductOnModelPackSnapshot_UsesThreeReviewedFramesWithoutReadingTheLivePackCatalog()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product);
        var subtemplates = new[] { "natural_motion", "brand_focus", "fabric_detail" };
        var frames = subtemplates.Select(_ => CreateStudioFrame(source, AiStudioFrameIdentity.None, "lifestyle_in_use")).ToArray();
        var scenes = subtemplates.Select((subtemplate, index) => new AiVideoSceneOptions(
            MockupId: source.Id, TemplateCode: "lifestyle_in_use", SubtemplateCode: subtemplate,
            DurationSeconds: 4, RightsConfirmed: true, Mode: "ai", StartFrameMode: "studio",
            StudioLayout: AiStudioFrameIdentity.None, StudioFrameId: frames[index].Id,
            TransitionIn: "cut", TransitionDurationFrames: 0)).ToArray();
        var config = new GenerateVideoConfig(Mode: "ai_shot", Template: "product_on_model_pack", TemplateVersion: 2,
            DurationSeconds: 12, SharedMockupId: source.Id, AiScenes: scenes);

        var result = _planner.Plan(product, [source, .. frames], config);

        result.IsSuccess.Should().BeTrue();
        result.Value.Scenes.Should().HaveCount(3);
        result.Value.Scenes.Select(scene => scene.MockupId).Should().Equal(frames.Select(frame => frame.Id));
        result.Value.Scenes.Select(scene => scene.DurationFrames).Should().OnlyContain(frameCount => frameCount == 120);
        result.Value.OutputDurationFrames.Should().Be(360);
        result.Value.Scenes.Select(scene => scene.AiSettings!.SubtemplateCode).Should().Equal(subtemplates);
        result.Value.Scenes.Select(scene => scene.Transition).Should().OnlyContain(transition => transition == "none");
        result.Value.Scenes[1].CompiledPrompt.Should().NotBeNullOrWhiteSpace();
    }

    [TestMethod]
    public void Plan_ProductOnModelPackSnapshot_RejectsAFrameThatNoLongerMatchesTheSharedMockup()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product);
        var subtemplates = new[] { "natural_motion", "brand_focus", "fabric_detail" };
        var frames = subtemplates.Select(_ => CreateStudioFrame(source, AiStudioFrameIdentity.None, "lifestyle_in_use")).ToArray();
        source.MetadataRevision++;
        source.ApprovedRevision++;
        var config = new GenerateVideoConfig(Mode: "ai_shot", Template: "product_on_model_pack", TemplateVersion: 2,
            DurationSeconds: 12, SharedMockupId: source.Id,
            AiScenes: subtemplates.Select((subtemplate, index) => new AiVideoSceneOptions(
                MockupId: source.Id, TemplateCode: "lifestyle_in_use", SubtemplateCode: subtemplate,
                DurationSeconds: 4, RightsConfirmed: true, Mode: "ai", StartFrameMode: "studio",
                StudioLayout: AiStudioFrameIdentity.None, StudioFrameId: frames[index].Id,
                TransitionIn: "cut", TransitionDurationFrames: 0)).ToArray());

        var result = _planner.Plan(product, [source, .. frames], config);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("StudioFrameRequired");
        result.Error.Message.Should().Contain("current approved start frame");
    }

    [TestMethod]
    public void Plan_StudioAdvancedCameraIsIgnoredButFrameChangesSceneFingerprint()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product);
        var frame = CreateStudioFrame(source);
        var config = new GenerateVideoConfig(Mode: "ai_shot", AiScenes: [new(MockupId: source.Id)], AiStudioMode: "studio",
            AiStudioSourceMockupId: source.Id, AiStudioFrameId: frame.Id);

        var original = _planner.Plan(product, [source, frame], config).Value;
        var changedCamera = _planner.Plan(product, [source, frame], config with
        {
            AiScenes = [new(MockupId: source.Id, CameraMovement: "pan_left")]
        }).Value;
        frame.ContentHash = new string('c', 64);
        frame.MetadataRevision++;
        frame.ApprovedRevision++;
        var changedFrame = _planner.Plan(product, [source, frame], config).Value;

        changedCamera.AiShots!.Single().Fingerprint.Should().Be(original.AiShots!.Single().Fingerprint);
        changedFrame.AiShots!.Single().Fingerprint.Should().NotBe(original.AiShots!.Single().Fingerprint);
    }

    [TestMethod]
    [DataRow("missing")]
    [DataRow("pending")]
    [DataRow("rejected")]
    [DataRow("different_product")]
    public void Plan_StudioMode_InvalidFrameStates_RejectsFrame(string state)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product);
        var frame = CreateStudioFrame(source, state == "wrong_layout" ? AiStudioFrameIdentity.FlatLay : AiStudioFrameIdentity.HangingWindow);
        var frameId = frame.Id;
        switch (state)
        {
            case "missing": frameId = Guid.Empty; break;
            case "pending": frame.ApprovalStatus = "pending"; frame.ApprovedRevision = null; break;
            case "rejected": frame.ApprovalStatus = "rejected"; frame.ApprovedRevision = null; break;
            case "different_product": frame.ProductId = Guid.NewGuid(); break;
        }
        var config = new GenerateVideoConfig(Mode: "ai_shot", AiScenes: [new(MockupId: source.Id)], AiStudioMode: "studio",
            AiStudioLayout: AiStudioFrameIdentity.HangingWindow, AiStudioSourceMockupId: source.Id,
            AiStudioFrameId: frameId == Guid.Empty ? null : frameId);

        var result = _planner.Plan(product, [source, frame], config);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("StudioFrameRequired");
    }

    // A reviewed keyframe stays usable after its source mock-up is edited again or another layout is chosen: how it
    // was made does not make the approved picture unsafe to animate.
    [TestMethod]
    [DataRow("stale_source")]
    [DataRow("wrong_layout")]
    public void Plan_StudioMode_ApprovedFrameMadeDifferently_IsStillUsed(string state)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product);
        var frame = CreateStudioFrame(source, state == "wrong_layout" ? AiStudioFrameIdentity.FlatLay : AiStudioFrameIdentity.HangingWindow);
        if (state == "stale_source")
        {
            source.MetadataRevision++;
            source.ApprovedRevision++;
        }
        var config = new GenerateVideoConfig(Mode: "ai_shot", AiScenes: [new(MockupId: source.Id)], AiStudioMode: "studio",
            AiStudioLayout: AiStudioFrameIdentity.HangingWindow, AiStudioSourceMockupId: source.Id, AiStudioFrameId: frame.Id);

        var result = _planner.Plan(product, [source, frame], config);

        result.IsSuccess.Should().BeTrue();
        result.Value.Scenes.Single().MockupId.Should().Be(frame.Id);
    }

    [TestMethod]
    [DataRow("creator_pov_ugc")]
    [DataRow("everyday_story_moment")]
    [DataRow("signature_product_reveal")]
    public void Plan_SceneWithARetiredTemplate_SaysItsTemplateIsUnavailable(string templateCode)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product, "Lifestyle");
        var config = new GenerateVideoConfig(Mode: "ai_shot", AiScenes: [new(MockupId: source.Id, TemplateCode: templateCode)]);

        var result = _planner.Plan(product, [source], config);

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("uses an unavailable template");
    }

    [TestMethod]
    public void Plan_StudioMode_NonShowcaseScene_KeepsOriginalSource()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product);
        var frame = CreateStudioFrame(source);
        var config = new GenerateVideoConfig(Mode: "ai_shot", AiScenes: [new(MockupId: source.Id, TemplateCode: "macro_detail_reveal")],
            AiStudioMode: "studio", AiStudioSourceMockupId: source.Id, AiStudioFrameId: frame.Id);

        var result = _planner.Plan(product, [source, frame], config);

        result.IsSuccess.Should().BeTrue();
        result.Value.Scenes.Single().MockupId.Should().Be(source.Id);
        result.Value.Scenes.Single().CompiledPrompt.Should().NotContain("keep the set, background and light direction consistent");
    }

    [TestMethod]
    public void Plan_DirectMode_UsesApprovedMockupAsStartFrame()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product);

        var result = _planner.Plan(product, [source], new(Mode: "ai_shot", AiScenes: [new(MockupId: source.Id)]));

        result.IsSuccess.Should().BeTrue();
        result.Value.Scenes.Single().MockupId.Should().Be(source.Id);
        result.Value.Scenes.Single().CompiledPrompt.Should().NotContain("reviewed studio start frame");
    }

    [TestMethod]
    public void Plan_P1Rules_UsesTemplateDefaultsAndExposesExactPromptTrace()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("mug");
        var source = fixture.AddAsset(product, "Lifestyle");
        var scene = new AiVideoSceneOptions(MockupId: source.Id, TemplateCode: "lifestyle_in_use", RightsConfirmed: true,
            CameraMovement: "locked", Lighting: "golden_hour", ExtraInstructions: "Use a dramatic orbit.", PromptRuleVersion: 1,
            StartingState: "the adult already holds the mug by its handle", PrimaryAction: "lift the mug slightly",
            EndingState: "the mug remains in the same hand and stays recognizable");
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 5, AiScenes: [scene],
            AiGlobalInstructions: "Add celebratory confetti.");

        var result = _planner.Plan(product, [source], config);

        result.IsSuccess.Should().BeTrue();
        var plannedScene = result.Value.Scenes.Single();
        plannedScene.AiSettings!.Framing.Should().Be("medium");
        plannedScene.AiSettings.CameraAngle.Should().Be("eye_level");
        plannedScene.AiSettings!.SubtemplateCode.Should().Be("natural_motion");
        plannedScene.AiSettings.CameraMovement.Should().Be("push_in");
        plannedScene.AiSettings.SubjectMotion.Should().Be("minimal");
        plannedScene.AiSettings.MotionIntensity.Should().Be("subtle");
        plannedScene.AiSettings.Lighting.Should().Be("warm_natural");
        plannedScene.AiSettings.ExtraInstructions.Should().BeNull();
        plannedScene.AiPromptTrace.Should().NotBeNull();
        plannedScene.AiPromptTrace!.RuleVersion.Should().Be(1);
        plannedScene.AiPromptTrace.RagStatus.Should().Be("disabled");
        plannedScene.AiPromptTrace.AppliedRules.Should().Contain("p1-start-action-end");
        plannedScene.AiPromptTrace.Warnings.Should().ContainSingle().Which.Should().Contain("template defaults");
        plannedScene.AiPromptTrace.Parts.Should().Contain(part => part.Key == "template" && part.IncludedInFinalPrompt);
        plannedScene.AiPromptTrace.Parts.Should().Contain(part => part.Key == "prompt_rules" && part.IncludedInFinalPrompt && part.Content.Contains("lift the mug slightly"));
        plannedScene.AiPromptTrace.Parts.Should().Contain(part => part.Key == "product_context" && part.IncludedInFinalPrompt);
        plannedScene.AiPromptTrace.Parts.Should().Contain(part => part.Key == "product_guardrails" && part.IncludedInFinalPrompt);
        plannedScene.AiPromptTrace.Parts.Should().NotContain(part =>
            part.Key == "source_guardrails" || part.Key == "template_guardrails");
        plannedScene.AiPromptTrace.Parts.Should().ContainSingle(part => part.Key == "rag" && !part.IncludedInFinalPrompt && part.Content.Contains("Disabled"));
        plannedScene.CompiledPrompt.Should().Be(plannedScene.AiPromptTrace.FinalPrompt);
        result.Value.AiShots!.Single().Prompt.Should().Be(plannedScene.AiPromptTrace.FinalPrompt);
        plannedScene.CompiledPrompt.Should().NotContain("Use a dramatic orbit.");
        plannedScene.CompiledPrompt.Should().NotContain("Add celebratory confetti.");
        plannedScene.CompiledPrompt.Should().NotContain("Disabled: no retrieved experience");
    }

    [TestMethod]
    public void Plan_LegacyLifestyleScene_UsesTemplateDefaultsWhileAdvancedControlsAreDisabled()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product, "Lifestyle");
        var scene = new AiVideoSceneOptions(MockupId: source.Id, TemplateCode: "lifestyle_in_use", RightsConfirmed: true,
            CameraMovement: "locked", Lighting: "golden_hour", ExtraInstructions: "Keep the logo visible.");

        var result = _planner.Plan(product, [source], new(Mode: "ai_shot", DurationSeconds: 5, AiScenes: [scene]));

        result.IsSuccess.Should().BeTrue();
        var plannedScene = result.Value.Scenes.Single();
        plannedScene.AiSettings!.SubtemplateCode.Should().Be("natural_motion");
        plannedScene.AiSettings.CameraMovement.Should().Be("push_in");
        plannedScene.AiSettings.SubjectMotion.Should().Be("minimal");
        plannedScene.AiSettings.CameraAngle.Should().Be("source_view");
        plannedScene.AiSettings.Lighting.Should().Be("source_image");
        plannedScene.AiSettings.ExtraInstructions.Should().BeNull();
        plannedScene.AiPromptTrace!.RuleVersion.Should().BeNull();
        plannedScene.AiPromptTrace.AppliedRules.Should().BeEmpty();
        plannedScene.AiPromptTrace.Warnings.Should().BeEmpty();
        plannedScene.CompiledPrompt.Should().NotContain("Keep the logo visible.");
    }

    [TestMethod]
    public void Plan_P1Rules_WithNonLifestyleSource_ReturnsValidationError()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product);

        var result = _planner.Plan(product, [source], P1Config(source.Id));

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("approved Lifestyle image");
    }

    [TestMethod]
    [DataRow("starting")]
    [DataRow("action")]
    [DataRow("ending")]
    public void Plan_P1Rules_WithMissingBriefPart_ReturnsValidationError(string missingPart)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product, "Lifestyle");
        var scene = missingPart switch
        {
            "starting" => P1Scene(source.Id) with { StartingState = "" },
            "action" => P1Scene(source.Id) with { PrimaryAction = "" },
            "ending" => P1Scene(source.Id) with { EndingState = "" },
            _ => throw new InvalidOperationException($"Unexpected P1 brief part: {missingPart}")
        };
        var config = P1Config(source.Id) with
        {
            AiScenes = [scene]
        };

        var result = _planner.Plan(product, [source], config);

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("start state, one primary action, and an end state");
    }

    [TestMethod]
    public void Plan_P1Rules_WithTextAtTheMaximumLength_AcceptsBrief()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product, "Lifestyle");
        var config = P1Config(source.Id) with
        {
            AiScenes = [P1Scene(source.Id) with { EndingState = new string('x', 240) }]
        };

        var result = _planner.Plan(product, [source], config);

        result.IsSuccess.Should().BeTrue();
    }

    [TestMethod]
    public void Plan_P1Rules_WithTextOverTheMaximumLength_ReturnsValidationError()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product, "Lifestyle");
        var config = P1Config(source.Id) with
        {
            AiScenes = [P1Scene(source.Id) with { EndingState = new string('x', 241) }]
        };

        var result = _planner.Plan(product, [source], config);

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("start state, one primary action, and an end state");
    }

    [TestMethod]
    public void Plan_P1Rules_WithUnsupportedVersion_ReturnsValidationError()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product, "Lifestyle");
        var config = P1Config(source.Id) with
        {
            AiScenes = [P1Scene(source.Id) with { PromptRuleVersion = 2 }]
        };

        var result = _planner.Plan(product, [source], config);

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("unsupported prompt-rule version");
    }

    [TestMethod]
    public void Plan_P1Rules_WithStudioStartFrame_ReturnsValidationError()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product, "Lifestyle");
        var config = P1Config(source.Id) with
        {
            AiScenes = [P1Scene(source.Id) with { StartFrameMode = "studio" }]
        };

        var result = _planner.Plan(product, [source], config);

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("use its approved Lifestyle image directly");
    }

    [TestMethod]
    public void Plan_P1Rules_WithAnotherTemplate_ReturnsValidationError()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product, "Lifestyle");
        var config = P1Config(source.Id) with
        {
            AiScenes = [P1Scene(source.Id) with { TemplateCode = "cinematic_product_showcase" }]
        };

        var result = _planner.Plan(product, [source], config);

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("only with the Product On Model template");
    }

    [TestMethod]
    public void Plan_P1Rules_WhenActionChanges_ChangesPaidShotFingerprint()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("mug");
        var source = fixture.AddAsset(product, "Lifestyle");
        var initial = _planner.Plan(product, [source], P1Config(source.Id)).Value;
        var changed = _planner.Plan(product, [source], P1Config(source.Id) with
        {
            AiScenes = [P1Scene(source.Id) with { PrimaryAction = "tilt the mug slightly toward the camera" }]
        }).Value;

        initial.AiShots!.Single().Fingerprint.Should().NotBe(changed.AiShots!.Single().Fingerprint);
        initial.Scenes.Single().CompiledPrompt.Should().NotBe(changed.Scenes.Single().CompiledPrompt);
    }

    private static GenerateVideoConfig P1Config(Guid sourceId) => new(Mode: "ai_shot", DurationSeconds: 5, AiScenes: [P1Scene(sourceId)]);

    private static AiVideoSceneOptions P1Scene(Guid sourceId) => new(MockupId: sourceId, TemplateCode: "lifestyle_in_use", RightsConfirmed: true,
        PromptRuleVersion: 1, StartingState: "the adult already holds the product", PrimaryAction: "lift the product slightly",
        EndingState: "the product remains in the same hand and stays recognizable");

    // A keyframe is made for one scene template; the scenes here use the default one.
    [TestMethod]
    public void Plan_FabricDetailWithLocatedGarment_OpensOnCropInVideoRatio()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product, "Lifestyle");
        var garments = new Dictionary<Guid, Region> { [source.Id] = new(0.1, 0.3, 0.8, 0.4) };
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 5, AiScenes:
            [new(MockupId: source.Id, TemplateCode: "lifestyle_in_use", SubtemplateCode: "fabric_detail", RightsConfirmed: true)]);

        var result = _planner.Plan(product, [source], config, garments: garments);

        result.IsSuccess.Should().BeTrue();
        var crop = result.Value.Scenes.Single().SourceCrop;
        crop.Should().NotBeNull();
        result.Value.AiShots!.Single().SourceCrop.Should().Be(crop);
        var aspect = VideoOutputFormats.AiSourceAspect(config.OutputFormat).Split(':').Select(double.Parse).ToArray();
        (crop!.Width * source.MockupWidthPx / (crop.Height * source.MockupHeightPx)).Should().BeApproximately(aspect[0] / aspect[1], 0.002);
    }

    [TestMethod]
    public void Plan_NaturalMotionWithLocatedGarment_OpensOnWholeImage()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product, "Lifestyle");
        var garments = new Dictionary<Guid, Region> { [source.Id] = new(0.1, 0.3, 0.8, 0.4) };
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 5, AiScenes:
            [new(MockupId: source.Id, TemplateCode: "lifestyle_in_use", SubtemplateCode: "natural_motion", RightsConfirmed: true)]);

        var result = _planner.Plan(product, [source], config, garments: garments);

        result.IsSuccess.Should().BeTrue();
        result.Value.Scenes.Single().SourceCrop.Should().BeNull();
    }

    [TestMethod]
    public void Plan_MacroDetailOfAShirt_OpensAroundTheLogoInVideoRatio()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product);
        var logo = new Region(0.3, 0.3, 0.4, 0.2);
        source.Regions = WorkflowJson.Write(new MockupRegions(new(.5, .5), new(.25, .2, .5, .6), Artwork: logo));
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 5, AiScenes:
            [new(MockupId: source.Id, TemplateCode: "macro_detail_reveal")]);

        var result = _planner.Plan(product, [source], config);

        result.IsSuccess.Should().BeTrue();
        var scene = result.Value.Scenes.Single();
        var crop = scene.SourceCrop;
        crop.Should().NotBeNull();
        result.Value.AiShots!.Single().SourceCrop.Should().Be(crop);
        // Zoomed in around the logo, never smaller than the 768P video, in its ratio so nothing is trimmed afterwards.
        (crop!.X + crop.Width / 2).Should().BeApproximately(logo.X + logo.Width / 2, 0.002);
        (crop.Y + crop.Height / 2).Should().BeApproximately(logo.Y + logo.Height / 2, 0.002);
        Math.Min(crop.Width * source.MockupWidthPx, crop.Height * source.MockupHeightPx).Should().BeGreaterThanOrEqualTo(AiOpeningCrop.SharpSidePx - 1);
        var aspect = VideoOutputFormats.AiSourceAspect(config.OutputFormat).Split(':').Select(double.Parse).ToArray();
        (crop.Width * source.MockupWidthPx / (crop.Height * source.MockupHeightPx)).Should().BeApproximately(aspect[0] / aspect[1], 0.002);
        scene.CompiledPrompt.Should().Contain("Fabric ripple, visible in every frame").And.Contain("a push-in with very small amplitude at very slow speed");
    }

    [TestMethod]
    public void Plan_MacroDetailWithLocatedPrint_CentresTheOpeningOnTheLogo()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product, "ArtworkDetail");
        source.Regions = "{}";
        var garments = new Dictionary<Guid, Region> { [source.Id] = new(0.1, 0.05, 0.8, 0.6) };
        var logo = new Region(0.3, 0.45, 0.4, 0.12);
        var artworks = new Dictionary<Guid, Region> { [source.Id] = logo };
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 5, AiScenes:
            [new(MockupId: source.Id, TemplateCode: "macro_detail_reveal")]);

        var result = _planner.Plan(product, [source], config, garments: garments, artworks: artworks);

        result.IsSuccess.Should().BeTrue();
        var crop = result.Value.Scenes.Single().SourceCrop;
        crop.Should().NotBeNull();
        (crop!.X + crop.Width / 2).Should().BeApproximately(logo.X + logo.Width / 2, 0.002);
        (crop.Y + crop.Height / 2).Should().BeApproximately(logo.Y + logo.Height / 2, 0.002);
    }

    [TestMethod]
    public void Plan_FabricGlideOfAShirt_OpensOnTheCollarForACurvedGlide()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product);
        source.Regions = "{}";
        var garment = new Region(0.1, 0.1, 0.8, 0.6);
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 6, AiScenes:
            [new(MockupId: source.Id, TemplateCode: AiVideoPromptCompiler.FabricGlideCode)]);

        var result = _planner.Plan(product, [source], config, garments: new Dictionary<Guid, Region> { [source.Id] = garment });

        result.IsSuccess.Should().BeTrue();
        var scene = result.Value.Scenes.Single();
        var crop = scene.SourceCrop;
        crop.Should().NotBeNull();
        result.Value.AiShots!.Single().SourceCrop.Should().Be(crop);
        crop!.Y.Should().BeLessThan(garment.Y);
        // Never smaller than the 768P video, so the opening frame is not upscaled into a soft clip.
        Math.Min(crop.Width * source.MockupWidthPx, crop.Height * source.MockupHeightPx).Should().BeGreaterThanOrEqualTo(AiOpeningCrop.SharpSidePx - 1);
        scene.CompiledPrompt.Should().Contain("an arc to the right with small amplitude at slow speed");
    }

    [TestMethod]
    public void Plan_ReferenceGlide_SendsTheWholeImageAsAReferenceWithoutACrop()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product);
        source.Regions = "{}";
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 6, AiScenes:
            [new(MockupId: source.Id, TemplateCode: AiVideoPromptCompiler.FabricGlideReferenceCode)]);

        var result = _planner.Plan(product, [source], config,
            garments: new Dictionary<Guid, Region> { [source.Id] = new(0.1, 0.1, 0.8, 0.8) });

        result.IsSuccess.Should().BeTrue();
        result.Value.Scenes.Single().SourceCrop.Should().BeNull();
        var shot = result.Value.AiShots!.Single();
        shot.ImageRole.Should().Be(AiShotImageRoles.Reference);
        shot.SourceCrop.Should().BeNull();
        shot.Prompt.Should().Contain("Reference image 1 shows the exact shirt to feature");
    }

    [TestMethod]
    public void Plan_ReferenceMacro_SendsTheWholeImageAsAReferenceWithoutACrop()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product);
        // A marked logo would crop the opening-frame macro; the reference version sends the whole image regardless.
        source.Regions = WorkflowJson.Write(new MockupRegions(new(.5, .5), new(.25, .2, .5, .6), Artwork: new(0.3, 0.3, 0.4, 0.2)));
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 6, AiScenes:
            [new(MockupId: source.Id, TemplateCode: AiVideoPromptCompiler.MacroDetailReferenceCode)]);

        var result = _planner.Plan(product, [source], config);

        result.IsSuccess.Should().BeTrue();
        result.Value.Scenes.Single().SourceCrop.Should().BeNull();
        var shot = result.Value.AiShots!.Single();
        shot.ImageRole.Should().Be(AiShotImageRoles.Reference);
        shot.Prompt.Should().Contain("Reference image 1 shows the exact shirt to feature, with its printed logo");
    }

    [TestMethod]
    public void Plan_ReferenceShowcase_SendsTheWholeImageAsAReferenceWithoutACrop()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product);
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 6, AiScenes:
            [new(MockupId: source.Id, TemplateCode: AiVideoPromptCompiler.ShowcaseReferenceCode)]);

        var result = _planner.Plan(product, [source], config);

        result.IsSuccess.Should().BeTrue();
        result.Value.Scenes.Single().SourceCrop.Should().BeNull();
        var shot = result.Value.AiShots!.Single();
        shot.ImageRole.Should().Be(AiShotImageRoles.Reference);
        shot.Prompt.Should().Contain("Reference image 1 shows the exact shirt to feature").And.Contain("about 6 degrees per second");
        // No background chosen: the white cyclorama is sent as reference image 2.
        shot.BackgroundImageUrl.Should().Be(AiVideoBackgrounds.Default.ImageUrl);
        shot.Prompt.Should().Contain(AiVideoBackgrounds.Default.Location);
    }

    [TestMethod]
    public void Plan_ReferenceShot_IsFilmedInTheNodesChosenBackground()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product);
        var seaside = AiVideoBackgrounds.Resolve("seaside_boardwalk")!;
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 6, AiBackgroundCode: seaside.Code, AiScenes:
            [new(MockupId: source.Id, TemplateCode: AiVideoPromptCompiler.ShowcaseReferenceCode)]);

        var chosen = _planner.Plan(product, [source], config);
        var byDefault = _planner.Plan(product, [source], config with { AiBackgroundCode = null });

        chosen.IsSuccess.Should().BeTrue();
        var shot = chosen.Value.AiShots!.Single();
        shot.BackgroundImageUrl.Should().Be(seaside.ImageUrl);
        shot.Prompt.Should().Contain(seaside.Location).And.Contain(seaside.Lighting).And.NotContain(AiVideoBackgrounds.Default.Location);
        // Another background is another clip.
        shot.Fingerprint.Should().NotBe(byDefault.Value.AiShots!.Single().Fingerprint);
    }

    [TestMethod]
    public void Plan_ProductOnModelReference_SendsTheModelPhotoAsAReferenceInTheBackground()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product, "Lifestyle");
        var cafe = AiVideoBackgrounds.Resolve("minimal_cafe")!;
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 6, AiBackgroundCode: cafe.Code, AiScenes:
            [new(MockupId: source.Id, TemplateCode: AiVideoPromptCompiler.ProductOnModelReferenceCode, DurationSeconds: 6, RightsConfirmed: true)]);

        var result = _planner.Plan(product, [source], config);

        result.IsSuccess.Should().BeTrue();
        result.Value.Scenes.Single().SourceCrop.Should().BeNull();
        var shot = result.Value.AiShots!.Single();
        shot.ImageRole.Should().Be(AiShotImageRoles.Reference);
        shot.BackgroundImageUrl.Should().Be(cafe.ImageUrl);
        shot.Prompt.Should().Contain("Reference image 1 shows the exact person and T-shirt to feature").And.Contain(cafe.Location);
    }

    [TestMethod]
    public void Plan_BackgroundNoLongerOffered_IsRefusedForAReferenceShot()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product);
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 6, AiBackgroundCode: "moon_base", AiScenes:
            [new(MockupId: source.Id, TemplateCode: AiVideoPromptCompiler.MacroDetailReferenceCode)]);

        var result = _planner.Plan(product, [source], config);

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("background is no longer offered");
    }

    [TestMethod]
    public void Plan_OpeningFrameShot_HasNoBackgroundWhicheverIsChosen()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product);
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 6, AiScenes:
            [new(MockupId: source.Id, TemplateCode: "cinematic_product_showcase")]);

        var without = _planner.Plan(product, [source], config).Value.AiShots!.Single();
        var with = _planner.Plan(product, [source], config with { AiBackgroundCode = "brick_alley" }).Value.AiShots!.Single();

        with.BackgroundImageUrl.Should().BeNull();
        with.Prompt.Should().Be(without.Prompt);
        with.Fingerprint.Should().Be(without.Fingerprint);
    }

    [TestMethod]
    public void Plan_OpeningFrameGlide_HasNoImageRoleSoItsFingerprintIsUnchanged()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product);
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 6, AiScenes:
            [new(MockupId: source.Id, TemplateCode: AiVideoPromptCompiler.FabricGlideCode)]);

        var shot = _planner.Plan(product, [source], config).Value.AiShots!.Single();

        shot.ImageRole.Should().BeNull();
        WorkflowJson.Write(shot).Should().NotContain("imageRole");
    }

    [TestMethod]
    public void Plan_MacroDetailWithTheSellersOwnPrompt_KeepsTheMarkedDetailCrop()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product);
        // Too small to send on its own, so without the detail-shot crop the scene opens on the whole image, as before.
        source.Regions = WorkflowJson.Write(new MockupRegions(new(.5, .5), new(.25, .2, .5, .6), Artwork: new(0.3, 0.3, 0.4, 0.2)));
        var config = new GenerateVideoConfig(Mode: "ai_shot", DurationSeconds: 5, AiScenes:
            [new(MockupId: source.Id, TemplateCode: "macro_detail_reveal", CustomPrompt: "Pan across the logo.")]);

        var result = _planner.Plan(product, [source], config);

        result.IsSuccess.Should().BeTrue();
        result.Value.Scenes.Single().SourceCrop.Should().BeNull();
    }

    private static MockupImage CreateStudioFrame(MockupImage source, string layout = AiStudioFrameIdentity.HangingWindow,
        string templateCode = "cinematic_product_showcase")
    {
        var frame = WorkflowTestData.Asset(source.ProductId, "VideoScene");
        frame.SourceType = MockupSources.AiGenerated;
        frame.MetadataRevision = 1;
        frame.ApprovedRevision = 1;
        frame.ContentHash = new string('b', 64);
        var aspectRatio = VideoOutputFormats.Resolve(VideoOutputFormats.Default).AspectRatio;
        var metadata = new AiStudioFrameMetadata(AiStudioFrameIdentity.Fingerprint(source, layout, aspectRatio, templateCode: templateCode), source.Id,
            source.ContentHash!, source.MetadataRevision, layout, aspectRatio, AiStudioFrameIdentity.PromptVersion, TemplateCode: templateCode);
        frame.Regions = AiStudioFrameIdentity.SerializeRegions(metadata);
        return frame;
    }
}
