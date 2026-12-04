using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.Workflows;
using APCS.Domain.Entities;
using FluentAssertions;
using Moq;

namespace APCS.Application.UnitTests.Features.Workflows;

[TestClass]
public sealed class AiOpeningCropTests
{
    private const int Width = 1728;
    private const int Height = 2304;
    private static readonly Region MediumShotGarment = new(0.25, 0.3, 0.5, 0.4);

    [TestMethod]
    public void For_FabricDetail_CropsUpperChestInVideoRatio()
    {
        var crop = AiOpeningCrop.For("fabric_detail", MediumShotGarment, Width, Height, "3:4");

        crop.Should().NotBeNull();
        crop!.X.Should().BeApproximately(0.325, 0.0002);
        crop.Y.Should().BeApproximately(0.245, 0.0002);
        crop.Width.Should().BeApproximately(0.35, 0.0002);
        crop.Height.Should().BeApproximately(0.35, 0.0002);
        (crop.Width * Width / (crop.Height * Height)).Should().BeApproximately(3d / 4, 0.002);
    }

    [TestMethod]
    public void For_BrandFocusWithSmallGarment_CropsWholeGarmentWithShoulders()
    {
        var crop = AiOpeningCrop.For("brand_focus", MediumShotGarment, Width, Height, "3:4");

        crop.Should().NotBeNull();
        crop!.X.Should().BeApproximately(0.1625, 0.0002);
        crop.Y.Should().BeApproximately(0.1305, 0.0002);
        crop.Width.Should().BeApproximately(0.675, 0.0002);
        crop.Height.Should().BeApproximately(0.675, 0.0002);
        // Wider than the garment on both sides, and starting above it for the shoulders and neck.
        crop.X.Should().BeLessThan(MediumShotGarment.X);
        crop.Y.Should().BeLessThan(MediumShotGarment.Y);
    }

    [TestMethod]
    public void For_BrandFocusWithLargeGarment_KeepsWholeImage()
    {
        var crop = AiOpeningCrop.For("brand_focus", new Region(0.1, 0.2, 0.8, 0.6), Width, Height, "3:4");

        crop.Should().BeNull();
    }

    [TestMethod]
    public void For_CropBelowMinimumSide_KeepsWholeImage()
    {
        var crop = AiOpeningCrop.For("fabric_detail", new Region(0.4, 0.4, 0.2, 0.2), Width, Height, "3:4");

        crop.Should().BeNull();
    }

    [TestMethod]
    [DataRow("natural_motion")]
    [DataRow("profile_tracking")]
    [DataRow(null)]
    public void For_OtherSubtemplates_KeepWholeImage(string? subtemplate)
    {
        AiOpeningCrop.For(subtemplate, MediumShotGarment, Width, Height, "3:4").Should().BeNull();
    }

    [TestMethod]
    public void For_GarmentAtImageEdge_StaysInsideImage()
    {
        var crop = AiOpeningCrop.For("fabric_detail", new Region(0.5, 0, 0.5, 0.5), Width, Height, "9:16");

        crop.Should().NotBeNull();
        crop!.X.Should().BeGreaterThanOrEqualTo(0);
        crop.Y.Should().BeGreaterThanOrEqualTo(0);
        (crop.X + crop.Width).Should().BeLessThanOrEqualTo(1);
        (crop.Y + crop.Height).Should().BeLessThanOrEqualTo(1);
        (crop.Width * Width / (crop.Height * Height)).Should().BeApproximately(9d / 16, 0.002);
    }

    [TestMethod]
    [DataRow("tshirt", WornGarment.UpperBody)]
    [DataRow("hoodie", WornGarment.UpperBody)]
    [DataRow("tote_bag", WornGarment.Bag)]
    public void GarmentOf_WornProducts_ReturnsGarment(string productType, WornGarment expected)
    {
        AiOpeningCrop.GarmentOf(productType).Should().Be(expected);
    }

    [TestMethod]
    [DataRow("mug")]
    [DataRow("poster")]
    [DataRow("phone_case")]
    public void GarmentOf_ProductsNotWorn_ReturnsNull(string productType)
    {
        AiOpeningCrop.GarmentOf(productType).Should().BeNull();
    }

    [TestMethod]
    public async Task LocateGarmentsAsync_FabricDetailScene_LocatesItsImageWithCallerToken()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product, "Lifestyle");
        var other = fixture.AddAsset(product, "Lifestyle");
        var locator = new Mock<IGarmentLocator>();
        using var cancellation = new CancellationTokenSource();
        locator.Setup(x => x.LocateAsync(source, WornGarment.UpperBody, cancellation.Token)).ReturnsAsync(MediumShotGarment);
        var config = new GenerateVideoConfig(Mode: "ai_shot", AiScenes:
        [
            new(MockupId: source.Id, TemplateCode: "lifestyle_in_use", SubtemplateCode: "fabric_detail"),
            new(MockupId: other.Id, TemplateCode: "lifestyle_in_use", SubtemplateCode: "natural_motion")
        ]);

        var boxes = await AiOpeningCrop.LocateGarmentsAsync(locator.Object, product, config, [source, other], cancellation.Token);

        boxes.Should().NotBeNull();
        boxes!.Should().ContainSingle().Which.Should().Be(new KeyValuePair<Guid, Region>(source.Id, MediumShotGarment));
        locator.Verify(x => x.LocateAsync(It.IsAny<MockupImage>(), It.IsAny<WornGarment>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task LocateGarmentsAsync_ProductNotWorn_DoesNotRunClothesModel()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("mug");
        var source = fixture.AddAsset(product, "Lifestyle");
        var locator = new Mock<IGarmentLocator>(MockBehavior.Strict);
        var config = new GenerateVideoConfig(Mode: "ai_shot",
            AiScenes: [new(MockupId: source.Id, TemplateCode: "lifestyle_in_use", SubtemplateCode: "fabric_detail")]);

        var boxes = await AiOpeningCrop.LocateGarmentsAsync(locator.Object, product, config, [source], CancellationToken.None);

        boxes.Should().BeNull();
    }

    [TestMethod]
    [DataRow("studio", null)]
    [DataRow(null, "Show the collar stitching.")]
    public async Task LocateGarmentsAsync_StudioFrameOrCustomPrompt_DoesNotRunClothesModel(string? startFrameMode, string? customPrompt)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product, "Lifestyle");
        var locator = new Mock<IGarmentLocator>(MockBehavior.Strict);
        var config = new GenerateVideoConfig(Mode: "ai_shot", AiScenes:
        [
            new(MockupId: source.Id, TemplateCode: "lifestyle_in_use", SubtemplateCode: "brand_focus",
                StartFrameMode: startFrameMode, CustomPrompt: customPrompt)
        ]);

        var boxes = await AiOpeningCrop.LocateGarmentsAsync(locator.Object, product, config, [source], CancellationToken.None);

        boxes.Should().BeNull();
    }

    private const int Square = 2400;

    private static MockupImage MockUp(string role = "Hero") =>
        new() { Id = Guid.NewGuid(), Role = role, MockupWidthPx = Square, MockupHeightPx = Square };

    [TestMethod]
    public void ForDetail_SquareMockupInTallVideo_OpensOnAQuarterOfTheImageAroundTheLogo()
    {
        var crop = AiOpeningCrop.ForDetail(0.5, 0.4, Square, Square, "9:16");

        crop.Should().NotBeNull();
        crop!.Width.Should().BeApproximately(0.375, 0.0002);
        crop.Height.Should().BeApproximately(0.6666, 0.0002);
        crop.X.Should().BeApproximately(0.3125, 0.0002);
        crop.Y.Should().BeApproximately(0.0666, 0.0002);
        (crop.Width * crop.Height).Should().BeApproximately(0.25, 0.001);
        (crop.Width * Square / (crop.Height * Square)).Should().BeApproximately(9d / 16, 0.002);
        // Sized to the print instead, a tall crop would take the image's full height and barely zoom in.
        crop.Height.Should().BeLessThan(0.7);
    }

    [TestMethod]
    public void ForDetail_CropSmallerThanTheVideo_IsEnlargedTowardItsResolution()
    {
        // A quarter of a 2000-pixel image is 750 pixels wide in 9:16, below the 768P video: it is enlarged, not upscaled.
        var crop = AiOpeningCrop.ForDetail(0.5, 0.5, 2000, 2000, "9:16");

        crop.Should().NotBeNull();
        (crop!.Width * 2000).Should().BeApproximately(AiOpeningCrop.SharpSidePx, 1);
        (crop.Width * 2000 / (crop.Height * 2000)).Should().BeApproximately(9d / 16, 0.002);
    }

    [TestMethod]
    public void ForDetail_SmallImage_EnlargesAsFarAsTheImageAllows()
    {
        var crop = AiOpeningCrop.ForDetail(0.5, 0.5, 1000, 1000, "9:16");

        crop.Should().NotBeNull();
        crop!.Height.Should().BeApproximately(1, 0.0002);
        (crop.Width * 1000).Should().BeGreaterThanOrEqualTo(AiOpeningCrop.MinimumSidePx);
    }

    [TestMethod]
    public void ForDetail_ImageTooSmallForASharpCrop_ReturnsNull() =>
        AiOpeningCrop.ForDetail(0.5, 0.5, 600, 600, "9:16").Should().BeNull();

    [TestMethod]
    public void ForDetail_CentreNearTheEdge_StaysInsideImage()
    {
        var crop = AiOpeningCrop.ForDetail(0.95, 0.95, Square, Square, "9:16");

        crop.Should().NotBeNull();
        crop!.X.Should().BeApproximately(0.625, 0.0002);
        crop.Y.Should().BeApproximately(0.3333, 0.0002);
    }

    [TestMethod]
    public void ForDetailShot_SmallMarkedLogo_CentresOnItAQuarterOfTheImage()
    {
        var crop = AiOpeningCrop.ForDetailShot(MockUp(), new MockupRegions(Artwork: new(0.4, 0.35, 0.2, 0.1)), null, null, "9:16");

        crop.Should().NotBeNull();
        (crop!.X + crop.Width / 2).Should().BeApproximately(0.5, 0.001);
        (crop.Y + crop.Height / 2).Should().BeApproximately(0.4, 0.001);
        (crop.Width * crop.Height).Should().BeApproximately(0.25, 0.001);
    }

    [TestMethod]
    public void ForDetailShot_LargeMarkedLogo_HoldsItWholeAndStaysInsideImage()
    {
        var logo = new Region(0.3, 0.2, 0.4, 0.4);

        var crop = AiOpeningCrop.ForDetailShot(MockUp(), new MockupRegions(Artwork: logo), null, null, "9:16");

        crop.Should().NotBeNull();
        (crop!.X + crop.Width / 2).Should().BeApproximately(0.5, 0.001);
        crop.X.Should().BeLessThan(logo.X);
        (crop.X + crop.Width).Should().BeGreaterThan(logo.X + logo.Width);
        crop.Y.Should().BeGreaterThanOrEqualTo(0).And.BeLessThan(logo.Y);
        (crop.Y + crop.Height).Should().BeGreaterThan(logo.Y + logo.Height).And.BeLessThanOrEqualTo(1);
    }

    [TestMethod]
    public void ForDetailShot_NoMarkedRegion_CentresOnTheLocatedGarmentsChest()
    {
        var crop = AiOpeningCrop.ForDetailShot(MockUp("ArtworkDetail"), new MockupRegions(), new(0.2, 0.15, 0.6, 0.75), null, "9:16");

        crop.Should().NotBeNull();
        (crop!.X + crop.Width / 2).Should().BeApproximately(0.5, 0.001);
        (crop.Y + crop.Height / 2).Should().BeApproximately(0.4125, 0.001);
        (crop.Width * crop.Height).Should().BeApproximately(0.25, 0.001);
    }

    [TestMethod]
    [DataRow("ArtworkDetail", false)]
    [DataRow("Hero", true)]
    public void ForDetailShot_ImageAlreadyCloseOnTheGarment_IsOnlyALittleCloser(string role, bool garmentFillsImage)
    {
        var crop = AiOpeningCrop.ForDetailShot(MockUp(role), new MockupRegions(),
            garmentFillsImage ? new(0.02, 0.02, 0.96, 0.96) : null, null, "9:16");

        crop.Should().NotBeNull();
        (crop!.Width * crop.Height).Should().BeApproximately(1 / (AiOpeningCrop.CloseUpZoom * AiOpeningCrop.CloseUpZoom), 0.002);
        (crop.X + crop.Width / 2).Should().BeApproximately(0.5, 0.001);
        (crop.Y + crop.Height / 2).Should().BeApproximately(0.5, 0.001);
    }

    [TestMethod]
    public void ForDetailShot_LocatedPrint_CentresOnTheLogoRatherThanTheChest()
    {
        // The chest guess (35% down the garment) sits above this logo; the located print wins.
        var garment = new Region(0.1, 0.05, 0.8, 0.9);
        var logo = new Region(0.25, 0.42, 0.5, 0.22);

        var crop = AiOpeningCrop.ForDetailShot(MockUp(), new MockupRegions(), garment, logo, "3:4");

        crop.Should().NotBeNull();
        (crop!.X + crop.Width / 2).Should().BeApproximately(0.5, 0.002);
        (crop.Y + crop.Height / 2).Should().BeApproximately(0.53, 0.002);
        (crop.Width * Square / (crop.Height * Square)).Should().BeApproximately(3d / 4, 0.002);
    }

    [TestMethod]
    public void ForDetailShot_LogoWiderThanTheZoomedCrop_IsHeldWholeWithFabricAround()
    {
        var logo = new Region(0.2, 0.4, 0.6, 0.2);

        var crop = AiOpeningCrop.ForDetailShot(MockUp(), new MockupRegions(), null, logo, "3:4");

        crop.Should().NotBeNull();
        crop!.X.Should().BeLessThan(logo.X);
        (crop.X + crop.Width).Should().BeGreaterThan(logo.X + logo.Width);
        crop.Y.Should().BeLessThan(logo.Y);
        (crop.Y + crop.Height).Should().BeGreaterThan(logo.Y + logo.Height);
        crop.Width.Should().BeApproximately(logo.Width * AiOpeningCrop.ArtworkMargin, 0.002);
    }

    [TestMethod]
    public void ForDetailShot_MarkedRegion_WinsOverTheLocatedPrint()
    {
        var crop = AiOpeningCrop.ForDetailShot(MockUp(), new MockupRegions(Artwork: new(0.4, 0.25, 0.2, 0.1)), null,
            new Region(0.3, 0.6, 0.4, 0.2), "3:4");

        crop.Should().NotBeNull();
        (crop!.Y + crop.Height / 2).Should().BeApproximately(0.3, 0.002);
    }

    [TestMethod]
    public void ForGlideShot_LocatedGarment_OpensOnTheCollarAndOneShoulder()
    {
        var garment = new Region(0.1, 0.1, 0.8, 0.85);

        var crop = AiOpeningCrop.ForGlideShot(MockUp(), new MockupRegions(), garment, null, "3:4");

        crop.Should().NotBeNull();
        // Just above the garment, with the neckline's centre a fifth of the way across and the shoulder filling the rest.
        crop!.Y.Should().BeApproximately(0.066, 0.0002);
        crop.Y.Should().BeLessThan(garment.Y);
        ((garment.X + garment.Width / 2 - crop.X) / crop.Width).Should().BeApproximately(AiOpeningCrop.NecklineInset, 0.002);
        (crop.Width * Square).Should().BeApproximately(AiOpeningCrop.SharpSidePx, 1);
        (crop.Width * Square / (crop.Height * Square)).Should().BeApproximately(3d / 4, 0.002);
        // A close-up of the top of the garment, not its front.
        (crop.Y + crop.Height).Should().BeLessThan(garment.Y + garment.Height * 0.5);
    }

    [TestMethod]
    public void ForGlideShot_KnownLogoBelowTheCollar_KeepsTheCropOffMostOfIt()
    {
        var source = new MockupImage { Id = Guid.NewGuid(), Role = "Hero", MockupWidthPx = 6000, MockupHeightPx = 6000 };
        var logo = new Region(0.3, 0.25, 0.4, 0.3);

        var crop = AiOpeningCrop.ForGlideShot(source, new MockupRegions(), new Region(0.1, 0.1, 0.8, 0.85), logo, "3:4");

        crop.Should().NotBeNull();
        (crop!.Y + crop.Height).Should().BeLessThanOrEqualTo(logo.Y + logo.Height * 0.15 + 0.0002);
        (crop.Width * 6000).Should().BeGreaterThanOrEqualTo(AiOpeningCrop.SharpSidePx - 1);
    }

    [TestMethod]
    public void ForGlideShot_GarmentNotFound_AssumesTheUsualMockupPlace()
    {
        var crop = AiOpeningCrop.ForGlideShot(MockUp(), new MockupRegions(), null, null, "3:4");

        crop.Should().NotBeNull();
        crop!.Y.Should().BeApproximately(0.014, 0.0002);
        ((0.5 - crop.X) / crop.Width).Should().BeApproximately(AiOpeningCrop.NecklineInset, 0.002);
    }

    [TestMethod]
    [DataRow("fabric_glide_detail", "tshirt", null, true)]
    [DataRow("fabric_glide_detail", "hoodie", null, true)]
    [DataRow("fabric_glide_detail", "mug", null, false)]
    [DataRow("fabric_glide_detail", "tshirt", "Glide down the sleeve.", false)]
    [DataRow("macro_detail_reveal", "tshirt", null, false)]
    public void GlideShotApplies_OnlyToTheTemplatesOwnGarmentGlide(string templateCode, string productType, string? customPrompt, bool expected)
    {
        var definition = AiVideoPromptCompiler.Resolve(templateCode)!;

        AiOpeningCrop.GlideShotApplies(definition, definition.Defaults with { CustomPrompt = customPrompt }, productType)
            .Should().Be(expected);
    }

    [TestMethod]
    public async Task LocateGarmentsAndArtworks_GarmentFabricGlideScene_LooksAtItsImage()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product);
        source.Regions = "{}";
        var locator = new Mock<IGarmentLocator>();
        locator.Setup(x => x.LocateAsync(source, WornGarment.UpperBody, It.IsAny<CancellationToken>())).ReturnsAsync(MediumShotGarment);
        locator.Setup(x => x.LocateArtworkAsync(source, WornGarment.UpperBody, It.IsAny<CancellationToken>())).ReturnsAsync(new Region(0.3, 0.4, 0.4, 0.2));
        var config = new GenerateVideoConfig(Mode: "ai_shot", AiScenes: [new(MockupId: source.Id, TemplateCode: AiVideoPromptCompiler.FabricGlideCode)]);

        var garments = await AiOpeningCrop.LocateGarmentsAsync(locator.Object, product, config, [source], CancellationToken.None);
        var artworks = await AiOpeningCrop.LocateArtworksAsync(locator.Object, product, config, [source], CancellationToken.None);

        garments.Should().NotBeNull().And.ContainKey(source.Id);
        artworks.Should().NotBeNull().And.ContainKey(source.Id);
    }

    [TestMethod]
    public async Task LocateArtworksAsync_GarmentMacroDetailWithoutMarkedRegion_LocatesItsPrint()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var unmarked = fixture.AddAsset(product, "ArtworkDetail");
        unmarked.Regions = "{}";
        var marked = fixture.AddAsset(product);
        marked.Regions = WorkflowJson.Write(new MockupRegions(Artwork: new(0.3, 0.3, 0.4, 0.2)));
        var logo = new Region(0.3, 0.4, 0.4, 0.2);
        var locator = new Mock<IGarmentLocator>();
        locator.Setup(x => x.LocateArtworkAsync(unmarked, WornGarment.UpperBody, It.IsAny<CancellationToken>())).ReturnsAsync(logo);
        var config = new GenerateVideoConfig(Mode: "ai_shot", AiScenes:
        [
            new(MockupId: unmarked.Id, TemplateCode: "macro_detail_reveal"),
            new(MockupId: marked.Id, TemplateCode: "macro_detail_reveal")
        ]);

        var boxes = await AiOpeningCrop.LocateArtworksAsync(locator.Object, product, config, [unmarked, marked], CancellationToken.None);

        boxes.Should().NotBeNull();
        // An image with a marked artwork region already says where the logo is, so only the unmarked one is looked at.
        boxes!.Should().ContainSingle().Which.Should().Be(new KeyValuePair<Guid, Region>(unmarked.Id, logo));
        locator.Verify(x => x.LocateArtworkAsync(marked, It.IsAny<WornGarment>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    [DataRow("mug", "macro_detail_reveal", null)]
    [DataRow("tshirt", "cinematic_product_showcase", null)]
    [DataRow("tshirt", "macro_detail_reveal", "Pan across the logo.")]
    public async Task LocateArtworksAsync_NotAGarmentDetailShot_DoesNotRunClothesModel(string productType, string templateCode, string? customPrompt)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct(productType);
        var source = fixture.AddAsset(product, "ArtworkDetail");
        source.Regions = "{}";
        var locator = new Mock<IGarmentLocator>(MockBehavior.Strict);
        var config = new GenerateVideoConfig(Mode: "ai_shot",
            AiScenes: [new(MockupId: source.Id, TemplateCode: templateCode, CustomPrompt: customPrompt)]);

        var boxes = await AiOpeningCrop.LocateArtworksAsync(locator.Object, product, config, [source], CancellationToken.None);

        boxes.Should().BeNull();
    }

    [TestMethod]
    public async Task LocateGarmentsAsync_GarmentMacroDetailScene_LocatesItsImage()
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product, "ArtworkDetail");
        var locator = new Mock<IGarmentLocator>();
        locator.Setup(x => x.LocateAsync(source, WornGarment.UpperBody, It.IsAny<CancellationToken>())).ReturnsAsync(MediumShotGarment);
        var config = new GenerateVideoConfig(Mode: "ai_shot", AiScenes: [new(MockupId: source.Id, TemplateCode: "macro_detail_reveal")]);

        var boxes = await AiOpeningCrop.LocateGarmentsAsync(locator.Object, product, config, [source], CancellationToken.None);

        boxes.Should().NotBeNull();
        boxes!.Should().ContainKey(source.Id);
    }

    [TestMethod]
    [DataRow("macro_detail_reveal", "tshirt", null, true)]
    [DataRow("macro_detail_reveal", "hoodie", null, true)]
    [DataRow("macro_detail_reveal", "mug", null, false)]
    [DataRow("macro_detail_reveal", "tote_bag", null, false)]
    [DataRow("macro_detail_reveal", "tshirt", "Pan across the logo.", false)]
    [DataRow("cinematic_product_showcase", "tshirt", null, false)]
    public void DetailShotApplies_OnlyToTheTemplatesOwnGarmentDetailShot(string templateCode, string productType, string? customPrompt, bool expected)
    {
        var definition = AiVideoPromptCompiler.Resolve(templateCode)!;

        AiOpeningCrop.DetailShotApplies(definition, definition.Defaults with { CustomPrompt = customPrompt }, productType)
            .Should().Be(expected);
    }
}
