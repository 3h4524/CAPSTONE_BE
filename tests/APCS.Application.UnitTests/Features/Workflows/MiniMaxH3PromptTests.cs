using APCS.Application.Features.Workflows;
using FluentAssertions;

namespace APCS.Application.UnitTests.Features.Workflows;

[TestClass]
public sealed class MiniMaxH3PromptTests
{
    private const string FirstFrame = "For the target video, at 0.00 seconds into the target video, <Picture 1> (from [Shot 1]) is fully referenced.";

    [TestMethod]
    [DataRow("natural_motion", AiVideoModel.ModelKey)]
    [DataRow("fabric_detail", AiVideoModel.ModelKey)]
    [DataRow("brand_focus", AiVideoModel.ModelKey)]
    [DataRow("profile_tracking", AiVideoModel.ModelKey)]
    [DataRow("natural_motion", AiVideoModel.LiteModelKey)]
    [DataRow("fabric_detail", AiVideoModel.LiteModelKey)]
    [DataRow("brand_focus", AiVideoModel.LiteModelKey)]
    [DataRow("profile_tracking", AiVideoModel.LiteModelKey)]
    public void Plan_H3ProductOnModel_SendsFirstFrameAndThreeOrderedSections(string subtemplate, string modelKey)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product, "Lifestyle");
        var result = new VideoStoryboardPlanner().Plan(product, [source], new(Mode: "ai_shot", DurationSeconds: 6,
            AiScenes: [new(MockupId: source.Id, TemplateCode: "lifestyle_in_use", SubtemplateCode: subtemplate,
                DurationSeconds: 6, RightsConfirmed: true, AiVideoModelKey: modelKey)]));

        result.IsSuccess.Should().BeTrue();
        var scene = result.Value.Scenes.Single();
        var trace = scene.AiPromptTrace!;
        var prompt = trace.FinalPrompt;
        prompt.Should().StartWith(FirstFrame + "\n\nintegrated_multimodal_description: [Shot 1] ");
        prompt.Should().EndWith("\n\nnon_diegetic_music: N/A");
        prompt.Split("integrated_multimodal_description:").Should().HaveCount(2);
        prompt.Split("overall_soundscape:").Should().HaveCount(2);
        prompt.Split("non_diegetic_music:").Should().HaveCount(2);
        prompt.Should().NotContain("[Shot 2]").And.NotContain("{{");
        trace.Parts.Where(part => part.IncludedInFinalPrompt).Select(part => part.Key)
            .Should().ContainInOrder("h3_i2va_v1", "h3_visual_description", "template", "product_context",
                "template_direction", "product_guardrails", "h3_soundscape", "h3_music");
        prompt.Should().Be(string.Join("\n\n", trace.Parts.Where(part => part.IncludedInFinalPrompt).Select(part => part.Content)));
        scene.CompiledPrompt.Should().Be(prompt);
        result.Value.AiShots!.Single().Prompt.Should().Be(prompt);
        result.Value.AiShots!.Single().MockupId.Should().Be(source.Id);
        result.Value.AiShots!.Single().ModelKey.Should().Be(modelKey);
    }

    [TestMethod]
    [DataRow(AiVideoModel.ModelKey)]
    [DataRow(AiVideoModel.LiteModelKey)]
    public void Plan_H3NaturalMotion_SnapshotsTheEffectiveSourceControls(string modelKey)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct("tshirt");
        var source = fixture.AddAsset(product, "Lifestyle");
        var result = new VideoStoryboardPlanner().Plan(product, [source], new(Mode: "ai_shot", DurationSeconds: 6,
            AiScenes: [new(MockupId: source.Id, TemplateCode: "lifestyle_in_use", DurationSeconds: 6,
                RightsConfirmed: true, AiVideoModelKey: modelKey)]));

        result.IsSuccess.Should().BeTrue();
        var scene = result.Value.Scenes.Single();
        scene.AiSettings!.CameraAngle.Should().Be("source_view");
        scene.AiSettings.Lighting.Should().Be("source_image");
        scene.CompiledPrompt.Should().Contain("Retain the viewing direction established by the opening image")
            .And.Contain("Preserve the lighting shown in the source image");
    }

    [TestMethod]
    [DataRow("mug")]
    [DataRow("poster")]
    [DataRow("phone_case")]
    public void CompileTrace_H3NaturalMotionWithRigidProduct_DoesNotAddFabricMotion(string productType)
    {
        var prompt = AiVideoPromptCompiler.CompileTrace(AiVideoPromptCompiler.Resolve("lifestyle_in_use")!,
            new(TemplateCode: "lifestyle_in_use", SubtemplateCode: "natural_motion"),
            new(productType, "Lifestyle"), 6, modelKey: AiVideoModel.ModelKey).FinalPrompt;

        prompt.Should().Contain("The product keeps its rigid shape and its established position")
            .And.NotContain("The garment moves naturally with the body");
    }

    [TestMethod]
    [DataRow(AiVideoModel.ModelKey)]
    [DataRow(AiVideoModel.LiteModelKey)]
    public void CompileTrace_H3NaturalMotion_PreservesActionOrderAndUsesSourceLightingAndMeasuredCamera(string modelKey)
    {
        var prompt = CompileNatural(modelKey).FinalPrompt;

        prompt.Should().Contain("takes one short, relaxed step toward the camera with the right foot")
            .And.Contain("gently transfers their weight onto it")
            .And.Contain("a hand already resting in a pocket stays there")
            .And.Contain("The garment moves naturally with the body")
            .And.Contain("The head follows with a small, relaxed turn while the torso maintains its direction")
            .And.Contain("Finish comfortably balanced, looking slightly off-camera")
            .And.Contain("a push-in with small amplitude at slow speed")
            .And.Contain("Retain the viewing direction established by the opening image")
            .And.Contain("Preserve the lighting shown in the source image")
            .And.Contain("Preserve the product's visible fit, construction, colors, artwork, logos, lettering and placement")
            .And.NotContain("Warm natural light")
            .And.NotContain("Perform one short step followed by this small head turn");
        prompt.IndexOf("transfers their weight", StringComparison.Ordinal).Should()
            .BeLessThan(prompt.IndexOf("the model glances", StringComparison.Ordinal));
        prompt.Should().NotContain("unverified-red").And.NotContain("unverified-blue");
    }

    [TestMethod]
    [DataRow(AiVideoModel.ModelKey)]
    [DataRow(AiVideoModel.LiteModelKey)]
    public void CompileTrace_H3WithP1_UsesOnlyTheRequestedActionAndKeepsDisabledDirectionsOut(string modelKey)
    {
        var template = AiVideoPromptCompiler.Resolve("lifestyle_in_use")!;
        var options = new AiVideoSceneOptions(TemplateCode: template.Code, SubtemplateCode: "natural_motion",
            PromptRuleVersion: 1, StartingState: "the adult holds the mug by its handle",
            PrimaryAction: "lift the mug slightly", EndingState: "the mug stays in the same hand",
            ExtraInstructions: "Add confetti.");
        var rules = AiVideoPromptRules.Apply(template, options);

        var trace = AiVideoPromptCompiler.CompileTrace(template, rules.Settings, new("mug", "Lifestyle"), 6,
            sharedInstructions: "Change the clothing.", ruleApplication: rules, modelKey: modelKey);

        trace.RuleVersion.Should().Be(1);
        trace.AppliedRules.Should().Contain("p1-start-action-end");
        trace.FinalPrompt.Should().Contain("begin with the adult holds the mug by its handle")
            .And.Contain("Perform one primary action only: lift the mug slightly")
            .And.Contain("Finish with the mug stays in the same hand")
            .And.NotContain("takes one short, relaxed step")
            .And.NotContain("the model glances")
            .And.NotContain("Add confetti")
            .And.NotContain("Change the clothing");
    }

    [TestMethod]
    [DataRow("lifestyle_in_use", "Lifestyle")]
    [DataRow("cinematic_product_showcase", "Hero")]
    public void CompileTrace_H3Audio_IsSeparatedFromProductPreservation(string code, string sourceRole)
    {
        var template = AiVideoPromptCompiler.Resolve(code)!;
        var trace = AiVideoPromptCompiler.CompileTrace(template, new(TemplateCode: code), new("tshirt", sourceRole), 6,
            modelKey: AiVideoModel.ModelKey);

        var visual = trace.FinalPrompt.Split("\n\noverall_soundscape:")[0];
        visual.Should().NotContain("dialogue").And.NotContain("singing").And.NotContain("music");
        trace.Parts.Single(part => part.Key == "h3_soundscape").Content.Should()
            .Be("overall_soundscape: Quiet ambient sound only. No dialogue, speech, singing or diegetic music.");
        trace.Parts.Single(part => part.Key == "h3_music").Content.Should().Be("non_diegetic_music: N/A");
        trace.Parts.Single(part => part.Key == "product_guardrails").Content.Should()
            .Contain("artwork").And.Contain("watermarks");
    }

    [TestMethod]
    [DataRow("tshirt", "shirt", AiVideoModel.LiteModelKey)]
    [DataRow("hoodie", "hoodie", AiVideoModel.ModelKey)]
    public void CompileTrace_GarmentShowcase_RipplesAFullGarmentThatTurnsSlowlyToTheLastFrame(string productType, string noun, string modelKey)
    {
        var template = AiVideoPromptCompiler.Resolve("cinematic_product_showcase")!;

        // The template's own defaults (a push-in, subject motion none) are what a new scene carries.
        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new(productType, "Hero"), 6, modelKey: modelKey);

        var prompt = trace.FinalPrompt;
        prompt.Should().StartWith(FirstFrame);
        prompt.Should().NotContain("{{").And.NotContain("{0}");
        prompt.Should().Contain($"A soft {noun} made of light, flowing fabric floats upright")
            .And.Contain("Fabric ripple, visible in every frame from the first to the last")
            .And.Contain($"Slow turn, at the same time and in every frame: the {noun} turns around its own vertical centre line")
            .And.Contain("it moves at one slow, constant speed of about 4 degrees per second from the first frame to the last frame, so a longer shot simply turns further")
            // A 6-second shot at 4 degrees a second: the turn is spread over it in quarters and keeps going in the last frame.
            .And.Contain("After 1.5 seconds it has turned about 6 degrees, after 3 seconds about 12 degrees, after 4.5 seconds about 18 degrees, and about 24 degrees by the last frame, where it keeps turning slowly.")
            .And.Contain($"the {noun} never reaches a side view, and its back is never shown");
        // A half turn dominated the ripple and drew the garment flat near the side view: the ripple is the main motion,
        // the turn stops at a three-quarter view, and the garment's volume is named so it is always full.
        var direction = trace.Parts.Single(part => part.Key == "template").Content;
        direction.Should().StartWith($"A soft {noun}")
            .And.Contain($"The {noun} is full and rounded, as in a ghost-mannequin product photo")
            .And.Contain("this ripple is the main motion")
            .And.Contain("A new wave starts about every second, so the fabric is always in motion and looks lively")
            .And.Contain("soft highlights and shadows glide across the front, the sleeves and the hem")
            .And.Contain("The sleeve ends and the hem curl and uncurl softly with each wave")
            .And.Contain("never flatten it");
        // Wind words shook the garment, stillness words kept it rigid, and "chest" drew a body MiniMax blocked.
        direction.Should().NotContain("breeze").And.NotContain("sway").And.NotContain("flutter")
            .And.NotContain("steady").And.NotContain("still").And.NotContain("invisible mannequin")
            .And.NotContain("shallow").And.NotContain("faint").And.NotContain("chest")
            .And.NotContain("half").And.NotContain("final third").And.NotContain("eases to a stop").And.NotContain("{{TURN_TIMELINE}}");
        var templateRule = trace.Parts.Single(part => part.Key == "template_guardrails").Content;
        templateRule.Should().StartWith("Ripple, volume and turn constraint: the fabric keeps rippling in soft, slow, rounded waves in every frame until the last one")
            .And.Contain("it never goes flat, thin, deflated or folded like a sheet")
            .And.Contain("at one constant speed of about 4 degrees per second from the first frame to the last, so how far it turns depends only on the length of the shot; it never pauses or stops before the last frame, never reaches a side view or the back");
        // The rules that would keep the product still, invent no other side, or push the camera in are left out.
        prompt.Should().NotContain("keep the product still")
            .And.NotContain("do not invent a different product side")
            .And.NotContain("selected camera movement is mandatory")
            .And.NotContain("Selected scene controls")
            .And.NotContain("background and lighting may develop");
        trace.Parts.Single(part => part.Key == "source_guardrails").Content.Should().Contain("never repeats or mirrors the front graphic");
        trace.Parts.Single(part => part.Key == "product_guardrails").Content.Should().Contain("artwork")
            // The identity rule states the ripple as part of the shot rather than allowing movement "only when required".
            .And.Contain("The soft fabric ripple described above is part of the shot and continues in every frame")
            .And.NotContain("allowed only when required by the selected action");
    }

    [TestMethod]
    public void CompileTrace_ShowcaseOfAProductNotWorn_KeepsTheCameraMoveShowcase()
    {
        var template = AiVideoPromptCompiler.Resolve("cinematic_product_showcase")!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new("mug", "Hero"), 6, modelKey: AiVideoModel.LiteModelKey);

        trace.FinalPrompt.Should().Contain("premium e-commerce hero shot").And.Contain("Selected scene controls")
            .And.NotContain("Fabric ripple, visible in every frame");
    }

    [TestMethod]
    public void CompileTrace_GarmentShowcaseWithTheSellersOwnPrompt_KeepsTheirWording()
    {
        var template = AiVideoPromptCompiler.Resolve("cinematic_product_showcase")!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults with { CustomPrompt = "Slowly orbit the shirt." },
            new("tshirt", "Hero"), 6, modelKey: AiVideoModel.LiteModelKey);

        trace.FinalPrompt.Should().Contain("Slowly orbit the shirt.").And.NotContain("Fabric ripple, visible in every frame");
    }

    [TestMethod]
    [DataRow("tshirt", "shirt", AiVideoModel.LiteModelKey)]
    [DataRow("hoodie", "hoodie", AiVideoModel.LiteModelKey)]
    [DataRow("tshirt", "shirt", null)]
    public void CompileTrace_MacroDetailOfAGarment_IsAFixedPushInAndRippleShot(string productType, string noun, string? modelKey)
    {
        var template = AiVideoPromptCompiler.Resolve("macro_detail_reveal")!;

        // The template's own defaults (a pan right, subject motion none) are what a new scene carries.
        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new(productType, "Hero"), 6, modelKey: modelKey);

        var prompt = trace.FinalPrompt;
        prompt.Should().NotContain("{{").And.NotContain("{0}");
        prompt.Should().Contain($"A close-up product video of a soft {noun}, filmed in a studio")
            .And.Contain("The opening image is already a close-up of the printed logo and the fabric around it")
            .And.Contain("Fabric ripple, visible in every frame from the first to the last")
            .And.Contain("Camera, at the same time: a push-in with very small amplitude at very slow speed, straight toward the centre of the logo")
            .And.Contain("about 5 percent");
        // The ripple leads, is shown by its visible cues and is never qualified away; the push-in is small, so it stays slow.
        var direction = trace.Parts.Single(part => part.Key == "template").Content;
        direction.IndexOf("Fabric ripple", StringComparison.Ordinal).Should().BeLessThan(direction.IndexOf("Camera, at the same time", StringComparison.Ordinal));
        direction.Should().Contain("soft highlights and shadows glide across the cloth around the logo")
            .And.NotContain("breeze").And.NotContain("sway").And.NotContain("flutter")
            .And.NotContain("steady").And.NotContain("still").And.NotContain("shallow").And.NotContain("faint")
            .And.NotContain("15 percent");
        // The settings would ask for a pan and a still product; neither reaches the prompt.
        prompt.Should().NotContain("Selected scene controls")
            .And.NotContain("Pan the macro camera")
            .And.NotContain("Macro-detail camera direction")
            .And.NotContain("subject motion");
        trace.Parts.Single(part => part.Key == "template_guardrails").Content.Should()
            .StartWith("Detail-shot constraint: the fabric keeps rippling in soft, slow, rounded waves in every frame until the last one")
            .And.Contain("a very small, very slow push-in at one even speed; it never speeds up").And.Contain("no pan, tilt, orbit");
        trace.Parts.Single(part => part.Key == "product_guardrails").Content.Should().Contain("artwork")
            // The identity rule states the ripple as part of the shot rather than allowing movement "only when required".
            .And.Contain("The soft fabric ripple described above is part of the shot and continues in every frame")
            .And.NotContain("allowed only when required by the selected action");
    }

    [TestMethod]
    [DataRow("tshirt", "shirt", AiVideoModel.LiteModelKey)]
    [DataRow("hoodie", "hoodie", AiVideoModel.ModelKey)]
    public void CompileTrace_FabricGlideOfAGarment_IsAFixedCollarArcAndRippleShot(string productType, string noun, string modelKey)
    {
        var template = AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.FabricGlideCode)!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new(productType, "Hero"), 6, modelKey: modelKey);

        var prompt = trace.FinalPrompt;
        prompt.Should().StartWith(FirstFrame);
        prompt.Should().NotContain("{{").And.NotContain("{0}");
        var direction = trace.Parts.Single(part => part.Key == "template").Content;
        direction.Should().StartWith($"A close-up product video of the collar and shoulder of a soft {noun}")
            .And.Contain("the ribbed neckline, the shoulder seam and the plain fabric around them")
            .And.Contain("Camera, the main motion, from the first frame to the last: an arc to the right with small amplitude at slow speed")
            // The curved path: sideways travel along a curve while turning toward the collar to keep it centred.
            .And.Contain("travels slowly to the right along a short, gentle curve around the collar and at the same time turns slightly toward it")
            .And.Contain("so the neckline and the shoulder seam stay near the centre of the frame and in sharp focus")
            .And.Contain("Fabric ripple, light but clearly visible, at the same time and in every frame")
            .And.Contain("A new wave starts about every second, so the fabric is always in motion")
            .And.Contain("the shoulder fabric rises and falls softly");
        direction.IndexOf("Camera, the main motion", StringComparison.Ordinal)
            .Should().BeLessThan(direction.IndexOf("Fabric ripple", StringComparison.Ordinal));
        direction.Should().Contain("while light, clearly visible waves ripple softly through the fabric");
        direction.Should().NotContain("breeze").And.NotContain("sway").And.NotContain("flutter")
            .And.NotContain("steady").And.NotContain("still").And.NotContain("chest").And.NotContain("truck");
        prompt.Should().NotContain("Selected scene controls").And.NotContain("subject motion");
        trace.Parts.Single(part => part.Key == "template_guardrails").Content.Should()
            .StartWith("Collar arc constraint: the camera only arcs slowly to the right along one short, gentle curve around the collar")
            .And.Contain("never circles behind the");
        trace.Parts.Single(part => part.Key == "product_guardrails").Content.Should()
            .Contain("The soft fabric ripple described above is part of the shot and continues in every frame");
    }

    [TestMethod]
    public void CompileTrace_FabricGlideOfAProductNotWorn_KeepsTheSettingsDrivenGlide()
    {
        var template = AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.FabricGlideCode)!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new("mug", "Hero"), 6, modelKey: AiVideoModel.LiteModelKey);

        trace.FinalPrompt.Should().Contain("along a short, gentle curve around one product detail").And.Contain("Selected scene controls")
            .And.NotContain("an arc to the right with small amplitude at slow speed");
    }

    [TestMethod]
    public void CompileTrace_FabricGlideWithTheSellersOwnPrompt_KeepsTheirWording()
    {
        var template = AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.FabricGlideCode)!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults with { CustomPrompt = "Glide down the sleeve." },
            new("tshirt", "Hero"), 6, modelKey: AiVideoModel.LiteModelKey);

        trace.FinalPrompt.Should().Contain("Glide down the sleeve.").And.NotContain("around the collar");
    }

    [TestMethod]
    [DataRow("tshirt", "shirt")]
    [DataRow("hoodie", "hoodie")]
    public void CompileTrace_ReferenceGlideOfAGarment_IsAReferenceShotWithoutTheOpeningFrameHeader(string productType, string noun)
    {
        var template = AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.FabricGlideReferenceCode)!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new(productType, "Hero"), 6, modelKey: AiVideoModel.LiteModelKey);

        var prompt = trace.FinalPrompt;
        AiVideoPromptCompiler.UsesReferenceImage(template.Code).Should().BeTrue();
        // No I2VA line: it would tell the model the reference is frame 0.
        prompt.Should().NotContain(FirstFrame).And.NotContain("<Picture 1>").And.NotContain("opening visual style");
        prompt.Should().StartWith("integrated_multimodal_description: [Shot 1] A new shot of the product shown in reference image 1.");
        prompt.Should().NotContain("{{").And.NotContain("{0}");
        var direction = trace.Parts.Single(part => part.Key == "template").Content;
        direction.Should().StartWith($"Reference image 1 shows the exact {noun} to feature")
            .And.Contain("It is a product photo, not the first frame")
            .And.Contain("any print on the front stays out of the frame or only at its lower edge")
            .And.Contain("Camera, the main motion, from the first frame to the last: an arc to the right with small amplitude at slow speed")
            .And.Contain("Fabric ripple, light but clearly visible, at the same time and in every frame");
        direction.Should().NotContain("The opening image is already").And.NotContain("breeze").And.NotContain("still");
        prompt.Should().NotContain("Selected scene controls");
        trace.Parts.Single(part => part.Key == "source_guardrails").Content.Should()
            .StartWith("Reference constraint: reference image 1 is a product photo of the exact")
            .And.NotContain("Hero-source constraint");
        trace.Parts.Single(part => part.Key == "template_guardrails").Content.Should()
            .StartWith($"Reference collar arc constraint: the {noun} is the one in reference image 1");
        trace.Parts.Should().Contain(part => part.Key == "h3_soundscape");
    }

    [TestMethod]
    [DataRow("tshirt", "shirt")]
    [DataRow("hoodie", "hoodie")]
    public void CompileTrace_ReferenceMacroOfAGarment_IsAReferenceLogoCloseUpWithoutTheOpeningFrameHeader(string productType, string noun)
    {
        var template = AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.MacroDetailReferenceCode)!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new(productType, "Hero"), 6, modelKey: AiVideoModel.LiteModelKey);

        var prompt = trace.FinalPrompt;
        AiVideoPromptCompiler.UsesReferenceImage(template.Code).Should().BeTrue();
        template.RequiresDetail.Should().BeFalse();
        prompt.Should().NotContain(FirstFrame).And.NotContain("<Picture 1>").And.NotContain("opening visual style");
        prompt.Should().StartWith("integrated_multimodal_description: [Shot 1] A new shot of the product shown in reference image 1.");
        prompt.Should().NotContain("{{").And.NotContain("{0}");
        var direction = trace.Parts.Single(part => part.Key == "template").Content;
        direction.Should().StartWith($"Reference image 1 shows the exact {noun} to feature, with its printed logo")
            .And.Contain("match the logo exactly, with the same letters, spelling, shapes, colors and placement on the front")
            .And.Contain("It is a product photo, not the first frame")
            // Opens very close: the logo fills most of the frame's width from the first frame.
            .And.Contain("Opening framing: from the very first frame the camera is already very close to the logo")
            .And.Contain("The whole logo is centred and fills about 85 percent of the frame's width, with only a thin strip of plain fabric at its left and right edges")
            .And.Contain("Fabric ripple, visible in every frame from the first to the last")
            .And.Contain("a push-in with very small amplitude at very slow speed")
            .And.Contain("about 5 percent");
        direction.IndexOf("Fabric ripple", StringComparison.Ordinal)
            .Should().BeLessThan(direction.IndexOf("Camera, at the same time", StringComparison.Ordinal));
        direction.Should().NotContain("The opening image is already").And.NotContain("breeze").And.NotContain("still");
        prompt.Should().NotContain("Selected scene controls").And.NotContain("Macro-detail camera direction");
        trace.Parts.Single(part => part.Key == "source_guardrails").Content.Should()
            .StartWith("Reference constraint: reference image 1 is a product photo of the exact")
            .And.Contain("above all its printed logo, which must match it exactly");
        trace.Parts.Single(part => part.Key == "template_guardrails").Content.Should()
            .StartWith($"Reference logo close-up constraint: the {noun} and its logo are the ones in reference image 1")
            .And.Contain("never redrawn differently, simplified, misspelled, mirrored");
    }

    [TestMethod]
    [DataRow("tshirt", "shirt", 6, "about 6 degrees per second", "about 36 degrees by the last frame")]
    [DataRow("hoodie", "hoodie", 10, "about 6 degrees per second", "about 60 degrees by the last frame")]
    [DataRow("tshirt", "shirt", 15, "about 5 degrees per second", "about 75 degrees by the last frame")]
    public void CompileTrace_ReferenceShowcaseOfAGarment_HoldsTheGarmentInPlaceWhileItRipplesAndTurns(string productType, string noun, int duration,
        string turnSpeed, string turnEnd)
    {
        var template = AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.ShowcaseReferenceCode)!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new(productType, "Hero"), duration, modelKey: AiVideoModel.LiteModelKey);

        var prompt = trace.FinalPrompt;
        AiVideoPromptCompiler.UsesReferenceImage(template.Code).Should().BeTrue();
        prompt.Should().NotContain(FirstFrame).And.NotContain("<Picture 1>");
        prompt.Should().StartWith("integrated_multimodal_description: [Shot 1] A new shot of the product shown in reference image 1.");
        prompt.Should().NotContain("{{").And.NotContain("{0}");
        var direction = trace.Parts.Single(part => part.Key == "template").Content;
        direction.Should().StartWith($"Reference image 1 shows the exact {noun} to feature")
            .And.Contain("match its front graphic exactly, with the same letters, spelling, shapes, colors and placement")
            .And.Contain("It is a product photo, not the first frame")
            .And.Contain($"The {noun} is full and rounded, as in a ghost-mannequin product photo")
            .And.Contain($"In the first frame the whole {noun} faces the camera, centred")
            // The turn is the main motion and has begun at 0 seconds: with the ripple first, the Lite model swayed the
            // whole garment and turned only after a while.
            .And.Contain($"The {noun} is mounted upright on an invisible turntable")
            .And.Contain("the turntable is already turning in the very first frame")
            .And.Contain($"at 0 seconds the {noun} is already turning, with no wait and no slow start")
            .And.Contain($"The whole {noun} turns as one solid piece, like a product fixed to the turntable")
            .And.Contain($"The ripples stay inside the fabric surface, like light moving over satin, and never move the outline of the {noun}")
            .And.Contain(turnSpeed)
            .And.Contain(turnEnd)
            .And.Contain("its back is never shown");
        direction.IndexOf("Turn, from the first frame to the last", StringComparison.Ordinal)
            .Should().BeLessThan(direction.IndexOf("Fabric detail", StringComparison.Ordinal));
        direction.Should().NotContain("floats").And.NotContain("lively");
        direction.Should().NotContain("breeze").And.NotContain("sway").And.NotContain("flutter")
            .And.NotContain("steady").And.NotContain("still").And.NotContain("chest").And.NotContain("half");
        prompt.Should().NotContain("Selected scene controls").And.NotContain("selected camera movement is mandatory");
        trace.Parts.Single(part => part.Key == "source_guardrails").Content.Should()
            .StartWith("Reference constraint: reference image 1 is a product photo of the exact")
            .And.Contain("above all its front graphic, which must match it exactly");
        trace.Parts.Single(part => part.Key == "template_guardrails").Content.Should()
            .StartWith($"Turn and fabric constraint: from the first frame to the last, the whole {noun} turns smoothly at {turnSpeed}")
            .And.Contain("already turning at 0 seconds; the turn never waits, pauses, reverses or speeds up")
            .And.Contain($"The {noun} turns as one solid piece fixed to an invisible turntable")
            .And.NotContain("{{");
        // Even negated, a word for an unwanted motion suggested that motion to the model.
        foreach (var part in new[] { direction, trace.Parts.Single(part => part.Key == "template_guardrails").Content })
            foreach (var word in new[] { "shake", "wobble", "bounce", "vibrate", "jitter", "swing", "sway" })
                part.Should().NotContain(word);
    }

    [TestMethod]
    [DataRow(AiVideoPromptCompiler.FabricGlideReferenceCode)]
    [DataRow(AiVideoPromptCompiler.MacroDetailReferenceCode)]
    [DataRow(AiVideoPromptCompiler.ShowcaseReferenceCode)]
    public void CompileTrace_ReferenceShotWithoutAChosenBackground_IsFilmedInTheWhiteCyclorama(string code)
    {
        var template = AiVideoPromptCompiler.Resolve(code)!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new("tshirt", "Hero", "white", "light grey"), 6,
            modelKey: AiVideoModel.LiteModelKey);

        var prompt = trace.FinalPrompt;
        var white = AiVideoBackgrounds.Default;
        white.Code.Should().Be("white_cyclorama");
        // Both images are named first, so the model never takes the location for the product or the first frame.
        prompt.Should().StartWith("integrated_multimodal_description: [Shot 1] A new shot of the product shown in reference image 1. It is filmed in the location shown in reference image 2; neither image is the opening frame.");
        trace.Parts.Single(part => part.Key == "template").Content.Should()
            .Contain("filmed in the location shown in reference image 2.").And.Contain(white.Setting)
            .And.Contain(white.Lighting);
        var location = trace.Parts.Single(part => part.Key == "background");
        location.Label.Should().Be("Background: White Cyclorama");
        location.Content.Should().StartWith($"Location: reference image 2 shows {white.Location}")
            .And.Contain("It is only the location, not the first frame or a product")
            .And.Contain("film the shirt of reference image 1 in its foreground, without the plain backdrop around it in reference image 1");
        trace.Parts.Single(part => part.Key == "background_guardrails").Content.Should()
            .StartWith($"Location constraint: every frame is in the location of reference image 2, {white.Setting}, never a plain studio backdrop");
        // With two reference images, the product is named by its image rather than as "the approved image".
        trace.Parts.Single(part => part.Key == "product_context").Content.Should()
            .Be("Product: T-shirt, exactly as in reference image 1. Its color is white; if reference image 1 differs, follow reference image 1.");
        // The mock-up's own backdrop and the old studio wording would contradict the location.
        prompt.Should().NotContain("background color").And.NotContain("light grey").And.NotContain("same plain background as the reference image")
            .And.NotContain("The plain studio backdrop and the soft studio lighting").And.NotContain("Soft studio lighting").And.NotContain("{{");
    }

    [TestMethod]
    public void CompileTrace_EveryBackgroundOnEveryReferenceShot_FitsTheLimitAndDescribesItsOwnPlace()
    {
        foreach (var background in AiVideoBackgrounds.All)
        foreach (var code in AiVideoPromptCompiler.ReferenceTemplateCodes)
        foreach (var productType in new[] { "tshirt", "hoodie", "mug" })
        {
            var template = AiVideoPromptCompiler.Resolve(code)!;

            var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new(productType, "Hero", "Heather Military Green", "white"), 15,
                modelKey: AiVideoModel.LiteModelKey, background: background);

            var context = $"{background.Code} on {code} for {productType}";
            trace.FinalPrompt.Length.Should().BeLessThanOrEqualTo(AiVideoPromptCompiler.MaximumPromptCharacters, context);
            trace.FinalPrompt.Should().Contain(background.Location, context).And.Contain(background.Lighting, context)
                .And.NotContain("{{", context);
            trace.Parts.Single(part => part.Key == "background").Label.Should().Be($"Background: {background.Name}");
            if (background.Note is not null) trace.FinalPrompt.Should().Contain(background.Note, context);
            // Next to a garment shot, stillness and wind words made the Lite model freeze or shake the garment.
            foreach (var part in trace.Parts.Where(part => part.Key is "background" or "background_guardrails" or "template"))
                foreach (var word in new[] { "still", "steady", "breeze", "sway", "flutter", "chest", "floats" })
                    part.Content.Should().NotContain(word, $"{context}, part {part.Key}");
        }
    }

    [TestMethod]
    public void CompileTrace_ReferenceShotOfANonGarment_TakesItsLightFromTheBackgroundInsteadOfTheLightingSetting()
    {
        var template = AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.ShowcaseReferenceCode)!;
        var spotlight = AiVideoBackgrounds.Resolve("dark_spotlight_studio")!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new("mug", "Hero"), 6,
            modelKey: AiVideoModel.LiteModelKey, background: spotlight);

        trace.FinalPrompt.Should().Contain(spotlight.Lighting).And.Contain(spotlight.Note)
            .And.NotContain("Soft studio lighting creates gentle highlights");
        trace.Parts.Single(part => part.Key == "background").Content.Should().Contain("film the mug of reference image 1 in its foreground");
    }

    [TestMethod]
    [DataRow("tshirt", "T-shirt", "wearing")]
    [DataRow("tote_bag", "tote bag", "carrying")]
    [DataRow("mug", "mug", "holding")]
    public void CompileTrace_ProductOnModelReference_FilmsTheSamePersonInTheBackgroundFromTheFirstFrame(string productType, string noun, string relation)
    {
        var template = AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.ProductOnModelReferenceCode)!;
        var alley = AiVideoBackgrounds.Resolve("brick_alley")!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new(productType, "Lifestyle", "black", "grey"), 6,
            modelKey: AiVideoModel.LiteModelKey, background: alley);

        var prompt = trace.FinalPrompt;
        template.RequiresLifestyle.Should().BeTrue();
        AiVideoPromptCompiler.RequiresPerson(template.Code).Should().BeTrue();
        AiVideoPromptCompiler.UsesReferenceImage(template.Code).Should().BeTrue();
        prompt.Should().StartWith("integrated_multimodal_description: [Shot 1] A new shot of the person and product shown in reference image 1. It is filmed in the location shown in reference image 2;");
        prompt.Should().NotContain(FirstFrame).And.NotContain("<Picture 1>").And.NotContain("{{").And.NotContain("{0}");
        var direction = trace.Parts.Single(part => part.Key == "template").Content;
        direction.Should().StartWith($"Reference image 1 shows the exact person and {noun} to feature: the same adult, with the same face, hair, skin tone and body, {relation} the exact {noun}")
            .And.Contain($"A natural fashion video of this person in {alley.Setting}")
            // Lite was slow to start when nothing said the motion had begun.
            .And.Contain("From the very first frame the person is already moving and the camera is already pushing in slowly")
            .And.Contain("if reference image 1 does not show the face, the shot is framed the same way and no face is shown")
            .And.Contain("Person, the main motion, starting in the first frame: the person takes one short, relaxed step toward the camera")
            .And.Contain("The person stands on the ground of the location at a natural size, lit by its light")
            .And.Contain(alley.Lighting);
        direction.IndexOf("Person, the main motion", StringComparison.Ordinal)
            .Should().BeLessThan(direction.IndexOf("Camera, at the same time", StringComparison.Ordinal));
        trace.Parts.Single(part => part.Key == "background").Content.Should()
            .Contain("film the person of reference image 1 in its foreground").And.Contain("(no other people,");
        trace.Parts.Single(part => part.Key == "product_guardrails").Content.Should()
            .StartWith("Identity constraint for the entire shot: reference image 1 is the authoritative reference for the person and the product");
        trace.Parts.Single(part => part.Key == "source_guardrails").Content.Should()
            .StartWith($"Reference constraint: reference image 1 is a photo of the exact person and {noun}");
        trace.Parts.Single(part => part.Key == "template_guardrails").Content.Should().StartWith("Natural motion constraint:");
        trace.Parts.Should().NotContain(part => part.Key == "person_guidance" || part.Key == "selected_controls" || part.Key == "scene_guidance");
    }

    [TestMethod]
    [DataRow("fabric_detail", "A close-up fashion detail video of this person", "Camera, the main motion, from the first frame to the last: an arc to the right with small amplitude at slow speed", "Detail arc constraint:")]
    [DataRow("brand_focus", "A brand-focused fashion video of this person", "Person, the main motion, starting in the first frame: the person gently lifts their gaze upward", "Brand focus constraint:")]
    [DataRow("profile_tracking", "A three-quarter angle orbit shot of this person", "Camera, the main motion, from the first frame to the last: an arc to the right with small amplitude at slow speed around the person", "Orbit constraint: only the camera moves around the person.")]
    public void CompileTrace_ProductOnModelReferenceShots_EachOpenWithTheIdentityAndTheirOwnMainMotion(string shot, string opening, string mainMotion, string rule)
    {
        var template = AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.ProductOnModelReferenceCode)!;
        var park = AiVideoBackgrounds.Resolve("park_greenery")!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults with { SubtemplateCode = shot }, new("tshirt", "Lifestyle"), 6,
            modelKey: AiVideoModel.LiteModelKey, background: park);

        trace.FinalPrompt.Should().NotContain("{{").And.NotContain("{0}");
        var direction = trace.Parts.Single(part => part.Key == "template").Content;
        direction.Should().StartWith("Reference image 1 shows the exact person and T-shirt to feature: the same adult")
            .And.Contain($"{opening} in {park.Setting}").And.Contain(mainMotion).And.Contain(park.Lighting);
        // The main motion comes before anything else that moves, and has begun in the first frame.
        direction.Should().Contain("From the very first frame");
        direction.IndexOf(mainMotion, StringComparison.Ordinal).Should().BeLessThan(direction.IndexOf("at the same time", StringComparison.Ordinal));
        trace.Parts.Single(part => part.Key == "template_guardrails").Content.Should().StartWith(rule);
        trace.Parts.Single(part => part.Key == "product_guardrails").Content.Should().StartWith("Identity constraint for the entire shot");
    }

    [TestMethod]
    public void CompileTrace_ProductOnModelReferenceProfileTracking_MovesTheCameraAroundAPersonHoldingTheirPose()
    {
        var template = AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.ProductOnModelReferenceCode)!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults with { SubtemplateCode = "profile_tracking" },
            new("tshirt", "Lifestyle"), 6, modelKey: AiVideoModel.LiteModelKey);

        var direction = trace.Parts.Single(part => part.Key == "template").Content;
        // Asked only for an arc around the person, the model held the camera and turned and walked the person instead.
        direction.Should().Contain("like a photographer walking around a model holding a pose")
            // The model copied the front-on model photo into the first frame until told plainly not to.
            .And.Contain("The first frame is already an angled view, not a front view: reference image 1 shows the person from the front, but the video sees them from their right side at an angle")
            // The opening is described by what the frame shows: degrees alone read as a front view.
            .And.Contain("The person's body faces toward the right edge of the frame, their right shoulder is nearer the camera and their left shoulder farther back, the right sleeve and the right side of the T-shirt are clearly visible")
            // The camera opens on the person's right and arcs right, so more of the same side comes into view.
            .And.Contain("an arc to the right with small amplitude at slow speed around the person, who stays at the centre of the arc, so more and more of their right side comes into view")
            .And.Contain("the location behind them shifts sideways with clear parallax, showing that the camera is moving")
            .And.Contain("View timeline: in the first frame about 35 degrees off the front; halfway through, about 50 degrees; in the last frame about 70 degrees, close to a side profile")
            .And.Contain("the person holds one relaxed, natural standing pose in the same spot for the whole shot, with the feet planted and the body facing the same direction in the room")
            .And.Contain("All of the change in view comes from the camera moving around them");
        direction.IndexOf("Camera, the main motion", StringComparison.Ordinal)
            .Should().BeLessThan(direction.IndexOf("Person, at the same time", StringComparison.Ordinal));
        // A word for the person turning, even negated, and "moves naturally with the body" invited the body to move.
        direction.Should().NotContain("does not turn").And.NotContain("turn to follow").And.NotContain("moves naturally with the body")
            .And.NotContain("left side").And.NotContain("slight three-quarter").And.NotContain("facing the camera");
        trace.Parts.Single(part => part.Key == "template_guardrails").Content.Should()
            .Contain("so the change of view comes from the camera alone").And.NotContain("does not turn");
    }

    [TestMethod]
    public void CompileTrace_ProductOnModelReferenceFabricDetail_FramesBelowTheChinOnThePartTheProductHas()
    {
        var template = AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.ProductOnModelReferenceCode)!;
        string Direction(string productType) => AiVideoPromptCompiler.CompileTrace(template, template.Defaults with { SubtemplateCode = "fabric_detail" },
            new(productType, "Lifestyle"), 6, modelKey: AiVideoModel.LiteModelKey).Parts.Single(part => part.Key == "template").Content;

        Direction("tshirt").Should().Contain("a close-up of the upper part of the T-shirt on the person: the neckline, one shoulder and part of the printed design, framed below the chin so that no face is shown")
            .And.Contain($"Behind the person, the location shows only as {AiVideoBackgrounds.Default.Backdrop}")
            .And.NotContain("stands on the ground");
        Direction("tote_bag").Should().Contain("a close-up of the tote bag on the person's shoulder");
        Direction("mug").Should().Contain("a close-up of the mug in the person's hands");
    }

    [TestMethod]
    public void CompileTrace_EveryProductOnModelReferenceShot_FitsTheLimitInEveryBackground()
    {
        var template = AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.ProductOnModelReferenceCode)!;
        template.Subtemplates!.Select(item => item.Code).Should()
            .Equal("natural_motion", "fabric_detail", "brand_focus", "profile_tracking");

        foreach (var shot in template.Subtemplates!)
        foreach (var background in AiVideoBackgrounds.All)
        foreach (var productType in new[] { "tshirt", "hoodie", "tote_bag", "mug" })
        {
            var trace = AiVideoPromptCompiler.CompileTrace(template, shot.Defaults, new(productType, "Lifestyle", "Heather Military Green", "white"), 15,
                modelKey: AiVideoModel.LiteModelKey, background: background);

            var context = $"{shot.Code} in {background.Code} for {productType}";
            trace.FinalPrompt.Length.Should().BeLessThanOrEqualTo(AiVideoPromptCompiler.MaximumPromptCharacters, context);
            trace.FinalPrompt.Should().NotContain("{{", context).And.NotContain("{0}", context);
            foreach (var word in new[] { "still", "steady", "breeze", "sway", "flutter", "floats" })
                trace.Parts.Single(part => part.Key == "template").Content.Should().NotContain(word, context);
        }
    }

    [TestMethod]
    public void CompileTrace_ProductOnModelReferenceShotInTheSellersOwnWords_KeepsTheirWordsAndThePersonRules()
    {
        var template = AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.ProductOnModelReferenceCode)!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults with { SubtemplateCode = "brand_focus", CustomPrompt = "A slow smile at the camera." },
            new("tshirt", "Lifestyle"), 6, modelKey: AiVideoModel.LiteModelKey);

        trace.Parts.Single(part => part.Key == "template").Content.Should().Be("A slow smile at the camera.");
        trace.Parts.Single(part => part.Key == "product_guardrails").Content.Should().StartWith("Identity constraint for the entire shot");
        trace.Parts.Single(part => part.Key == "template_guardrails").Content.Should().NotStartWith("Brand focus constraint:");
    }

    [TestMethod]
    public void CompileTrace_ProductOnModelOpeningFrame_IsUnchangedBesideTheReferenceVersion()
    {
        var template = AiVideoPromptCompiler.Resolve("lifestyle_in_use")!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new("tshirt", "Lifestyle"), 4,
            modelKey: AiVideoModel.LiteModelKey, background: AiVideoBackgrounds.Resolve("brick_alley"));

        // The opening-frame version is hidden from sellers, but a scene saved with it still plans.
        AiVideoPromptCompiler.OfferedCatalog().Select(item => item.Code).Should()
            .NotContain("lifestyle_in_use").And.Contain(AiVideoPromptCompiler.ProductOnModelReferenceCode);
        trace.FinalPrompt.Should().StartWith(FirstFrame);
        trace.Parts.Should().NotContain(part => part.Key == "background");
    }

    [TestMethod]
    [DataRow("tshirt", "shirt", "white_cyclorama", "as if the lights are off", "the lights switch on, like room lights being turned on")]
    [DataRow("hoodie", "hoodie", "dark_spotlight_studio", "as if the spotlight is off", "the overhead spotlight switches on")]
    [DataRow("mug", "mug", "seaside_boardwalk", "as if the whole place lies in deep shadow", "the full daylight comes up at once")]
    public void CompileTrace_LightsOnReveal_OpensDimTurnsTheLightOnAtOneSecondAndPushesInThroughout(string productType, string noun,
        string backgroundCode, string darkness, string lightsOn)
    {
        var template = AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.LightsOnRevealCode)!;
        var background = AiVideoBackgrounds.Resolve(backgroundCode)!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new(productType, "Hero", "black", "white"), 6,
            modelKey: AiVideoModel.LiteModelKey, background: background);

        var prompt = trace.FinalPrompt;
        AiVideoPromptCompiler.UsesReferenceImage(template.Code).Should().BeTrue();
        AiVideoPromptCompiler.OfferedCatalog().Select(item => item.Code).Should().Contain(AiVideoPromptCompiler.LightsOnRevealCode);
        prompt.Should().StartWith("integrated_multimodal_description: [Shot 1] A new shot of the product shown in reference image 1.")
            .And.NotContain("{{").And.NotContain("{0}").And.NotContain("Selected scene controls");
        var direction = trace.Parts.Single(part => part.Key == "template").Content;
        direction.Should().StartWith($"Reference image 1 shows the exact {noun} to feature")
            .And.Contain($"A lights-on product reveal in {background.Setting}: the shot opens dim, the light comes on at about 1 second, and the camera pushes in slowly the whole time")
            .And.Contain("From the very first frame the camera is already pushing in")
            .And.Contain($"Light timeline: from 0 to 1 second the place is dim, {darkness}")
            .And.Contain($"At about 1 second {lightsOn}")
            .And.Contain("within a quarter of a second the full light of the location returns")
            .And.Contain(background.Lighting)
            .And.Contain("at one even speed through the dark and the light alike");
        // Dim first, then the light, then the camera that runs through both.
        direction.IndexOf("from 0 to 1 second", StringComparison.Ordinal)
            .Should().BeLessThan(direction.IndexOf("At about 1 second", StringComparison.Ordinal));
        (direction.Contains("ghost-mannequin", StringComparison.Ordinal)).Should().Be(productType != "mug");
        trace.Parts.Single(part => part.Key == "source_guardrails").Content.Should()
            .Contain($"In the dim first second the {noun} is the same object, only darker");
        trace.Parts.Single(part => part.Key == "template_guardrails").Content.Should()
            .StartWith("Lights-on constraint: the shot opens dim and the light comes on once, quickly, at about 1 second");
        // No ripple in this shot, so the shared rule names the change of light instead.
        trace.Parts.Single(part => part.Key == "product_guardrails").Content.Should()
            .Contain("the change from dim to full light described above are part of the shot").And.NotContain("ripple");
    }

    [TestMethod]
    [DataRow("tshirt", "shirt")]
    [DataRow("hoodie", "hoodie")]
    public void CompileTrace_FabricOrbit_CirclesTheCameraToTheSideOfAFullRoundedGarment(string productType, string noun)
    {
        var template = AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.FabricOrbitReferenceCode)!;
        var concrete = AiVideoBackgrounds.Resolve("concrete_alcove")!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new(productType, "Hero", "black", "white"), 6,
            modelKey: AiVideoModel.LiteModelKey, background: concrete);

        var prompt = trace.FinalPrompt;
        AiVideoPromptCompiler.UsesReferenceImage(template.Code).Should().BeTrue();
        template.RequiresLifestyle.Should().BeFalse();
        AiVideoPromptCompiler.OfferedCatalog().Select(item => item.Code).Should().Contain(AiVideoPromptCompiler.FabricOrbitReferenceCode);
        prompt.Should().StartWith("integrated_multimodal_description: [Shot 1] A new shot of the product shown in reference image 1.")
            .And.NotContain("{{").And.NotContain("{0}").And.NotContain("Selected scene controls");
        var direction = trace.Parts.Single(part => part.Key == "template").Content;
        direction.Should().StartWith($"Reference image 1 shows the exact {noun} to feature")
            // The goal first: an orbit to the side, not a slide across the front.
            .And.Contain($"An orbit close-up of this {noun} in {concrete.Setting}: the camera circles slowly around the {noun}, from its front to close to its side, so the video shows the {noun}'s profile and its full, three-dimensional shape")
            .And.Contain("From the very first frame the camera is already moving")
            // Visible cues of volume: "full and rounded" alone let the model copy the flat mock-up.
            .And.Contain("with real depth from front to back")
            .And.Contain("The round neck opening shows the inside of the back of the collar, the shoulders curve back, the sleeves are round tubes with open ends")
            .And.Contain($"Opening framing: a close-up of the upper part of the {noun}, seen from the front and a little from the right")
            .And.Contain($"an arc to the right at slow speed, on a curved path around the {noun}, like a camera on a circular track around a product, always aimed at the {noun}")
            .And.Contain("shifts sideways with clear parallax as the camera travels around it")
            .And.Contain("halfway through, a three-quarter view, with the shoulder and sleeve on the right of the frame coming toward the camera, the side seam appearing")
            .And.Contain($"in the last frame about 70 degrees, close to a side view, with the shoulder seam and the sleeve in profile, the rounded side of the {noun} showing its depth")
            .And.Contain("The back is never shown")
            .And.Contain("all of the change in view comes from the camera moving around it")
            .And.Contain("Sharp focus and crisp detail in every frame")
            .And.Contain($"Behind the {noun}, the location shows only as {concrete.Backdrop}")
            .And.Contain(concrete.Lighting);
        // A small arc that kept the same detail size slid across the front.
        direction.Should().NotContain("small amplitude").And.NotContain("detail size");
        direction.IndexOf("Camera, the main motion", StringComparison.Ordinal)
            .Should().BeLessThan(direction.IndexOf("at the same time", StringComparison.Ordinal));
        // No ripple, and no body word: a body drawn inside the garment had MiniMax block a clip.
        direction.Should().NotContain("ripple").And.NotContain("wave").And.NotContain("chest").And.NotContain("body");
        trace.Parts.Single(part => part.Key == "product_guardrails").Content.Should()
            .Contain("the light sliding over the fabric as the angle changes are part of the shot").And.NotContain("ripple");
        trace.Parts.Single(part => part.Key == "source_guardrails").Content.Should()
            .Contain("Do not copy its flat, front-on framing");
        trace.Parts.Single(part => part.Key == "template_guardrails").Content.Should()
            .StartWith($"Orbit constraint: only the camera moves. It circles slowly to the right around the {noun}")
            .And.Contain("stays full, rounded and three-dimensional in every frame, with real depth from front to back");
    }

    [TestMethod]
    public void CompileTrace_FabricOrbitOfANonGarment_KeepsTheCodeOwnedPromptWithTheBackgroundLight()
    {
        var template = AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.FabricOrbitReferenceCode)!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new("mug", "Hero"), 6, modelKey: AiVideoModel.LiteModelKey);

        trace.Parts.Single(part => part.Key == "template").Content.Should()
            .StartWith("Create one continuous 6-second close-up of the upper part of the product shown in reference image 1")
            .And.Contain(AiVideoBackgrounds.Default.Lighting);
    }

    [TestMethod]
    public void CompileTrace_OpeningFrameShot_IgnoresTheBackground()
    {
        var template = AiVideoPromptCompiler.Resolve("cinematic_product_showcase")!;

        var withBackground = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new("tshirt", "Hero"), 6,
            modelKey: AiVideoModel.LiteModelKey, background: AiVideoBackgrounds.Resolve("brick_alley"));
        var without = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new("tshirt", "Hero"), 6,
            modelKey: AiVideoModel.LiteModelKey);

        withBackground.FinalPrompt.Should().Be(without.FinalPrompt);
        withBackground.Parts.Should().NotContain(part => part.Key == "background" || part.Key == "background_guardrails");
    }

    [TestMethod]
    public void OfferedCatalog_OffersTheReferenceShowcaseInPlaceOfTheOpeningFrameOne()
    {
        var offered = AiVideoPromptCompiler.OfferedCatalog();

        offered.Select(item => item.Code).Should()
            .NotContain("cinematic_product_showcase").And.Contain(AiVideoPromptCompiler.ShowcaseReferenceCode);
        offered.Single(item => item.Code == AiVideoPromptCompiler.ShowcaseReferenceCode).Name.Should().Be("Cinematic Product Showcase");
        // A scene already saved with the hidden one still resolves, so it plans and runs as before.
        AiVideoPromptCompiler.Catalog().Select(item => item.Code).Should().Contain("cinematic_product_showcase");
    }

    [TestMethod]
    public void UsesReferenceImage_OnlyTheReferenceTemplates() =>
        new[] { "cinematic_product_showcase", "macro_detail_reveal", AiVideoPromptCompiler.FabricGlideCode, "lifestyle_in_use" }
            .Should().OnlyContain(code => !AiVideoPromptCompiler.UsesReferenceImage(code));

    [TestMethod]
    public void OfferedCatalog_OffersTheReferenceTemplatesUnderTheirPlainNames()
    {
        var offered = AiVideoPromptCompiler.OfferedCatalog();

        offered.Select(item => item.Code).Should().NotContain("macro_detail_reveal").And.NotContain(AiVideoPromptCompiler.FabricGlideCode)
            .And.Contain(AiVideoPromptCompiler.MacroDetailReferenceCode).And.Contain(AiVideoPromptCompiler.FabricGlideReferenceCode);
        offered.Single(item => item.Code == AiVideoPromptCompiler.MacroDetailReferenceCode).Name.Should().Be("Macro Detail Reveal");
        offered.Single(item => item.Code == AiVideoPromptCompiler.FabricGlideReferenceCode).Name.Should().Be("Fabric Glide Detail");
        offered.Single(item => item.Code == AiVideoPromptCompiler.ProductOnModelReferenceCode).Name.Should().Be("Product On Model");
        offered.Should().ContainSingle(item => item.Name == "Product On Model");
        offered.Where(item => item.Code is AiVideoPromptCompiler.MacroDetailReferenceCode or AiVideoPromptCompiler.FabricGlideReferenceCode
                or AiVideoPromptCompiler.ProductOnModelReferenceCode)
            .Should().OnlyContain(item => !item.Name.Contains("Reference") && !item.Description.Contains("Experimental"));
        // Scenes saved with the hidden opening-frame versions still plan.
        AiVideoPromptCompiler.Resolve("macro_detail_reveal").Should().NotBeNull();
        AiVideoPromptCompiler.Resolve(AiVideoPromptCompiler.FabricGlideCode).Should().NotBeNull();
    }

    [TestMethod]
    public void Catalog_OffersFabricGlideDetailForAnyProductImage()
    {
        var glide = AiVideoPromptCompiler.Catalog().Single(item => item.Code == AiVideoPromptCompiler.FabricGlideCode);

        glide.Name.Should().Be("Fabric Glide Detail");
        glide.RequiresDetail.Should().BeFalse();
        glide.RequiresLifestyle.Should().BeFalse();
        glide.Defaults.CameraMovement.Should().Be("orbit_right");
    }

    [TestMethod]
    public void CompileTrace_MacroDetailOfAProductNotWorn_KeepsTheMacroCameraShot()
    {
        var template = AiVideoPromptCompiler.Resolve("macro_detail_reveal")!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults, new("mug", "Hero"), 6, modelKey: AiVideoModel.LiteModelKey);

        trace.FinalPrompt.Should().Contain("photorealistic macro commercial shot").And.Contain("Selected scene controls")
            .And.NotContain("very small amplitude at very slow speed");
    }

    [TestMethod]
    public void CompileTrace_MacroDetailWithTheSellersOwnPrompt_KeepsTheirWording()
    {
        var template = AiVideoPromptCompiler.Resolve("macro_detail_reveal")!;

        var trace = AiVideoPromptCompiler.CompileTrace(template, template.Defaults with { CustomPrompt = "Pan across the logo." },
            new("tshirt", "Hero"), 6, modelKey: AiVideoModel.LiteModelKey);

        trace.FinalPrompt.Should().Contain("Pan across the logo.").And.NotContain("very small amplitude at very slow speed");
    }

    [TestMethod]
    [DataRow(VeoVideoModel.ModelKey)]
    public void CompileTrace_OtherModel_RetainsTheUnformattedDraft(string modelKey)
    {
        var draft = CompileNatural(modelKey: null);
        var other = CompileNatural(modelKey);

        other.FinalPrompt.Should().Be(draft.FinalPrompt);
        other.Parts.Should().BeEquivalentTo(draft.Parts, options => options.WithStrictOrdering());
        other.FinalPrompt.Should().NotContain("integrated_multimodal_description:")
            .And.Contain("starting immediately and continuing in a steady, uninterrupted glide")
            .And.Contain("Warm natural light");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Plan_LiteScene_UsesStructuredFormatAndKeepsEconomyRouting(bool overridePremiumAtScene)
    {
        var fixture = new WorkflowTestData();
        var product = fixture.AddProduct();
        var source = fixture.AddAsset(product);
        var result = new VideoStoryboardPlanner().Plan(product, [source], new(Mode: "ai_shot", DurationSeconds: 6,
            AiVideoModelKey: overridePremiumAtScene ? AiVideoModel.ModelKey : AiVideoModel.LiteModelKey,
            AiScenes: [new(MockupId: source.Id, DurationSeconds: 6,
                AiVideoModelKey: overridePremiumAtScene ? AiVideoModel.LiteModelKey : null)]));

        result.IsSuccess.Should().BeTrue();
        result.Value.Scenes.Single().AiModelKey.Should().Be(AiVideoModel.LiteModelKey);
        result.Value.Scenes.Single().CompiledPrompt.Should().StartWith(FirstFrame)
            .And.Contain("integrated_multimodal_description: [Shot 1]");
        var shot = result.Value.AiShots!.Single();
        shot.ModelKey.Should().Be(AiVideoModel.LiteModelKey);
        shot.Model.Should().Be(AiVideoModel.LiteModelName);
        shot.PricePerSecondUsd.Should().Be(AiVideoModel.LitePricePerSecondUsd);
        result.Value.Scenes.Single().AiPricePerSecondUsd.Should().Be(AiVideoModel.LitePricePerSecondUsd);
    }

    [TestMethod]
    [DataRow(AiVideoModel.ModelKey, 4)]
    [DataRow(AiVideoModel.ModelKey, 6)]
    [DataRow(AiVideoModel.LiteModelKey, 4)]
    [DataRow(AiVideoModel.LiteModelKey, 6)]
    public void CompileTrace_ProfileTracking_UsesSlowBoundedArcAndKeepsOpeningPose(string modelKey, int duration)
    {
        var template = AiVideoPromptCompiler.Resolve("lifestyle_in_use")!;
        var trace = AiVideoPromptCompiler.CompileTrace(template,
            new(TemplateCode: template.Code, SubtemplateCode: "profile_tracking"),
            new("tshirt", "Lifestyle", "unverified-red", "unverified-blue"), duration, modelKey: modelKey);
        var prompt = trace.FinalPrompt;

        prompt.Should().StartWith(FirstFrame).And.EndWith("non_diegetic_music: N/A")
            .And.Contain($"One continuous {duration}-second product-on-model shot")
            .And.Contain("same body orientation, head direction and gaze")
            .And.Contain("Gentle breathing causes small movement in the visible torso and existing fabric folds")
            .And.Contain("The hands keep their original placement")
            .And.Contain("does not walk, step or turn to follow the camera")
            .And.Contain("begins at the viewing direction established by the opening image")
            .And.Contain("arcs around the model toward the right-hand side of the opening image with small amplitude at slow speed")
            .And.Contain("30-40 degrees in total across the entire shot, never more than 40 degrees")
            .And.Contain("glides at an unhurried, even pace, then eases softly to a stop")
            .And.Contain("stop at the side-profile boundary without passing behind the shoulder or revealing the back")
            .And.Contain("If the opening image is already close to profile, shorten the arc")
            .And.Contain("Camera height and distance remain approximately constant")
            .And.Contain("front artwork becomes naturally foreshortened")
            .And.Contain("Never copy the front graphic onto the back")
            .And.Contain("natural occlusion as surfaces turn out of view")
            .And.Contain("Preserve the lighting shown in the source image")
            .And.NotContain("takes one short, relaxed step")
            .And.NotContain("the model glances")
            .And.NotContain("push-in").And.NotContain("large amplitude").And.NotContain("at fast speed")
            .And.NotContain("rear three-quarter").And.NotContain("brisk, steady pace")
            .And.NotContain("perspective and brief occlusion")
            .And.NotContain("Keep the product and any visible design as the visual focus")
            .And.NotContain("unverified-red").And.NotContain("unverified-blue")
            .And.NotContain("{{");
        trace.Parts.Single(part => part.Key == AiVideoPromptCompiler.ProfileOrbitGuardrailKey)
            .IncludedInFinalPrompt.Should().BeTrue();
        var profile = template.Subtemplates!.Single(item => item.Code == "profile_tracking");
        profile.Name.Should().Be("Profile Tracking");
        profile.Description.Should().Contain("slow, smooth, shallow");
        trace.FinalPrompt.Should().Be(string.Join("\n\n", trace.Parts
            .Where(part => part.IncludedInFinalPrompt).Select(part => part.Content)));
    }

    [TestMethod]
    [DataRow(AiVideoModel.ModelKey)]
    [DataRow(AiVideoModel.LiteModelKey)]
    public void CompileTrace_ProfileTrackingWithP1_DoesNotInsertStationaryPoseOrNaturalMotion(string modelKey)
    {
        var template = AiVideoPromptCompiler.Resolve("lifestyle_in_use")!;
        var settings = new AiVideoSceneOptions(TemplateCode: template.Code, SubtemplateCode: "profile_tracking",
            PromptRuleVersion: 1, StartingState: "the person faces forward", PrimaryAction: "turn slowly to the side",
            EndingState: "the person faces sideways");
        var rules = AiVideoPromptRules.Apply(template, settings);

        var trace = AiVideoPromptCompiler.CompileTrace(template, rules.Settings, new("tshirt", "Lifestyle"), 6,
            ruleApplication: rules, modelKey: modelKey);

        trace.FinalPrompt.Should().Contain("Perform one primary action only: turn slowly to the side")
            .And.Contain("Finish with the person faces sideways")
            .And.Contain("arcs around the model toward the right-hand side")
            .And.NotContain("same body orientation, head direction and gaze")
            .And.NotContain("does not walk, step or turn to follow the camera")
            .And.NotContain("takes one short, relaxed step");
        trace.RuleVersion.Should().Be(1);
    }

    [TestMethod]
    [DataRow(AiVideoModel.ModelKey)]
    [DataRow(AiVideoModel.LiteModelKey)]
    public void CompileTrace_CustomProfileTracking_PreservesCatalogDirectionAndDefaults(string modelKey)
    {
        var template = AiVideoPromptCompiler.Resolve("lifestyle_in_use")!;
        template = template with
        {
            Subtemplates = template.Subtemplates!.Select(item => item.Code == "profile_tracking"
                ? item with { BasePrompt = "Approved custom profile: the camera stays still while the person turns. {{PRODUCT_CONTEXT}} {{LIGHTING}}" }
                : item).ToArray()
        };
        var settings = new AiVideoSceneOptions(TemplateCode: template.Code, SubtemplateCode: "profile_tracking");

        var trace = AiVideoPromptCompiler.CompileTrace(template, settings, new("tshirt", "Lifestyle"), 6, modelKey: modelKey);

        trace.FinalPrompt.Should().StartWith(FirstFrame)
            .And.Contain("Approved custom profile: the camera stays still while the person turns")
            .And.NotContain("arcs around the model").And.NotContain("One continuous 6-second");
        trace.Parts.Should().NotContain(part => part.Key == AiVideoPromptCompiler.ProfileOrbitGuardrailKey);
        AiVideoPromptCompiler.ApplyDefaults(template, settings, modelKey).CameraAngle.Should().Be("three_quarter");
    }

    [TestMethod]
    [DataRow(AiVideoModel.ModelKey, "mug")]
    [DataRow(AiVideoModel.LiteModelKey, "phone_case")]
    public void CompileTrace_ProfileTrackingRigidProduct_DoesNotInventGarmentMovement(string modelKey, string productType)
    {
        var trace = AiVideoPromptCompiler.CompileTrace(AiVideoPromptCompiler.Resolve("lifestyle_in_use")!,
            new(TemplateCode: "lifestyle_in_use", SubtemplateCode: "profile_tracking"),
            new(productType, "Lifestyle"), 6, modelKey: modelKey);
        trace.FinalPrompt.Should().Contain("product keeps its rigid shape and established placement")
            .And.NotContain("breathing causes small movement in the visible torso and existing fabric folds");
    }

    [TestMethod]
    [DataRow(AiVideoModel.ModelKey)]
    [DataRow(AiVideoModel.LiteModelKey)]
    public void CompileTrace_H3CustomNaturalMotion_PreservesThePersistedCreativeDirection(string modelKey)
    {
        var template = AiVideoPromptCompiler.Resolve("lifestyle_in_use")!;
        template = template with
        {
            Subtemplates = template.Subtemplates!.Select(item => item.Code == "natural_motion"
                ? item with { BasePrompt = "My approved custom direction: the model slowly raises one hand. {{PRODUCT_CONTEXT}} {{LIGHTING}}" }
                : item).ToArray()
        };

        var prompt = AiVideoPromptCompiler.CompileTrace(template,
            new(TemplateCode: template.Code, SubtemplateCode: "natural_motion"), new("tshirt", "Lifestyle"), 6,
            modelKey: modelKey).FinalPrompt;

        prompt.Should().StartWith(FirstFrame)
            .And.Contain("My approved custom direction: the model slowly raises one hand")
            .And.Contain("Warm natural light")
            .And.NotContain("takes one short, relaxed step");
    }

    [TestMethod]
    [DataRow(AiVideoModel.ModelKey, "brand_focus")]
    [DataRow(AiVideoModel.LiteModelKey, "brand_focus")]
    [DataRow(AiVideoModel.ModelKey, "fabric_detail")]
    [DataRow(AiVideoModel.LiteModelKey, "fabric_detail")]
    [DataRow(AiVideoModel.ModelKey, "profile_tracking")]
    [DataRow(AiVideoModel.LiteModelKey, "profile_tracking")]
    public void CompileTrace_H3FormatOverhead_TrimsOptionalExperienceBeforeExceedingTheLimit(string modelKey, string subtemplate)
    {
        var template = AiVideoPromptCompiler.Resolve("lifestyle_in_use")!;
        var settings = new AiVideoSceneOptions(TemplateCode: template.Code, SubtemplateCode: subtemplate);
        var context = new AiVideoProductContext("tshirt", "Lifestyle");
        var neutral = AiVideoPromptCompiler.CompileTrace(template, settings, context, 6, experiences: []);
        var oneCharacter = new VideoPromptExperience(Guid.NewGuid(), "v1", "x");
        var withOneCharacter = AiVideoPromptCompiler.CompileTrace(template, settings, context, 6, experiences: [oneCharacter]);
        var lessonLength = AiVideoPromptCompiler.MaximumPromptCharacters - neutral.FinalPrompt.Length
            - (withOneCharacter.FinalPrompt.Length - neutral.FinalPrompt.Length - 1);
        var lesson = oneCharacter with { Content = new string('x', lessonLength) };
        var oldFormat = AiVideoPromptCompiler.CompileTrace(template, settings, context, 6, experiences: [lesson]);

        oldFormat.FinalPrompt.Length.Should().Be(AiVideoPromptCompiler.MaximumPromptCharacters);
        oldFormat.RetrievedExperiences.Should().ContainSingle();

        var formatted = AiVideoPromptCompiler.CompileTrace(template, settings, context, 6, experiences: [lesson],
            modelKey: modelKey);

        formatted.FinalPrompt.Length.Should().BeLessThanOrEqualTo(AiVideoPromptCompiler.MaximumPromptCharacters);
        formatted.RetrievedExperiences.Should().BeEmpty();
        formatted.Warnings.Should().ContainSingle().Which.Should().Contain("low-relevance RAG lesson");
        formatted.FinalPrompt.Should().StartWith(FirstFrame).And.EndWith("non_diegetic_music: N/A")
            .And.Contain("Keep the same model and exact product throughout the shot");
        if (subtemplate == "profile_tracking")
            formatted.FinalPrompt.Should().Contain("Never copy the front graphic onto the back");
        formatted.FinalPrompt.Should().Be(string.Join("\n\n", formatted.Parts
            .Where(part => part.IncludedInFinalPrompt).Select(part => part.Content)));
    }

    [TestMethod]
    [DataRow(AiVideoModel.ModelKey, 4)]
    [DataRow(AiVideoModel.LiteModelKey, 6)]
    [DataRow(AiVideoModel.ModelKey, 8)]
    [DataRow(AiVideoModel.LiteModelKey, 4)]
    public void CompileTrace_FabricDetail_DevelopsSameOpeningDetailWithSlowArc(string modelKey, int duration)
    {
        var trace = AiVideoPromptCompiler.CompileTrace(AiVideoPromptCompiler.Resolve("lifestyle_in_use")!,
            new(TemplateCode: "lifestyle_in_use", SubtemplateCode: "fabric_detail"), new("tshirt", "Lifestyle"),
            duration, modelKey: modelKey);

        trace.FinalPrompt.Should().StartWith(FirstFrame)
            .And.Contain($"One continuous {duration}-second product-detail shot")
            .And.Contain("The opening crop establishes one visible product detail")
            .And.Contain("camera arcs around the model toward frame-right with small amplitude at slow speed")
            .And.Contain("ease softly to a stop at a slightly more side-on view of the same detail")
            .And.Contain("same camera height, distance, focal length and detail scale")
            .And.Contain("Restrained background parallax and natural surface foreshortening")
            .And.Contain("Shorten the arc if the opening crop is already tight")
            .And.Contain("Stop before passing behind the shoulder or revealing the back")
            .And.Contain("do not reconstruct parts of the artwork cropped out of the opening image")
            .And.Contain("Gentle breathing causes small movement in the visible torso and existing fabric folds")
            .And.Contain("Keep the original hand placement")
            .And.Contain("Preserve the lighting shown in the source image")
            .And.NotContain("Product:").And.NotContain("takes one short").And.NotContain("shoulders gently lower")
            .And.NotContain("camera pushes in").And.NotContain("slightly larger").And.NotContain("30-40 degrees")
            .And.EndWith("non_diegetic_music: N/A");
        trace.Parts.Single(part => part.Key == AiVideoPromptCompiler.FabricDetailGuardrailKey)
            .Content.Should().Contain("Do not switch to another detail")
            .And.Contain("No push-in, zoom, pull-back, full orbit or focus pull");
        trace.FinalPrompt.Length.Should().BeLessThanOrEqualTo(AiVideoPromptCompiler.MaximumPromptCharacters);
    }

    [TestMethod]
    [DataRow(AiVideoModel.ModelKey, 6)]
    [DataRow(AiVideoModel.LiteModelKey, 4)]
    [DataRow(AiVideoModel.ModelKey, 8)]
    public void CompileTrace_BrandFocus_CombinesNaturalUpwardGazeWithSlowPushIn(string modelKey, int duration)
    {
        var trace = AiVideoPromptCompiler.CompileTrace(AiVideoPromptCompiler.Resolve("lifestyle_in_use")!,
            new(TemplateCode: "lifestyle_in_use", SubtemplateCode: "brand_focus"), new("hoodie", "Lifestyle"),
            duration, modelKey: modelKey);

        trace.FinalPrompt.Should().StartWith(FirstFrame)
            .And.Contain($"One continuous {duration}-second brand-focused")
            .And.Contain("The same hoodie remains on the same model")
            .And.Contain("If no branding is visible, the existing silhouette, colors and construction")
            .And.Contain("camera pushes in with small amplitude at slow speed")
            .And.Contain("gently lifts their gaze upward, then follows with a small, relaxed lift of the chin")
            .And.Contain("Settle into the gently raised gaze and continue with natural breathing")
            .And.Contain("If the opening gaze is already raised, use only a slight comfortable adjustment")
            .And.Contain("Keep the head and face in frame when visible in the opening image")
            .And.Contain("Do not crop tighter onto the logo alone")
            .And.Contain("At the same time, from the opening frame the camera pushes in")
            .And.Contain("Finish with the model and existing design or unbranded product sharing the composition")
            .And.Contain("Preserve the lighting shown in the source image")
            .And.NotContain("Product:").And.NotContain("takes one short").And.NotContain("model glances")
            .And.EndWith("non_diegetic_music: N/A");
        trace.Parts.Single(part => part.Key == AiVideoPromptCompiler.BrandFocusGuardrailKey)
            .Content.Should().Contain("Do not invent branding, complete hidden design areas")
            .And.Contain("gently lifts their gaze upward")
            .And.Contain("a small, relaxed lift of the chin");
    }

    [TestMethod]
    [DataRow("fabric_detail", AiVideoModel.ModelKey)]
    [DataRow("fabric_detail", AiVideoModel.LiteModelKey)]
    [DataRow("brand_focus", AiVideoModel.ModelKey)]
    [DataRow("brand_focus", AiVideoModel.LiteModelKey)]
    public void CompileTrace_DetailOrBrandWithP1_PreservesExplicitActionWithoutDefaultBodyMotion(string subtemplate, string modelKey)
    {
        var template = AiVideoPromptCompiler.Resolve("lifestyle_in_use")!;
        var settings = new AiVideoSceneOptions(TemplateCode: template.Code, SubtemplateCode: subtemplate,
            PromptRuleVersion: 1, StartingState: "the hand rests beside the product",
            PrimaryAction: "raise the free hand once", EndingState: "the free hand remains raised");
        var rules = AiVideoPromptRules.Apply(template, settings);

        var trace = AiVideoPromptCompiler.CompileTrace(template, rules.Settings, new("tshirt", "Lifestyle"), 6,
            ruleApplication: rules, modelKey: modelKey);

        trace.FinalPrompt.Should().Contain("Perform one primary action only: raise the free hand once")
            .And.Contain("Finish with the free hand remains raised")
            .And.NotContain("Keep the original hand placement").And.NotContain("No deliberate gestures")
            .And.NotContain("shoulders gently lower").And.NotContain("No steps, deliberate body turns")
            .And.NotContain("gently lifts their gaze upward").And.NotContain("a small, relaxed lift of the chin");
        trace.FinalPrompt.Should().Contain(subtemplate == "fabric_detail"
            ? "camera arcs around the model toward frame-right with small amplitude at slow speed"
            : "camera pushes in with small amplitude at slow speed");
    }

    [TestMethod]
    [DataRow("fabric_detail", AiVideoModel.ModelKey)]
    [DataRow("fabric_detail", AiVideoModel.LiteModelKey)]
    [DataRow("brand_focus", AiVideoModel.ModelKey)]
    [DataRow("brand_focus", AiVideoModel.LiteModelKey)]
    public void CompileTrace_CustomDetailOrBrand_PreservesCatalogDirection(string subtemplate, string modelKey)
    {
        var template = AiVideoPromptCompiler.Resolve("lifestyle_in_use")!;
        template = template with { Subtemplates = template.Subtemplates!.Select(item => item.Code == subtemplate
            ? item with { BasePrompt = "Approved custom direction: hold the camera still. {{PRODUCT_CONTEXT}} {{LIGHTING}}" }
            : item).ToArray() };

        var trace = AiVideoPromptCompiler.CompileTrace(template,
            new(TemplateCode: template.Code, SubtemplateCode: subtemplate), new("mug", "Lifestyle"), 6, modelKey: modelKey);

        trace.FinalPrompt.Should().Contain("Approved custom direction: hold the camera still")
            .And.NotContain("camera pushes in");
        trace.Parts.Should().NotContain(part => part.Key == AiVideoPromptCompiler.FabricDetailGuardrailKey ||
            part.Key == AiVideoPromptCompiler.BrandFocusGuardrailKey);
    }

    [TestMethod]
    [DataRow("fabric_detail", AiVideoModel.ModelKey, "mug")]
    [DataRow("fabric_detail", AiVideoModel.LiteModelKey, "phone_case")]
    [DataRow("brand_focus", AiVideoModel.ModelKey, "poster")]
    [DataRow("brand_focus", AiVideoModel.LiteModelKey, "mug")]
    public void CompileTrace_DetailOrBrandRigidProduct_DoesNotInventFabricMotion(string subtemplate, string modelKey, string productType)
    {
        var trace = AiVideoPromptCompiler.CompileTrace(AiVideoPromptCompiler.Resolve("lifestyle_in_use")!,
            new(TemplateCode: "lifestyle_in_use", SubtemplateCode: subtemplate), new(productType, "Lifestyle"),
            6, modelKey: modelKey);

        trace.FinalPrompt.Should().Contain("product keeps its rigid shape")
            .And.NotContain("existing fabric folds").And.NotContain("forming small folds where the fabric bends");
    }

    [TestMethod]
    [DataRow("fabric_detail", AiVideoModel.ModelKey)]
    [DataRow("brand_focus", AiVideoModel.LiteModelKey)]
    public void CompileTrace_DetailOrBrandWithCustomCameraDefault_PreservesSelectedCamera(string subtemplate, string modelKey)
    {
        var template = AiVideoPromptCompiler.Resolve("lifestyle_in_use")!;
        template = template with { Subtemplates = template.Subtemplates!.Select(item => item.Code == subtemplate
            ? item with { Defaults = item.Defaults with { CameraMovement = "locked" } } : item).ToArray() };

        var trace = AiVideoPromptCompiler.CompileTrace(template,
            new(TemplateCode: template.Code, SubtemplateCode: subtemplate), new("tshirt", "Lifestyle"), 6, modelKey: modelKey);

        trace.FinalPrompt.Should().Contain("a locked-off camera").And.NotContain("camera pushes in");
        trace.Parts.Should().NotContain(part => part.Key == AiVideoPromptCompiler.FabricDetailGuardrailKey ||
            part.Key == AiVideoPromptCompiler.BrandFocusGuardrailKey);
    }

    private static AiPromptTrace CompileNatural(string? modelKey = AiVideoModel.ModelKey) =>
        AiVideoPromptCompiler.CompileTrace(AiVideoPromptCompiler.Resolve("lifestyle_in_use")!,
            new(TemplateCode: "lifestyle_in_use", SubtemplateCode: "natural_motion"),
            new("tshirt", "Lifestyle", "unverified-red", "unverified-blue"), 6, modelKey: modelKey);
}
