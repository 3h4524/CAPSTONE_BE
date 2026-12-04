using System.Text.Json;
using APCS.Domain.Entities;

namespace APCS.Application.Features.Workflows;

/// <summary>Persistable prompt and control schema for one AI video scene template.</summary>
public sealed record AiVideoTemplateDefinition(
    string Code,
    string Name,
    string Description,
    int PromptVersion,
    string BasePrompt,
    bool RequiresLifestyle,
    bool RequiresDetail,
    IReadOnlyDictionary<string, string[]> AllowedSettings,
    AiVideoSceneOptions Defaults,
    string? CommonPrompt = null,
    IReadOnlyList<AiVideoSubtemplateDefinition>? Subtemplates = null,
    string? DefaultSubtemplateCode = null);

/// <summary>A concrete prompt and default shot setup within a broader AI video template.</summary>
public sealed record AiVideoSubtemplateDefinition(
    string Code,
    string Name,
    string Description,
    string BasePrompt,
    AiVideoSceneOptions Defaults,
    string? StartFramePrompt = null);

/// <summary>Structured product and approved-source metadata used only while compiling AI Scene prompts.</summary>
internal sealed record AiVideoProductContext(
    string ProductType,
    string SourceRole,
    string? GarmentColor = null,
    string? BackgroundColor = null);

/// <summary>Normalized P1 settings and the rule text added to one prompt.</summary>
internal sealed record AiPromptRuleApplication(AiVideoSceneOptions Settings, int? Version,
    IReadOnlyList<string> AppliedRules, IReadOnlyList<string> Warnings, string? Guidance, string? PrimaryAction);

internal static class AiVideoPromptRules
{
    internal const int CurrentVersion = 1;

    internal static bool IsRequested(AiVideoSceneOptions options) => options.PromptRuleVersion.HasValue;

    internal static bool Supports(AiVideoTemplateDefinition template) =>
        template.Code == "lifestyle_in_use";

    internal static AiPromptRuleApplication Apply(AiVideoTemplateDefinition template, AiVideoSceneOptions settings)
    {
        if (!IsRequested(settings))
            return new(settings, null, [], [], null, null);

        var defaults = AiVideoPromptCompiler.ResolveDefaults(template, settings.SubtemplateCode);
        var normalized = settings with
        {
            Framing = defaults.Framing,
            CameraAngle = defaults.CameraAngle,
            CameraMovement = defaults.CameraMovement,
            SubjectMotion = defaults.SubjectMotion,
            MotionIntensity = defaults.MotionIntensity,
            Lighting = defaults.Lighting,
            ExtraInstructions = null
        };
        var startingState = CleanRequired(settings.StartingState!);
        var action = CleanRequired(settings.PrimaryAction!);
        var endingState = CleanRequired(settings.EndingState!);
        var guidance = $"P1 action plan: begin with {startingState}. Perform one primary action only: {action}. Finish with {endingState}. " +
            "Continue the person-product relationship already established by the approved opening image; do not invent a pickup, handoff, wardrobe change, product swap, or extra action. Keep camera movement restrained so it supports the action and does not replace it.";
        return new(normalized, CurrentVersion,
            ["p1-template-default-controls", "p1-start-action-end", "p1-one-primary-action", "p1-person-product-continuity"],
            ["P1 prompt rules use the template defaults; advanced camera, lighting, motion, shared, and custom-direction values are not applied."],
            guidance, action);
    }

    private static string CleanRequired(string value) =>
        new string(value.Trim().Where(character => !char.IsControl(character)).ToArray());
}

/// <summary>Builds a provider prompt from a versioned template and validated scene settings.</summary>
public static class AiVideoPromptCompiler
{
    // Keep prompt-template testing deterministic. Re-enable this only when advanced scene controls
    // are ready to be evaluated again in the UI and paid-generation path together.
    internal static bool AdvancedControlsEnabled => false;
    /// <summary>Matches MiniMax's 7,000-character request limit while retaining required preservation rules.</summary>
    internal const int MaximumPromptCharacters = 7_000;
    /// <summary>The longest wording a seller may give a scene's template prompt, leaving room for the rules after it.</summary>
    public const int MaximumCustomPromptCharacters = 2_000;
    internal const string ProfileOrbitGuardrailKey = "profile_orbit_guardrails";
    internal const string FabricDetailGuardrailKey = "fabric_detail_guardrails";
    internal const string BrandFocusGuardrailKey = "brand_focus_guardrails";
    private const string MiniMaxH3FabricDetailPrompt = "One continuous {{DURATION}}-second product-detail shot develops from the approved opening image. {{PRODUCT_CONTEXT}} The opening crop establishes one visible product detail; follow that same region as the shot develops, retaining its existing texture, construction and any visible print edges or lettering. {{DETAIL_MOTION}} Starting from {{CAMERA_ANGLE}}, the camera arcs around the model toward frame-right with small amplitude at slow speed. Begin gently, glide along one short, shallow curve, then ease softly to a stop at a slightly more side-on view of the same detail. Keep approximately the same camera height, distance, focal length and detail scale, with the lens aimed at the same product region throughout. Restrained background parallax and natural surface foreshortening make the arc visible. Shorten the arc if the opening crop is already tight or the detail nears the frame edge. Stop before passing behind the shoulder or revealing the back. Keep the existing visible detail within the frame and in focus; do not reconstruct parts of the artwork cropped out of the opening image. No push-in, zoom, pull-back, focus pull or switch to another detail. {{LIGHTING}} Preserve the source setting and natural shadows.";
    private const string MiniMaxH3BrandFocusPrompt = "One continuous {{DURATION}}-second brand-focused product-on-model shot develops from the approved opening image. {{PRODUCT_CONTEXT}} Frame the model and product together, with the existing visible artwork, lettering or logo as the composition anchor. If no branding is visible, the existing silhouette, colors and construction remain the visual focus instead. {{BRAND_MOTION}} At the same time, from the opening frame the camera pushes in with small amplitude at slow speed, maintaining {{CAMERA_ANGLE}}. The shallow approach develops smoothly across the shot and eases to a stop while the model's visible expression and the same design remain clear. Keep the head and face in frame when visible in the opening image, together with the opening design area; shorten the approach whenever needed to retain both. Do not crop tighter onto the logo alone, rack focus between the face and design, or reveal a face absent from the opening crop. Finish with the model and existing design or unbranded product sharing the composition. {{LIGHTING}} Preserve the source setting and natural shadows.";
    private const string FabricDetailGuardrail = "Detail continuity and camera-path constraint: follow only the same product detail established by the opening crop. The camera arcs around the model toward frame-right with small amplitude at slow speed, keeping approximately the same height, distance, focal length and detail scale. Use a stabilized shallow curve with gentle starts and stops; shorten it to keep the visible detail within the frame and stop before passing behind the shoulder or revealing the back. No push-in, zoom, pull-back, full orbit or focus pull. Allow natural perspective and foreshortening while keeping the existing detail in focus. Do not switch to another detail, invent stitching or material features, or reconstruct hidden, cropped-out or unreadable print and lettering. Existing artwork stays attached to the same surface with its content and placement unchanged. The model keeps the opening body orientation unless an explicit P1 action plan requires otherwise; P1 takes precedence over default body actions. Retain realistic product motion and the source lighting and setting.";
    private const string BrandFocusGuardrail = "Brand visibility constraint: keep the design area visible in the opening image within the frame and in focus during a shallow, slow push-in from the source viewing direction, without orbiting or turning it into a macro texture shot. Preserve existing artwork, logo geometry, lettering, colors and placement on the same product surface, allowing natural folds and perspective. Do not invent branding, complete hidden design areas, repair or transcribe unreadable lettering, or flatten or redraw the product to face the lens. If no branding is visible, retain the existing silhouette, colors and construction as the focus. The explicit P1 action plan takes precedence over default body actions; preserve source lighting and setting.";
    private const string BrandFocusPerformanceGuardrail = "The model gently lifts their gaze upward, then follows with a small, relaxed lift of the chin and settles looking slightly above the lens. Keep this one natural upward-looking action within a comfortable range, without tilting the head far back, walking or turning the torso. The torso keeps its opening orientation and the hands keep their original placement. Keep the head and face in frame when already visible, together with the existing design; do not push into a logo-only crop or invent a face outside the opening image.";
    /// <summary>
    /// Cinematic Product Showcase for a garment mock-up opened directly (no studio keyframe): the camera is locked off while
    /// lively soft waves ripple through the fabric of a full, rounded garment that turns gently and continuously at one slow
    /// speed (<see cref="ShowcaseTurnDegreesPerSecond"/>), so a longer shot turns further. Written out in full, without setting placeholders, for the Lite model, which needs the main
    /// motion first and plain, visible cues:
    /// <list type="bullet">
    /// <item>The ripple comes first and is described by what the eye sees (moving highlights and shadows, the hem and sleeve
    /// ends curling and uncurling), not by its cause: wind words (breeze, flutter, sway) made the model shake the whole
    /// garment.</item>
    /// <item>No stillness words sit next to the garment ("stays steady", "the air is still", "shallow", "faint"): the Lite
    /// model read them literally and kept the garment rigid.</item>
    /// <item>The turn stops well before the side view: a half turn to the back dominated the ripple, and near the side view
    /// the model drew the garment flat, like a cut-out sheet.</item>
    /// <item>The turn is continuous at a fixed speed, with a timeline in seconds (<see cref="TurnTimeline"/>): told to turn
    /// 30 degrees and ease to a stop, the model finished the turn in the first seconds and held the garment still for the
    /// rest. At the speed chosen even the longest shot stays short of the side view.</item>
    /// <item>The garment's volume is named with the product-photo term "ghost mannequin" (full, rounded, hollow), so it is
    /// not sometimes puffed and sometimes flat; "chest" is avoided, since a body drawn inside the garment had MiniMax block
    /// a clip as sensitive output.</item>
    /// </list>
    /// {0} is the garment noun ("shirt", "hoodie").
    /// </summary>
    private const string GarmentTurnShowcasePrompt = """
        A soft {0} made of light, flowing fabric floats upright in the middle of a plain studio. The {0} is full and rounded, as in a ghost-mannequin product photo: its front, shoulders and sleeves hold a puffed, three-dimensional shape, and the inside is hollow and empty. The fabric ripples in slow, soft waves during the whole shot, and this ripple is the main motion; at the same time the {0} turns slowly and continuously to one side, from the first frame to the last. The camera stays locked off.

        Fabric ripple, visible in every frame from the first to the last: soft, rounded waves roll through the {0} from its left edge to its right edge, one wave after another, like silk floating in slow motion. A new wave starts about every second, so the fabric is always in motion and looks lively. Each wave lifts the fabric and lets it settle again, so soft highlights and shadows glide across the front, the sleeves and the hem. The sleeve ends and the hem curl and uncurl softly with each wave. The waves travel over the surface of the full, rounded {0} and never flatten it. They are smooth and continuous, never fast or jerky.

        Slow turn, at the same time and in every frame: the {0} turns around its own vertical centre line like a product on a very slow turntable, with its left side coming toward the camera. The turn is gentle and never pauses or stops: it moves at one slow, constant speed of about 4 degrees per second from the first frame to the last frame, so a longer shot simply turns further. {{TURN_TIMELINE}} The front and its graphic face the camera the whole time; the {0} never reaches a side view, and its back is never shown. It stays in the centre of the frame.

        The front graphic moves with the fabric waves and keeps its exact shape, colors and letters.

        Locked-off camera: no zoom, pan, tilt or reframing. The plain studio backdrop and the soft studio lighting stay the same. No cuts, no second {0}, no hanger, no person, no body and no hands.
        """;
    /// <summary>
    /// Macro Detail Reveal on a garment: the scene opens zoomed in on the logo and the fabric around it (see
    /// <see cref="AiOpeningCrop.ForDetailShot"/>), soft waves ripple through the fabric and the camera creeps toward the
    /// logo. Written for the Lite model like <see cref="GarmentTurnShowcasePrompt"/>: the ripple first, described by its
    /// visible cues, then a very small, very slow push-in (about 5 percent; a larger target made the model zoom too fast),
    /// so no scene setting changes the shot. {0} is the garment noun ("shirt", "hoodie").
    /// </summary>
    private const string MacroDetailShotPrompt = """
        A close-up product video of a soft {0}, filmed in a studio. The opening image is already a close-up of the printed logo and the fabric around it. The fabric ripples in slow, soft waves during the whole shot while the camera creeps toward the logo very slowly.

        Fabric ripple, visible in every frame from the first to the last: soft, rounded waves roll across the fabric from the left side of the frame to the right side, one wave after another, like silk floating in slow motion. Each wave gently lifts the fabric and lets it settle again, so soft highlights and shadows glide across the cloth around the logo. The logo is printed on this fabric and moves softly with it, keeping its exact shape, colors and letters. The waves are slow, smooth and continuous, never fast or jerky.

        Camera, at the same time: a push-in with very small amplitude at very slow speed, straight toward the centre of the logo. The camera moves so slowly that the change is hard to notice from one second to the next; by the last frame the logo is only a little bigger, about 5 percent. It keeps the same direction and height, with no pan, tilt, shake or change of focus. If no logo is visible, it moves toward the centre of the frame.

        The shot stays on this same part of the {0}, with no cut, no pull-back and no other part of the {0}. The fabric weave and stitching look real and sharp, and the logo stays in sharp focus. Soft studio lighting stays the same. No person and no hands.
        """;
    private const string MacroDetailGuardrail = "Detail-shot constraint: the fabric keeps rippling in soft, slow, rounded waves in every frame until the last one. The waves come from the fabric itself, without wind gusts, flapping, shaking or vibration. The camera only creeps straight toward the logo with a very small, very slow push-in at one even speed; it never speeds up, and there is no pan, tilt, orbit, roll, pull-back, rack focus, camera shake or cut. The logo keeps every visible letter, line, color and edge exactly as in the opening image and bends only with the fabric beneath it; it is never redrawn, mirrored, duplicated, moved or completed beyond the opening image. Do not invent stitching, labels, text or material features that the opening image does not show.";
    /// <summary>The code of the Fabric Glide Detail template.</summary>
    public const string FabricGlideCode = "fabric_glide_detail";

    /// <summary>
    /// The code of the Fabric Glide Detail template sellers choose: the collar arc, made by reference-to-video from the whole
    /// approved image instead of a cropped opening frame (the opening-frame version, <see cref="FabricGlideCode"/>, is hidden).
    /// </summary>
    public const string FabricGlideReferenceCode = "fabric_glide_reference";

    /// <summary>
    /// The code of the Macro Detail Reveal template sellers choose: the logo close-up, made by reference-to-video from the
    /// whole approved image instead of a cropped opening frame (the opening-frame <c>macro_detail_reveal</c> is hidden).
    /// </summary>
    public const string MacroDetailReferenceCode = "macro_detail_reference";

    /// <summary>
    /// The code of the Cinematic Product Showcase template sellers choose: the ripple-and-slow-turn showcase, made by
    /// reference-to-video from the whole approved image instead of the mock-up as its opening frame (the opening-frame
    /// <c>cinematic_product_showcase</c> is hidden).
    /// </summary>
    public const string ShowcaseReferenceCode = "cinematic_showcase_reference";


    /// <summary>
    /// The code of the Product On Model template sellers choose: the four Product On Model shots (Natural Motion,
    /// Fabric Detail Close-Up, Brand Focus, Profile Tracking), made by reference-to-video from the whole model photo and
    /// filmed in the video's background (the opening-frame <c>lifestyle_in_use</c> is hidden).
    /// </summary>
    public const string ProductOnModelReferenceCode = "product_on_model_reference";

    /// <summary>
    /// The opening of every Product On Model (Reference) shot. With no opening frame the model draws the person too, so it
    /// says first who and what reference image 1 shows: the same adult and the exact product and its design. Each shot then
    /// gives the opening framing the photo gave, and keeps out a face the photo does not show. The shots are written for
    /// the Lite model, which follows the first motion it reads and was slow to start when nothing said the motion had
    /// begun: the main motion comes first, already under way in the first frame. {0} is the product type ("T-shirt",
    /// "tote bag"); {{RELATION}} is how the person has it ("wearing", "holding").
    /// </summary>
    private const string OnModelReferenceIntro = "Reference image 1 shows the exact person and {0} to feature: the same adult, with the same face, hair, skin tone and body, {{RELATION}} the exact {0} with the same color, fit and printed design, matching its letters, spelling, shapes, colors and placement exactly. It is a photo, not the first frame: the video is a new shot of this same person, filmed in the location shown in reference image 2.";

    /// <summary>
    /// The ending of the shots that show the person standing: placed on the location's ground, at a natural size, in its
    /// light, so the cut-out photo is not pasted in.
    /// </summary>
    private const string OnModelReferenceOnGround = "The person stands on the ground of the location at a natural size, lit by its light, with a soft natural shadow where they stand. {{BACKGROUND_LIGHTING}} The location behind the person stays the same. One continuous shot, with no cuts and no other people.";

    /// <summary>The ending of the detail close-up, where the location shows only as a soft backdrop behind the fabric.</summary>
    private const string OnModelReferenceCloseUpEnd = "Behind the person, the location shows only as {{BACKGROUND_BACKDROP}}. {{BACKGROUND_LIGHTING}} The light stays the same. One continuous shot, with no cuts and no other people.";

    /// <summary>Natural Motion: one relaxed step toward the camera, then a small glance to the right, while the camera pushes in.</summary>
    private const string OnModelReferenceNaturalMotion = """
        A natural fashion video of this person in {{BACKGROUND_SETTING}}. From the very first frame the person is already moving and the camera is already pushing in slowly. Opening framing: an eye-level medium shot of the person standing in the foreground of the location, centred and facing the camera in the same pose and outfit as in reference image 1, with the {0} and its design clearly visible. The head is in frame when reference image 1 shows it; if reference image 1 does not show the face, the shot is framed the same way and no face is shown.

        Person, the main motion, starting in the first frame: the person takes one short, relaxed step toward the camera with the right foot and shifts their weight onto it, and the hips, torso and shoulders follow the step naturally. Then the person glances toward the right side of the frame with a small, relaxed turn of the head while the torso keeps its direction, and finishes comfortably balanced, looking slightly off-camera, breathing gently. The hands keep the placement they have in reference image 1. {{PRODUCT_MOTION}} The movement is soft and unhurried: one step and one glance.

        Camera, at the same time: a push-in with small amplitude at slow speed at eye level, from the first frame to the last; the head, when shown, and the {0}'s design stay in frame.
        """;

    /// <summary>
    /// Fabric Detail Close-Up: a close-up of one part of the product on the person, framed below the chin, while the camera
    /// arcs slowly to the right around it. The opening-frame version opens on a crop of the upper garment; here the prompt
    /// composes that close-up itself ({{DETAIL_AREA}}), and framing below the chin keeps the face, which the model would
    /// redraw, out of the shot.
    /// </summary>
    private const string OnModelReferenceFabricDetail = """
        A close-up fashion detail video of this person in {{BACKGROUND_SETTING}}. From the very first frame the camera is already moving. Opening framing: a close-up of {{DETAIL_AREA}}, framed below the chin so that no face is shown, close enough that the fabric texture, seams and print edges are sharp and clearly visible.

        Camera, the main motion, from the first frame to the last: an arc to the right with small amplitude at slow speed. The camera travels slowly to the right along a short, gentle curve around the person and turns slightly toward the detail, so the same part of the {0} stays near the centre of the frame and in sharp focus, with soft, natural parallax against the location behind. It keeps the same height, distance and detail size, moves at one even speed, and stops before passing behind the shoulder.

        Person, at the same time: the person keeps the pose of reference image 1 and breathes gently, so the fabric moves a little with the body; the hands keep their placement. {{PRODUCT_MOTION}}
        """;

    /// <summary>
    /// Brand Focus: a medium close-up with the design and the head in frame together, the person lifting their gaze and
    /// chin once while the camera pushes in slowly.
    /// </summary>
    private const string OnModelReferenceBrandFocus = """
        A brand-focused fashion video of this person in {{BACKGROUND_SETTING}}. From the very first frame the person is already moving and the camera is already pushing in slowly. Opening framing: an eye-level medium close-up of the person facing the camera in the same pose and outfit as in reference image 1, with the {0}'s printed design centred and clearly readable. The head is in frame when reference image 1 shows it; if reference image 1 does not show the face, the shot is framed the same way and no face is shown.

        Person, the main motion, starting in the first frame: the person gently lifts their gaze upward, then follows with a small, relaxed lift of the chin, and settles looking slightly above the lens, breathing gently. The shoulders stay relaxed, the torso keeps its direction and the hands keep the placement they have in reference image 1. {{PRODUCT_MOTION}} The movement is soft and unhurried: one upward glance.

        Camera, at the same time: a push-in with small amplitude at slow speed at eye level, from the first frame to the last. The head, when shown, and the {0}'s design stay in frame together, and the shot never closes in on the design alone.
        """;

    /// <summary>
    /// Profile Tracking: an orbit shot that opens on an angled three-quarter view of the person's right side (about 35
    /// degrees off the front) and arcs slowly to the right to about 70 degrees, close to a side profile, while the person
    /// holds one natural standing pose. Three things kept the opening a front view:
    /// <list type="bullet">
    /// <item>The model copies the composition of reference image 1, a front-on model photo, into the first frame unless
    /// told plainly that the video does not: the first sentence says the first frame is an angled view, not a front view.</item>
    /// <item>An angle in degrees alone ("a slight three-quarter angle, about 20 degrees") read as a front view: the opening
    /// is described by what the frame shows (the nearer shoulder, the body facing the frame's edge, the visible sleeve and
    /// side, the design narrowed by perspective).</item>
    /// <item>The side and the arc must agree: the camera opens to the person's right and arcs to the right, so more of the
    /// same side comes into view. Opening on the left and arcing right brought the camera back to the front.</item>
    /// </list>
    /// Who moves is named with a picture the model knows (a photographer walking around a model holding a pose) and the
    /// visible proof of a moving camera (the location shifting sideways with parallax); asked only for "an arc around the
    /// person", the model held the camera and turned and walked the person instead. The product's own motion is left out:
    /// "moves naturally with the body" invited the body to move.
    /// </summary>
    private const string OnModelReferenceProfileTracking = """
        A three-quarter angle orbit shot of this person in {{BACKGROUND_SETTING}}. The first frame is already an angled view, not a front view: reference image 1 shows the person from the front, but the video sees them from their right side at an angle, and the camera slowly circles further to the right around them, like a photographer walking around a model holding a pose. From the very first frame the camera is already moving.

        Opening framing, an angled three-quarter view: an eye-level medium shot with the camera about 35 degrees off to the person's right. The person's body faces toward the right edge of the frame, their right shoulder is nearer the camera and their left shoulder farther back, the right sleeve and the right side of the {0} are clearly visible, and the front design is seen at an angle, a little narrowed by perspective. The person stands centred in the foreground of the location, in the same outfit as in reference image 1, looking ahead in the direction their body faces. The head is in frame when reference image 1 shows it; if reference image 1 does not show the face, the shot is framed the same way and no face is shown.

        Camera, the main motion, from the first frame to the last: an arc to the right with small amplitude at slow speed around the person, who stays at the centre of the arc, so more and more of their right side comes into view. The camera glides at one even pace along a curved path at the same height and distance, keeping the person centred at the same size, and the location behind them shifts sideways with clear parallax, showing that the camera is moving. View timeline: in the first frame about 35 degrees off the front; halfway through, about 50 degrees; in the last frame about 70 degrees, close to a side profile of the person and the {0}, with the back never shown.

        Person, at the same time: the person holds one relaxed, natural standing pose in the same spot for the whole shot, with the feet planted and the body facing the same direction in the room, breathing gently with a calm expression; the hands keep the placement they have in reference image 1. All of the change in view comes from the camera moving around them. The {0} keeps its shape, with only small natural folds. As the view moves around, the front design turns further away with the {0} in natural perspective, keeping its content and placement, and the right side of the {0} shows no copy of it.
        """;

    /// <summary>The shared identity rule of Product On Model (Reference), in place of the product-only one: it keeps the person too.</summary>
    private const string OnModelReferenceIdentityGuardrail = "Identity constraint for the entire shot: reference image 1 is the authoritative reference for the person and the product. Keep the same person in every frame, with the same face, hair, skin tone, body and outfit, and the exact {0} with its fit, construction, colors and every visible letter, line and placement of its printed design, changing only through natural folds, perspective and brief occlusion by the body. Keep anatomy and hands realistic. Do not redraw, replace, duplicate or reinterpret the product or its design, and do not add text or watermarks. Create one continuous shot without cuts, dissolves or sudden reframing.";
    private const string OnModelReferenceSourceGuardrail = "Reference constraint: reference image 1 is a photo of the exact person and {0}, not a frame of the video. Use it for the person's identity (face, hair, skin tone, body and outfit) and for the {0}'s color, fit and printed design, which must match it exactly. The plain backdrop, floor and shadows around the person in reference image 1 are not used: the location is the one in reference image 2.";
    private const string OnModelReferenceGuardrail = "Natural motion constraint: the person begins the one short step toward the camera in the first frame, then makes the one small glance to the right and finishes balanced, at a soft, unhurried pace, with no further steps, turns, gestures across the {0} or posing. The camera pushes in slowly at eye level from the first frame to the last, with no orbit, pan or jump in framing. The {0}'s design stays visible and on the same place of the {0}, and the face stays that of the same person.";
    private const string OnModelReferenceFabricDetailGuardrail = "Detail arc constraint: the shot stays a close-up of the same part of the {0}, framed below the chin, from the first frame to the last, and the camera only arcs slowly to the right at one even speed, keeping its height, distance and detail size, with no zoom, cut or switch to another detail. Visible print keeps its exact letters, shapes and colors, and no stitching, label or print appears that reference image 1 does not show.";
    private const string OnModelReferenceBrandFocusGuardrail = "Brand focus constraint: the person makes the one upward glance and small chin lift and settles, with no steps, body turns or gestures across the {0}. The camera only pushes in slowly at eye level from the first frame to the last, keeping the head, when shown, and the {0}'s design in frame together, with no orbit or close-up of the design alone. The design keeps its exact letters, shapes, colors and placement.";
    private const string OnModelReferenceProfileTrackingGuardrail = "Orbit constraint: only the camera moves around the person. The first frame is already an angled three-quarter view of the person's right side, about 35 degrees off the front, never a front view; the camera arcs slowly to the right at one even pace from the first frame to the last, to about 70 degrees, close to a side profile and never behind the person. The person keeps the same spot, the same body direction in the room and one relaxed, natural pose for the whole shot, with the feet planted and only gentle breathing, so the change of view comes from the camera alone. The front design keeps its content and placement as it turns away with the {0}, and the side of the {0} shows no copy of it.";

    /// <summary>A Product On Model (Reference) shot's direction and rule, by subtemplate (Natural Motion when none is chosen).</summary>
    private static (string Body, string Ending, string Guardrail) OnModelReferenceShot(string? subtemplateCode) => subtemplateCode switch
    {
        "fabric_detail" => (OnModelReferenceFabricDetail, OnModelReferenceCloseUpEnd, OnModelReferenceFabricDetailGuardrail),
        "brand_focus" => (OnModelReferenceBrandFocus, OnModelReferenceOnGround, OnModelReferenceBrandFocusGuardrail),
        "profile_tracking" => (OnModelReferenceProfileTracking, OnModelReferenceOnGround, OnModelReferenceProfileTrackingGuardrail),
        _ => (OnModelReferenceNaturalMotion, OnModelReferenceOnGround, OnModelReferenceGuardrail)
    };

    /// <summary>The part of the product the detail close-up shows, framed below the chin. {0} is the product type.</summary>
    private static string OnModelDetailArea(string productType) => productType switch
    {
        "T-shirt" or "hoodie" => "the upper part of the {0} on the person: the neckline, one shoulder and part of the printed design",
        "tote bag" => "the {0} on the person's shoulder: the strap, the top edge and part of the printed design",
        "cap" => "the {0} on the person's head: the brim, the front panel and its design, with the eyes just below",
        _ => "the {0} in the person's hands, with part of its printed design"
    };

    /// <summary>
    /// The code of the Lights On Reveal template: the product opens dim in the video's background, the light comes on at
    /// about 1 second, and the camera pushes in from the first frame, made by reference-to-video from the whole mock-up.
    /// Unlike the retired dark-to-light Signature Product Reveal, the place it reveals is given (the background image), so
    /// the model does not invent one around a white mock-up.
    /// </summary>
    public const string LightsOnRevealCode = "lights_on_reveal";

    /// <summary>
    /// Lights On Reveal: written for the Lite model, which follows a timeline in seconds better than a described
    /// development. The first paragraph names the three parts of the shot (dim, the light coming on at about 1 second, the
    /// push-in throughout), the light timeline gives the dim first second (the product a dark outline, so it does not open
    /// in full light), the switch-on as one quick moment (not a slow fade, which would blur the reveal) and the full light
    /// held to the last frame, and the push-in runs at one even speed through the dark and the light alike, so it neither
    /// waits for the light nor speeds up after it. How the light comes on depends on the place
    /// (<see cref="LightsOnMoment"/>). {0} is what the product is called; {{PRODUCT_FORM}} how it stands.
    /// </summary>
    private const string LightsOnRevealPrompt = """
        Reference image 1 shows the exact {0} to feature: match its color, material, shape and construction, and match its printed design exactly, with the same letters, spelling, shapes, colors and placement. It is a product photo, not the first frame: the video is a new shot of that same {0}, filmed in the location shown in reference image 2.

        A lights-on product reveal in {{BACKGROUND_SETTING}}: the shot opens dim, the light comes on at about 1 second, and the camera pushes in slowly the whole time. {{PRODUCT_FORM}} The {0} faces the camera, centred, with its design toward the lens, and holds its place for the whole shot. From the very first frame the camera is already pushing in.

        Light timeline: from 0 to 1 second the place is dim, {{DARKNESS}}: only a faint, soft glow shows the dark outline of the {0} and the shapes of the location, and the colors are muted and dark. At about 1 second {{LIGHTS_ON}}: within a quarter of a second the full light of the location returns and reveals the {0}'s true colors and design clearly. {{BACKGROUND_LIGHTING}} From then to the last frame the light stays bright and unchanged.

        Camera, from the first frame to the last: a push-in with small amplitude at slow speed, straight toward the centre of the {0} at eye level, at one even speed through the dark and the light alike, so the {0} is about 15 percent bigger by the last frame and remains fully in frame. No pan, tilt, orbit or shake.

        No cuts, no second {0}, no hanger, no visible stand, no person and no hands.
        """;
    private const string LightsOnRevealSourceGuardrail = "Reference constraint: reference image 1 is a product photo of the exact {0}, not a frame of the video. Use it for the product's identity: its color, material, shape, construction and above all its printed design, which must match it exactly in every letter, spelling, line, shape, color and in its placement. In the dim first second the {0} is the same object, only darker.";
    private const string LightsOnRevealGuardrail = "Lights-on constraint: the shot opens dim and the light comes on once, quickly, at about 1 second, then stays bright and unchanged to the last frame, with no second change of light, flicker or slow fade. The camera pushes in slowly and evenly from the first frame to the last, straight toward the {0}, which holds its place, centred and fully in frame. Once the light is on, the {0} and its design are exactly those of reference image 1. No morphing, duplicate product, hanger, stand, person or hands.";
    /// <summary>The shared product rule's material sentence for Lights On Reveal, which has a change of light and no ripple.</summary>
    private const string LightsOnMaterialRule = "Natural perspective, soft fabric folds and the change from dim to full light described above are part of the shot;";

    /// <summary>How the product stands in Lights On Reveal: a garment full and rounded on an invisible stand, else upright.</summary>
    private static string LightsOnProductForm(string? garmentNoun) => garmentNoun is null
        ? "The {0} stands upright in the foreground on an invisible stand."
        : "The {0} stands upright in the foreground on an invisible stand, full and rounded as in a ghost-mannequin product photo: its front, shoulders and sleeves hold a puffed, three-dimensional shape, and the inside is hollow and empty.";

    /// <summary>
    /// How the place is dim and how its light comes on: an indoor place's lights switch on (the dark studio's spotlight),
    /// while an outdoor place, which has no lights to switch on, comes out of deep shadow into its full daylight.
    /// </summary>
    private static (string Darkness, string LightsOn) LightsOnMoment(AiVideoBackgroundDefinition location) => location switch
    {
        { Code: "dark_spotlight_studio" } => ("as if the spotlight is off", "the overhead spotlight switches on"),
        { Category: "outdoor" } => ("as if the whole place lies in deep shadow", "the full daylight comes up at once, as if the shadow lifts off the whole place"),
        _ => ("as if the lights are off", "the lights switch on, like room lights being turned on")
    };

    /// <summary>
    /// The code of the Fabric Orbit Close-Up template: a close-up of the upper part of a garment on an invisible stand
    /// while the camera circles slowly around it from the front to close to a side view, showing its profile and its full,
    /// three-dimensional shape, made by reference-to-video from the whole mock-up and filmed in the video's background.
    /// </summary>
    public const string FabricOrbitReferenceCode = "fabric_orbit_reference";

    /// <summary>
    /// Fabric Orbit Close-Up on a garment. Written first as Product On Model (Reference)'s Fabric Detail Close-Up without
    /// the model ("an arc to the right with small amplitude", the same detail size, the detail kept centred), the camera
    /// slid sideways across a flat front: a person's body gave that close-up its depth, and a front-on mock-up gave none.
    /// So the prompt now:
    /// <list type="bullet">
    /// <item>names the goal first: the camera circles from the front to close to a side view, to show the garment's profile
    /// and its full, three-dimensional shape;</item>
    /// <item>gives the garment's volume a paragraph of visible cues (depth from front to back, the inside of the back of
    /// the collar through the round neck opening, shoulders curving back, sleeves as round tubes, light falling off around
    /// the curved sides), since "full and rounded" alone let the model copy the flat mock-up;</item>
    /// <item>describes a real orbit (a curved path around the garment, like a camera on a circular track around a product,
    /// always aimed at it, with parallax behind) and a view timeline told by what the frame shows (the front a little
    /// from the right; a three-quarter view with the near shoulder and sleeve coming forward and the side seam appearing;
    /// about 70 degrees, the shoulder and sleeve in profile and the rounded side), ending short of the back.</item>
    /// </list>
    /// No ripple: without an opening frame, a rippling garment shook as a whole; the light sliding over the curved fabric
    /// gives it life. "Chest" and any body are avoided: a body drawn inside the garment had MiniMax block a clip. {0} is
    /// the garment noun ("shirt", "hoodie").
    /// </summary>
    private const string FabricOrbitReferencePrompt = """
        Reference image 1 shows the exact {0} to feature: match its color, fabric, ribbed neckline, shoulder seams, sleeves and construction, and match its printed design exactly, with the same letters, spelling, shapes, colors and placement. It is a product photo, not the first frame: the video is a new close-up of that same {0}, filmed in the location shown in reference image 2.

        An orbit close-up of this {0} in {{BACKGROUND_SETTING}}: the camera circles slowly around the {0}, from its front to close to its side, so the video shows the {0}'s profile and its full, three-dimensional shape. From the very first frame the camera is already moving.

        The {0} stands upright on an invisible stand, full and rounded as in a ghost-mannequin product photo, with real depth from front to back. The round neck opening shows the inside of the back of the collar, the shoulders curve back, the sleeves are round tubes with open ends, and the light falls off softly around its curved sides. The inside is hollow and empty.

        Opening framing: a close-up of the upper part of the {0}, seen from the front and a little from the right: the neckline, the shoulder and sleeve on the right of the frame and the top of the printed design, close enough that the fabric texture, seams and print edges are sharp.

        Camera, the main motion, from the first frame to the last: an arc to the right at slow speed, on a curved path around the {0}, like a camera on a circular track around a product, always aimed at the {0}. It keeps the same height and distance and moves at one even speed, and the location behind the {0} shifts sideways with clear parallax as the camera travels around it. View timeline: in the first frame the front, seen a little from the right; halfway through, a three-quarter view, with the shoulder and sleeve on the right of the frame coming toward the camera, the side seam appearing and the front design narrowing in perspective; in the last frame about 70 degrees, close to a side view, with the shoulder seam and the sleeve in profile, the rounded side of the {0} showing its depth from front to back, and the front design seen at a steep angle at the left of the frame. The back is never shown.

        The {0}, at the same time: it holds its place, its rounded shape and the same direction in the room on the invisible stand; all of the change in view comes from the camera moving around it, and its folds catch the light as highlights and shadows slide over the curved fabric. Sharp focus and crisp detail in every frame: the fabric weave, the rib knit of the collar, the stitching and the print edges are sharp and clearly visible. The printed design keeps its exact shape, colors and letters, and the newly seen side is plain fabric with no copy of it.

        Behind the {0}, the location shows only as {{BACKGROUND_BACKDROP}}. {{BACKGROUND_LIGHTING}} The light stays the same. One continuous shot, with no cuts, no zoom, no second {0}, no hanger, no visible stand, no mannequin, no person and no hands.
        """;
    private const string FabricOrbitReferenceSourceGuardrail = "Reference constraint: reference image 1 is a product photo of the exact {0}, not a frame of the video. Use it for the product's identity: its color, fabric, neckline, seams, construction and above all its printed design, which must match it exactly in every letter, spelling, line, shape, color and in its placement. Do not copy its flat, front-on framing; the video is a close-up of the upper part of the {0} seen from a camera that circles to its side.";
    private const string FabricOrbitReferenceGuardrail = "Orbit constraint: only the camera moves. It circles slowly to the right around the {0} on a curved path at one even speed from the first frame to the last, from the front to about 70 degrees, close to a side view, and never shows the back, so the shoulder, the sleeve and the side of the {0} come forward. The {0} holds its place and direction in the room and stays full, rounded and three-dimensional in every frame, with real depth from front to back, like a ghost-mannequin product photo; it never goes flat, thin or like a cut-out sheet. The framing stays a close-up of the upper part, with no zoom or cut. Visible print keeps its exact letters, shapes and colors, and no print, label or text appears on the side that reference image 1 does not show.";
    /// <summary>The shared product rule's material sentence for Fabric Orbit Close-Up, which has no ripple.</summary>
    private const string FabricOrbitMaterialRule = "Natural perspective, soft fabric folds and the light sliding over the fabric as the angle changes are part of the shot;";

    /// <summary>The templates whose scenes send their approved image as a reference and are filmed in the video's background.</summary>
    public static readonly IReadOnlyList<string> ReferenceTemplateCodes =
        [ShowcaseReferenceCode, FabricGlideReferenceCode, FabricOrbitReferenceCode, MacroDetailReferenceCode, ProductOnModelReferenceCode,
            LightsOnRevealCode];

    /// <summary>Whether a template's scenes send their approved image as a reference instead of the opening frame.</summary>
    public static bool UsesReferenceImage(string? templateCode) =>
        templateCode is FabricGlideReferenceCode or MacroDetailReferenceCode or ShowcaseReferenceCode or ProductOnModelReferenceCode or
            LightsOnRevealCode or FabricOrbitReferenceCode;

    /// <summary>
    /// The reference Cinematic Product Showcase on a garment: a full, rounded garment that turns on an invisible turntable
    /// from the first frame, with a fine ripple inside the fabric surface, made from the whole mock-up as a reference image.
    /// The model draws every frame, the first included, so the prompt says first what the reference is and that the front
    /// graphic must match it exactly. Written for the Lite model, which follows the first motion it reads:
    /// <list type="bullet">
    /// <item>The turn comes first and is the main motion. With the ripple first ("waves roll", "lifts the cloth"), the
    /// model swayed the whole garment and only began to turn after a while.</item>
    /// <item>The turn has already begun at 0 seconds ("already turning in the very first frame", "no wait and no slow
    /// start"): a still opening framing and a timeline from the first quarter gave the model a slow start.</item>
    /// <item>The garment is fixed to the turntable and turns as one solid piece, so the whole of it moves only by turning.
    /// The ripple is a surface detail, seen as light moving over satin, and never moves the outline.</item>
    /// <item>No list of unwanted motions ("shake", "wobble", "sway"): each such word, even negated, suggested that motion
    /// to the model. Stillness words ("still", "steady") are avoided too: they froze the ripple.</item>
    /// </list>
    /// The turn is faster than the opening-frame showcase's (<see cref="ReferenceShowcaseTurnSpeed"/>). {0} is the garment
    /// noun ("shirt", "hoodie").
    /// </summary>
    private const string ShowcaseReferencePrompt = """
        Reference image 1 shows the exact {0} to feature: match its color, fabric, shape, neckline and sleeves, and match its front graphic exactly, with the same letters, spelling, shapes, colors and placement. It is a product photo, not the first frame: the video is a new shot of that same {0}, filmed in the location shown in reference image 2.

        A product turntable shot. The {0} is mounted upright on an invisible turntable in the foreground of {{BACKGROUND_SETTING}}, and the turntable is already turning in the very first frame. The {0} turns smoothly and continuously around its own vertical centre line, with its left side coming toward the camera, and this turn is the main motion of the video. The camera stays locked off.

        Turn, from the first frame to the last: at 0 seconds the {0} is already turning, with no wait and no slow start. It turns at one smooth, constant speed of about {{REFERENCE_TURN_SPEED}} degrees per second and never pauses, so a longer shot turns further. {{REFERENCE_TURN_TIMELINE}} The whole {0} turns as one solid piece, like a product fixed to the turntable: its outline, collar, shoulders and hem turn together and keep the same height, size and centre. The front and its graphic face the camera the whole time; the {0} never reaches a side view, and its back is never shown.

        The {0} is full and rounded, as in a ghost-mannequin product photo: its front, shoulders and sleeves hold a puffed, three-dimensional shape, and the inside is hollow and empty. In the first frame the whole {0} faces the camera, centred, with some of the location visible around it, and its front graphic is clearly visible.

        Fabric detail, in every frame while it turns: fine, smooth ripples glide slowly across the surface of the fabric, so soft highlights and shadows slide over the front, the sleeves and the hem. The ripples stay inside the fabric surface, like light moving over satin, and never move the outline of the {0}. The front graphic moves with these ripples and keeps the exact shape, colors and letters it has in the reference image.

        Locked-off camera: no zoom, pan, tilt or reframing. {{BACKGROUND_LIGHTING}} The location behind the {0} and its light stay the same. No cuts, no second {0}, no hanger, no visible turntable or stand, no mannequin, no person, no body and no hands.
        """;
    private const string ShowcaseReferenceGuardrail = "Turn and fabric constraint: from the first frame to the last, the whole {0} turns smoothly at about {{REFERENCE_TURN_SPEED}} degrees per second toward a three-quarter view, already turning at 0 seconds; the turn never waits, pauses, reverses or speeds up, and never reaches a side view or the back. The {0} turns as one solid piece fixed to an invisible turntable, keeping its outline, height, size and centre; apart from the turn, the only motion is the fine ripple inside the fabric surface, in every frame until the last one. The {0} stays full, rounded and three-dimensional in every frame, like a ghost-mannequin product photo; it never goes flat, thin, deflated or folded like a sheet, and no turntable, stand, mannequin, body or skin is visible. The camera stays locked off. The {0} and its front graphic are the ones in reference image 1, with exactly the same letters, shapes and colors; the graphic bends only with the fabric and is never redrawn, copied or mirrored. No morphing, melting, duplicate garment, hanger, person or hands.";

    /// <summary>
    /// How fast the reference showcase turns: faster than the opening-frame showcase (whose turn read as slow there), but
    /// capped at <see cref="ReferenceShowcaseMaximumTurn"/> degrees in all so the longest shot stays short of the side view.
    /// </summary>
    internal const double ReferenceShowcaseTurnDegreesPerSecond = 6;

    /// <summary>The most the reference showcase turns in one shot: 75 degrees, still short of the side view.</summary>
    internal const double ReferenceShowcaseMaximumTurn = 75;

    /// <summary>The reference showcase's turn speed for a shot of <paramref name="durationSeconds"/>.</summary>
    internal static double ReferenceShowcaseTurnSpeed(int durationSeconds) =>
        Math.Min(ReferenceShowcaseTurnDegreesPerSecond, ReferenceShowcaseMaximumTurn / Math.Max(1, durationSeconds));

    private const string ShowcaseReferenceSourceGuardrail = "Reference constraint: reference image 1 is a product photo of the exact {0}, not a frame of the video. Use it for the product's identity: its color, fabric, shape, construction and above all its front graphic, which must match it exactly in every letter, spelling, line, shape, color and in its placement. The slow turn shows only a little of the {0}'s left side, which is plain fabric of the same color with no print, logo, label or text; the front graphic is never copied, mirrored or moved onto it.";

    /// <summary>
    /// Macro Detail Reveal (Reference) on a garment: the ripple-and-push-in close-up of <see cref="MacroDetailShotPrompt"/>,
    /// made from the whole mock-up as a reference image. The model redraws the logo instead of keeping an opening frame's
    /// pixels, so the prompt says first what the reference is and that the logo must match it exactly, then composes the
    /// close-up since there is no opening crop to follow: very close from the first frame, the whole logo centred and filling
    /// about 85 percent of the frame's width (with only "a little fabric around it" the model opened too wide), which the
    /// 5 percent push-in keeps inside the frame.
    /// {0} is the garment noun ("shirt", "hoodie").
    /// </summary>
    private const string MacroDetailReferencePrompt = """
        Reference image 1 shows the exact {0} to feature, with its printed logo: match the {0}'s color and fabric, and match the logo exactly, with the same letters, spelling, shapes, colors and placement on the front. It is a product photo, not the first frame: the video is a new close-up of that same {0}, filmed in the location shown in reference image 2.

        A close-up product video of the printed logo on the front of this soft {0}, filmed in {{BACKGROUND_SETTING}}. Opening framing: from the very first frame the camera is already very close to the logo. The whole logo is centred and fills about 85 percent of the frame's width, with only a thin strip of plain fabric at its left and right edges, so the fabric weave and the edges of the print are sharp and clearly visible. The fabric ripples in slow, soft waves during the whole shot while the camera creeps even closer to the logo very slowly.

        Fabric ripple, visible in every frame from the first to the last: soft, rounded waves roll across the fabric from the left side of the frame to the right side, one wave after another, like silk floating in slow motion. A new wave starts about every second, so the fabric is always in motion. Each wave gently lifts the fabric and lets it settle again, so soft highlights and shadows glide across the cloth around the logo. The logo is printed on this fabric and moves softly with it, keeping its exact shape, colors and letters. The waves are slow, smooth and continuous, never fast or jerky.

        Camera, at the same time: a push-in with very small amplitude at very slow speed, straight toward the centre of the logo. The camera moves so slowly that the change is hard to notice from one second to the next; by the last frame the logo is only a little bigger, about 5 percent. It keeps the same direction and height, with no pan, tilt, shake or change of focus.

        The shot stays on the logo, with no cut, no pull-back and no other part of the {0}. The fabric weave and stitching look real and sharp, and the logo stays in sharp focus. {{BACKGROUND_LIGHTING}} The light stays the same. No person and no hands.
        """;
    private const string MacroDetailReferenceSourceGuardrail = "Reference constraint: reference image 1 is a product photo of the exact {0}, not a frame of the video. Use it for the product's identity: its color, fabric, construction and above all its printed logo, which must match it exactly in every letter, spelling, line, shape, color and in its placement on the front. Do not copy its framing or its full view of the {0}; the video stays a close-up of the logo.";
    private const string MacroDetailReferenceGuardrail = "Reference logo close-up constraint: the {0} and its logo are the ones in reference image 1. The logo keeps exactly the same letters, spelling, shapes, lines and colors as in the reference image and bends only with the fabric beneath it; it is never redrawn differently, simplified, misspelled, mirrored, duplicated, moved or added to, and no other print, label or text appears. The fabric keeps rippling in soft, slow, rounded waves in every frame until the last one, without wind gusts, flapping, shaking or vibration. The shot opens very close, the logo filling about 85 percent of the frame's width, and the camera only creeps straight toward the logo with a very small, very slow push-in at one even speed; it never speeds up, and there is no pan, tilt, orbit, roll, pull-back, rack focus, camera shake or cut. The whole logo stays inside the frame and in focus.";

    /// <summary>
    /// Fabric Glide Detail (Reference) on a garment: the collar arc of <see cref="FabricGlideShotPrompt"/>, but the model
    /// receives the whole mock-up as a reference image, not a cropped opening frame, so it renders the close-up at the
    /// video's own resolution instead of enlarging a small crop. The prompt therefore says first what the reference is (the
    /// product, not the first frame) and then composes the close-up itself, since there is no opening crop to follow; the
    /// collar shot keeps away from the print, which a model redrawing from a reference would most likely get wrong.
    /// {0} is the garment noun ("shirt", "hoodie").
    /// </summary>
    private const string FabricGlideReferencePrompt = """
        Reference image 1 shows the exact {0} to feature: match its color, fabric, ribbed neckline, shoulder seams and construction. It is a product photo, not the first frame: the video is a new close-up of that same {0}, filmed in the location shown in reference image 2.

        A close-up product video of the collar and shoulder of this soft {0}, filmed in {{BACKGROUND_SETTING}}; beyond the shoulder, the location shows only as {{BACKGROUND_BACKDROP}}. The frame shows the ribbed neckline, one shoulder seam and the plain fabric around them, close enough that the fabric weave and the rib knit of the collar are sharp and clearly visible. The neckline sits toward the left of the frame and the shoulder fills the rest; any print on the front stays out of the frame or only at its lower edge. The camera moves along a gentle curve around the collar while light, clearly visible waves ripple softly through the fabric.

        Camera, the main motion, from the first frame to the last: an arc to the right with small amplitude at slow speed. The camera travels slowly to the right along a short, gentle curve around the collar and at the same time turns slightly toward it, so the neckline and the shoulder seam stay near the centre of the frame and in sharp focus, like a camera on a curved slider rail. It starts gently, moves at one slow, even speed and eases to a stop at the end. The viewing angle on the collar changes a little, with soft, natural parallax between the collar and the shoulder. The camera keeps the same height and distance, with no zoom, tilt, roll, shake or change of focus.

        Fabric ripple, light but clearly visible, at the same time and in every frame: soft, rounded waves roll across the fabric one after another, like silk floating in slow motion. A new wave starts about every second, so the fabric is always in motion. Each wave lifts the fabric a little and lets it settle again, so the shoulder fabric rises and falls softly and soft highlights and shadows glide across the shoulder and around the neckline. The waves are slow and smooth, never fast or jerky. The neckline keeps its shape and its ribbed edge.

        The fabric weave, texture, ribbing and stitching look real and sharp. {{BACKGROUND_LIGHTING}} The light stays the same. No cut, no second {0}, no person and no hands.
        """;
    private const string FabricGlideReferenceSourceGuardrail = "Reference constraint: reference image 1 is a product photo of the exact {0}, not a frame of the video. Use it for the product's identity only: its color, fabric, neckline style, seams, construction and any print. Do not copy its framing, its full view of the {0} or its distance; the video stays a close-up of the collar and one shoulder.";

    /// <summary>
    /// The background part of a reference shot: what reference image 2 shows, that it is only the location (not the first
    /// frame, not a product), and that the product of reference image 1 is placed into it without its own backdrop. {0} is
    /// what the product is called.
    /// </summary>
    private const string BackgroundLocationPrompt = "Location: reference image 2 shows {{BACKGROUND_LOCATION}} It is only the location, not the first frame or a product: film the {0} of reference image 1 in its foreground, without the plain backdrop around it in reference image 1. The place is empty (no people, animals, vehicles or added text) and softly out of focus behind the {0}.";

    /// <summary>
    /// The background rule of a reference shot, after the template's own rule: the location is the one in reference image
    /// 2 in every frame, and its light never changes the product's color or design. {0} is what the product is called.
    /// </summary>
    private const string BackgroundGuardrail = "Location constraint: every frame is in the location of reference image 2, {{BACKGROUND_SETTING}}, never a plain studio backdrop, the background of reference image 1 or another place. Its light never changes the {0}'s color or printed design.";
    private const string FabricGlideReferenceGuardrail = "Reference collar arc constraint: the {0} is the one in reference image 1, with the same color, fabric, neckline style, seams and construction, shown only as a close-up of its collar and one shoulder and never as the whole {0}. The camera only arcs slowly to the right along one short, gentle curve around the collar, turning just enough to keep the neckline and shoulder seam centred and in focus, at one even speed from the first frame to the last; it never speeds up, reverses, zooms, tilts, rolls or shakes, never circles behind the {0}, and there is no cut. The fabric keeps rippling in light, clearly visible, slow, rounded waves in every frame until the last one, without wind gusts, flapping or shaking. No print, logo, text, label, tag or button appears on the fabric unless the reference image shows it there, and any print that enters the lower edge keeps the shape, colors and letters it has in the reference image.";

    /// <summary>
    /// Fabric Glide Detail on a garment: the scene opens close on the collar and one shoulder (see
    /// <see cref="AiOpeningCrop.ForGlideShot"/>), and the camera makes a short, slow arc to the right around the collar,
    /// turning slightly to keep the neckline and shoulder seam centred, while gentle waves move through the fabric. The
    /// curved path is named with the camera term the model knows ("an arc to the right with small amplitude at slow
    /// speed"), then described by what it shows: sideways travel along a curve, a slight turn toward the collar, soft
    /// parallax. The arc is the main motion and comes first. Written out in full for the Lite model like
    /// <see cref="MacroDetailShotPrompt"/>. {0} is the garment noun ("shirt", "hoodie").
    /// </summary>
    private const string FabricGlideShotPrompt = """
        A close-up product video of the collar and shoulder of a soft {0}, filmed in a studio. The opening image is already a close-up of the upper part of the {0}: the ribbed neckline, the shoulder seam and the plain fabric around them. The camera moves along a gentle curve around the collar while light, clearly visible waves ripple softly through the fabric.

        Camera, the main motion, from the first frame to the last: an arc to the right with small amplitude at slow speed. The camera travels slowly to the right along a short, gentle curve around the collar and at the same time turns slightly toward it, so the neckline and the shoulder seam stay near the centre of the frame and in sharp focus, like a camera on a curved slider rail. It starts gently, moves at one slow, even speed and eases to a stop at the end. The viewing angle on the collar changes a little, with soft, natural parallax between the collar and the shoulder. The camera keeps the same height and distance, with no zoom, tilt, roll, shake or change of focus.

        Fabric ripple, light but clearly visible, at the same time and in every frame: soft, rounded waves roll across the fabric one after another, like silk floating in slow motion. A new wave starts about every second, so the fabric is always in motion. Each wave lifts the fabric a little and lets it settle again, so the shoulder fabric rises and falls softly and soft highlights and shadows glide across the shoulder and around the neckline. The waves are slow and smooth, never fast or jerky. The neckline keeps its shape and its ribbed edge.

        The fabric weave, texture, ribbing and stitching look real and sharp. Any area that comes into view is more of the same plain fabric, the edge of the shoulder or the plain studio background. Soft studio lighting stays the same. No cut, no second {0}, no person and no hands.
        """;
    private const string FabricGlideGuardrail = "Collar arc constraint: the camera only arcs slowly to the right along one short, gentle curve around the collar, turning just enough to keep the neckline and shoulder seam centred and in focus, at one even speed from the first frame to the last; it never speeds up, reverses, zooms, tilts, rolls or shakes, never circles behind the {0}, and there is no cut. The fabric keeps rippling in light, clearly visible, slow, rounded waves in every frame until the last one, without wind gusts, flapping or shaking, and the neckline and shoulder seam keep their real shape. Any part of a print visible in the opening image keeps its exact shape, colors and letters; no print, logo or text appears where the opening image shows plain fabric. Do not invent stitching, labels, tags, buttons or material features that the opening image does not show.";
    private const string FixedShotMaterialRule = "Natural perspective, fabric folds and physically plausible material movement are allowed only when required by the selected action;";
    private const string FixedShotRippleRule = "The soft fabric ripple described above is part of the shot and continues in every frame, together with natural perspective and fabric folds;";
    private const string GarmentTurnSourceGuardrail = "Source constraint for the turn: the approved image shows the front of the {0}. Keep that front, its graphic and its colors exactly as shown. The slow turn shows only a little more of the {0}'s left side, which is plain fabric with the same color and construction (the same sleeve, hem and neckline), with no print, logo, label or text; it never repeats or mirrors the front graphic.";
    private const string GarmentTurnGuardrail = "Ripple, volume and turn constraint: the fabric keeps rippling in soft, slow, rounded waves in every frame until the last one. The {0} stays full, rounded and three-dimensional in every frame, like a ghost-mannequin product photo; it never goes flat, thin, deflated or folded like a sheet, and no mannequin, body or skin is visible inside it. The waves come from the fabric itself, without wind gusts, flapping or shaking, and the whole {0} does not swing or bounce. The camera stays locked off. The turn is slow, gentle and continuous at one constant speed of about 4 degrees per second from the first frame to the last, so how far it turns depends only on the length of the shot; it never pauses or stops before the last frame, never reaches a side view or the back, and does not reverse, wobble or speed up. The {0} keeps its real proportions, stays centred, and does not drift, grow, shrink or leave the frame. The front graphic bends only with the fabric waves and is never redrawn, copied or mirrored. No morphing, melting, duplicate garment, hanger, person or hands.";

    private const string MiniMaxH3FirstFrame ="For the target video, at 0.00 seconds into the target video, <Picture 1> (from [Shot 1]) is fully referenced.";
    private const string MiniMaxH3NaturalMotionPrompt = "Create one continuous {{DURATION}}-second product-on-model advertisement from the approved source image. {{PRODUCT_CONTEXT}} {{NATURAL_MOTION}} The camera performs {{CAMERA_MOVEMENT}}, starting immediately and continuing smoothly throughout the shot. Retain {{CAMERA_ANGLE}} and the opening composition, allowing only a small change in framing. Keep the model's head and product artwork in frame when visible in the opening image. {{LIGHTING}} Preserve the source setting and natural shadows.";
    private const string MiniMaxH3ProfileTrackingPrompt = "One continuous {{DURATION}}-second product-on-model shot develops from the approved opening image. {{PRODUCT_CONTEXT}} {{PROFILE_MOTION}} The camera begins at {{CAMERA_ANGLE}} and arcs around the model toward the right-hand side of the opening image with small amplitude at slow speed. Spread a short, shallow arc of about 30-40 degrees in total across the entire shot, never more than 40 degrees from the opening viewing direction. The movement starts gently, glides at an unhurried, even pace, then eases softly to a stop at the end, with stable gimbal-like motion and no shake, abrupt acceleration or whip movement. Visible but restrained background parallax establishes that the camera is actually moving. The final view is slightly more side-on, remaining within the front three-quarter to side-profile range; stop at the side-profile boundary without passing behind the shoulder or revealing the back. If the opening image is already close to profile, shorten the arc to stay on the front-facing side of that boundary. Camera height and distance remain approximately constant, with the model centered at approximately the same size and the product in focus. The front artwork becomes naturally foreshortened as the angle changes; its content and placement remain unchanged. {{LIGHTING}} Preserve the source setting and natural shadows.";
    private const string ProfileOrbitGuardrail = "Camera-path and design-visibility constraint: use a slow, smooth, shallow arc toward frame-right, about 30-40 degrees across the whole shot and never more than 40 degrees from the opening view. Shorten the path when needed to stop at the side-profile boundary. Do not travel behind the model or reveal the back. Keep the movement stabilized and unhurried, with gentle starts and stops rather than a fast sweep, running-camera bounce or whip pan. Do not turn the model merely to keep facing the camera; an explicitly selected action plan still takes precedence for the person's actions. Allow natural foreshortening of the front design as the angle changes. Do not twist or redraw the product to keep that design facing the lens. Never copy the front graphic onto the back or add artwork, lettering, logos or unsupported construction details to newly revealed surfaces.";
    public const string CommonGuardrail = "Product identity constraint for the entire shot: use the approved source image as the authoritative visual reference and keep the same exact product in every frame. Preserve its visible construction, silhouette, proportions, main colors, material character, distinctive details, and the placement, scale, geometry, colors, spelling and lettering of every visible artwork or logo. Do not redraw, replace, duplicate, morph or reinterpret the product or its printed design. Natural perspective, fabric folds and physically plausible material movement are allowed only when required by the selected action; they must not change the design content or detach it from the product surface. Create one continuous shot without cuts, dissolves, ghosted duplicates or sudden reframing. Do not introduce unrelated text, watermarks or extra products. No dialogue, speech, singing or music; use quiet ambient room tone only. These identity and continuity constraints take precedence over any earlier direction that conflicts with them.";
    private const string ProductOnModelGuardrail = "Use the approved source image as the authoritative reference. Keep the same model and exact product throughout the shot. Preserve the product's visible fit, construction, colors, artwork, logos, lettering and placement; allow only natural changes caused by posture, fabric folds, perspective and brief occlusion. Keep anatomy and fabric motion realistic. Use one continuous shot with no cuts, morphing, duplicate people or products, wardrobe changes, added text, watermarks, dialogue or music.";
    private const string LegacyProfileStartFramePrompt = "Create a photorealistic medium eye-level fashion keyframe from a three-quarter side angle. The model stands still with feet planted, torso turned about 45 degrees, neutral head and relaxed arms away from the artwork. Keep enough garment front visible for the design and leave lateral space for an immediate sideways camera track. No walking pose.";
    private const string LegacyProfileTrackingPrompt = "Create one continuous {{DURATION}}-second live-action product-on-model fashion advertisement using the approved source image as the opening frame. {{PRODUCT_CONTEXT}} {{PROFILE_MOTION}} From the first frame, the camera arcs slowly to camera-right around the model, moving toward the right-hand side of the opening image along a short, shallow curve. Keep approximately the same camera height and distance, with the lens aimed at the upper torso. Continue this movement smoothly throughout the shot. Preserve the background and setting shown in the source image. Keep approximately the same framing throughout the camera arc. Any visible design remains unchanged and attached to the same area of the garment. As the camera moves around the model, view the design from the changing camera angle. Do not redraw, stretch or rearrange the design. {{LIGHTING}}";
    private const string LegacyFabricStartFramePrompt = "Create a photorealistic close editorial keyframe of the model wearing the exact product, cropped around the upper torso and a real fabric or artwork detail. Keep texture, stitching, print edges, lettering and colors sharp and unchanged. Use a slight three-quarter angle, soft natural light and no invented details.";
    internal const string LegacyFabricDetailPushPrompt = "Create one continuous {{DURATION}}-second live-action editorial product-detail advertisement using the approved source image as the opening frame. {{PRODUCT_CONTEXT}} Follow the same visible product detail already emphasized by the opening crop throughout the shot. Preserve that region's existing texture, construction and any visible print edges or lettering. Do not switch to a different detail or add features absent from the source. {{DETAIL_MOTION}} From the first frame, the camera performs {{CAMERA_MOVEMENT}}, continuing in a steady, uninterrupted glide. Keep the approach shallow and the change in framing small. Maintain {{CAMERA_ANGLE}} and keep focus on the same product surface throughout, without a focus pull or sudden reframing. Preserve the background and setting shown in the source image. {{LIGHTING}}";
    private const string LegacyBrandFocusPrompt = "Create one continuous medium product-on-model editorial shot from the approved source image. Use torso framing and keep the garment's visible artwork, lettering, or logo as the visual focus; if the garment has no branding, emphasize its real silhouette, color blocking, and construction instead. The camera performs {{CAMERA_MOVEMENT}} at {{CAMERA_ANGLE}} in {{FRAMING}} for the full {{DURATION}} seconds. The model makes a small confident posture adjustment while keeping the product naturally visible. {{LIGHTING}} Preserve accessories only when they already exist in the source. Use natural fabric folds, warm commercial color, shallow depth of field, and restrained film grain.";
    private const string LegacyBrandStartFramePrompt = "Create a photorealistic medium-close, eye-level fashion keyframe that is nearly front-facing. Center the garment artwork, logo or silhouette and keep it flat, readable and fully unobstructed. The model stands naturally with hands outside the product area, clean commercial light and a simple coherent background.";

    private static readonly IReadOnlyDictionary<string, AiVideoTemplateDefinition> BuiltIns = CreateBuiltIns();

    /// <summary>
    /// Whether a template shows a person using or wearing the product, so its scene has to start from a photo that
    /// already has one: the design's Lifestyle mock-up, made from a model photo at Mockup Approval.
    /// </summary>
    public static bool RequiresPerson(string? templateCode) =>
        BuiltIns.GetValueOrDefault(AiStudioFrameIdentity.NormalizeTemplateCode(templateCode))?.RequiresLifestyle ?? false;

    /// <summary>
    /// Templates no longer offered: each asks the video model to invent what the approved images do not show (a
    /// product held toward the camera, a new everyday setting, a dark-to-light reveal on a white mock-up). They stay
    /// defined so the prompts of videos already made still read, but they are left out of the catalog, so no new
    /// scene can use them and planning a saved scene that does says its template is unavailable.
    /// </summary>
    public static readonly IReadOnlySet<string> RetiredTemplateCodes =
        new HashSet<string>(["creator_pov_ugc", "everyday_story_moment", "signature_product_reveal"], StringComparer.Ordinal);

    /// <summary>
    /// Templates temporarily not offered to sellers: the opening-frame Cinematic Product Showcase, Fabric Glide Detail,
    /// Macro Detail Reveal and Product On Model (<c>lifestyle_in_use</c>), while their reference-image versions
    /// (<see cref="ShowcaseReferenceCode"/>, <see cref="FabricGlideReferenceCode"/>, <see cref="MacroDetailReferenceCode"/>,
    /// <see cref="ProductOnModelReferenceCode"/>), which carry the same names, are the ones in use. Unlike <see cref="RetiredTemplateCodes"/> they stay
    /// in the <see cref="Catalog"/>, so a scene already saved with one still plans and runs; they are only left out of
    /// <see cref="OfferedCatalog"/>, the list the scene editor chooses from, which moves such a scene to its replacement.
    /// </summary>
    public static readonly IReadOnlySet<string> HiddenTemplateCodes =
        new HashSet<string>(["cinematic_product_showcase", FabricGlideCode, "macro_detail_reveal", "lifestyle_in_use"], StringComparer.Ordinal);

    /// <summary>The templates a seller can choose for a new scene: the <see cref="Catalog"/> without the hidden ones.</summary>
    public static IReadOnlyList<AiVideoTemplateDefinition> OfferedCatalog(IEnumerable<VideoTemplate>? persisted = null) =>
        Catalog(persisted).Where(item => !HiddenTemplateCodes.Contains(item.Code)).ToArray();

    public static IReadOnlyList<AiVideoTemplateDefinition> Catalog(IEnumerable<VideoTemplate>? persisted = null)
    {
        var stored = ReadPersisted(persisted);
        return BuiltIns.Values.Where(item => !RetiredTemplateCodes.Contains(item.Code)).Select(item => stored.TryGetValue(item.Code, out var overrideValue)
                ? PreferCurrentDefinition(item, overrideValue)
                : item)
            .Select(WithRequiredGuardrail)
            .OrderBy(item => item.Code, StringComparer.Ordinal).ToArray();
    }

    public static AiVideoTemplateDefinition? Resolve(string code, IEnumerable<VideoTemplate>? persisted = null)
    {
        var stored = ReadPersisted(persisted);
        var builtIn = BuiltIns.GetValueOrDefault(code);
        var resolved = stored.TryGetValue(code, out var fromDatabase) && builtIn is not null
            ? PreferCurrentDefinition(builtIn, fromDatabase)
            : fromDatabase ?? builtIn;
        return resolved is null ? null : WithRequiredGuardrail(resolved);
    }

    private static AiVideoTemplateDefinition PreferCurrentDefinition(
        AiVideoTemplateDefinition builtIn,
        AiVideoTemplateDefinition persisted)
    {
        if (builtIn.Code != "lifestyle_in_use") return persisted;
        if (persisted.PromptVersion < builtIn.PromptVersion)
        {
            // Upgrade the affected subtemplates while preserving other persisted directions.
            var oldNatural = persisted.Subtemplates?.FirstOrDefault(item => item.Code == "natural_motion");
            var currentNatural = builtIn.Subtemplates?.FirstOrDefault(item => item.Code == "natural_motion");
            var oldProfile = persisted.Subtemplates?.FirstOrDefault(item => item.Code == "profile_tracking");
            var currentProfile = builtIn.Subtemplates?.FirstOrDefault(item => item.Code == "profile_tracking");
            var currentFabric = builtIn.Subtemplates?.FirstOrDefault(item => item.Code == "fabric_detail");
            var currentBrand = builtIn.Subtemplates?.FirstOrDefault(item => item.Code == "brand_focus");
            if (persisted.PromptVersion is not (6 or 7 or 8 or 9 or 10 or 11) || oldNatural is null || currentNatural is null ||
                oldProfile is null || currentProfile is null || currentFabric is null || currentBrand is null)
                return builtIn;

            var allowedSettings = persisted.AllowedSettings.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
            foreach (var (key, value) in new[] { ("cameraMovement", "orbit_right"), ("lighting", "source_image"), ("cameraAngle", "source_view") })
                allowedSettings[key] = (allowedSettings.GetValueOrDefault(key) ?? []).Append(value).Distinct(StringComparer.Ordinal).ToArray();
            persisted = persisted with
            {
                PromptVersion = builtIn.PromptVersion,
                BasePrompt = persisted.PromptVersion < 9 && persisted.BasePrompt == oldNatural.BasePrompt ? builtIn.BasePrompt : persisted.BasePrompt,
                AllowedSettings = allowedSettings,
                Subtemplates = persisted.Subtemplates!.Select(item => item.Code switch
                {
                    "natural_motion" when persisted.PromptVersion < 9 => item with { BasePrompt = currentNatural.BasePrompt },
                    "fabric_detail" when persisted.PromptVersion < 10 => item with
                    {
                        BasePrompt = currentFabric.BasePrompt,
                        Description = currentFabric.Description,
                        Defaults = item.Defaults with { CameraMovement = "orbit_right", CameraAngle = "source_view", Lighting = "source_image" },
                        StartFramePrompt = string.IsNullOrWhiteSpace(item.StartFramePrompt) || item.StartFramePrompt == LegacyFabricStartFramePrompt
                            ? currentFabric.StartFramePrompt : item.StartFramePrompt
                    },
                    "profile_tracking" when persisted.PromptVersion < 8 => item with
                    {
                        Name = currentProfile.Name,
                        Description = currentProfile.Description,
                        BasePrompt = currentProfile.BasePrompt,
                        Defaults = item.Defaults with { CameraMovement = "orbit_right", Lighting = "source_image" },
                        StartFramePrompt = string.IsNullOrWhiteSpace(item.StartFramePrompt) || item.StartFramePrompt == LegacyProfileStartFramePrompt
                            ? currentProfile.StartFramePrompt : item.StartFramePrompt
                    },
                    "profile_tracking" when item.BasePrompt == LegacyProfileTrackingPrompt => item with
                    {
                        BasePrompt = currentProfile.BasePrompt
                    },
                    "brand_focus" when item.BasePrompt == LegacyBrandFocusPrompt => item with
                    {
                        BasePrompt = currentBrand.BasePrompt,
                        Description = currentBrand.Description,
                        Defaults = item.Defaults with { CameraMovement = "push_in", CameraAngle = "source_view", Lighting = "source_image" },
                        StartFramePrompt = string.IsNullOrWhiteSpace(item.StartFramePrompt) || item.StartFramePrompt == LegacyBrandStartFramePrompt
                            ? currentBrand.StartFramePrompt : item.StartFramePrompt
                    },
                    _ => item
                }).ToArray()
            };
        }

        // Recognize the former code-owned detail prompt even in current-version catalog rows.
        // Preserve custom creative text and camera defaults other than the former push-in.
        var fabric = builtIn.Subtemplates!.Single(item => item.Code == "fabric_detail");
        var upgradedFabricCamera = persisted.Subtemplates?.Any(item => item.Code == "fabric_detail" &&
            item.BasePrompt == LegacyFabricDetailPushPrompt && item.Defaults.CameraMovement == "push_in") == true;
        var fabricAllowedSettings = persisted.AllowedSettings.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
        if (upgradedFabricCamera)
            fabricAllowedSettings["cameraMovement"] = (fabricAllowedSettings.GetValueOrDefault("cameraMovement") ?? [])
                .Append("orbit_right").Distinct(StringComparer.Ordinal).ToArray();
        persisted = persisted with
        {
            AllowedSettings = fabricAllowedSettings,
            Subtemplates = persisted.Subtemplates?.Select(item => item.Code == "fabric_detail" &&
                item.BasePrompt == LegacyFabricDetailPushPrompt
                    ? item with
                    {
                        BasePrompt = fabric.BasePrompt,
                        Description = fabric.Description,
                        Defaults = item.Defaults with
                        {
                            CameraMovement = item.Defaults.CameraMovement == "push_in" ? "orbit_right" : item.Defaults.CameraMovement
                        }
                    } : item).ToArray()
        };

        // Older catalog rows predate the keyframe-direction field. Preserve the editable persisted
        // video prompt while filling this non-breaking addition from the code-owned definition.
        var builtInsByCode = (builtIn.Subtemplates ?? []).ToDictionary(item => item.Code, StringComparer.Ordinal);
        var subtemplates = (persisted.Subtemplates ?? []).Select(item =>
            string.IsNullOrWhiteSpace(item.StartFramePrompt) && builtInsByCode.TryGetValue(item.Code, out var current)
                ? item with { StartFramePrompt = current.StartFramePrompt }
                : item).ToArray();
        return persisted with { Subtemplates = subtemplates };
    }

    internal static string Compile(AiVideoTemplateDefinition template, AiVideoSceneOptions options, AiVideoProductContext productContext, int durationSeconds, string? sharedInstructions = null, bool stableSingleImage = false) =>
        CompileTrace(template, options, productContext, durationSeconds, sharedInstructions, stableSingleImage).FinalPrompt;

    internal static AiPromptTrace CompileTrace(AiVideoTemplateDefinition template, AiVideoSceneOptions options,
        AiVideoProductContext productContext, int durationSeconds, string? sharedInstructions = null,
        bool stableSingleImage = false, AiPromptRuleApplication? ruleApplication = null,
        IReadOnlyList<VideoPromptExperience>? experiences = null, string? modelKey = null,
        AiVideoBackgroundDefinition? background = null)
    {
        var settings = ApplyDefaults(template, options, modelKey);
        // A null model produces the provider-neutral draft. Economy and Premium share the
        // application prompt format; model routing and pricing remain provider-specific.
        var useH3Format = AiVideoModel.UsesStructuredPrompt(modelKey);
        var subtemplate = ResolveSubtemplate(template, settings.SubtemplateCode);
        var useH3NaturalMotion = useH3Format && template.Code == "lifestyle_in_use" && subtemplate?.Code == "natural_motion";
        var cameraMovement = stableSingleImage && template.Code == "cinematic_product_showcase"
            ? StableStudioCameraMovement(settings.CameraMovement)
            : useH3NaturalMotion
            ? MiniMaxH3CameraMovement(settings.CameraMovement)
            : CameraMovement(settings.CameraMovement);
        var productType = NormalizeProductType(productContext.ProductType);
        // Preserve persisted/custom creative directions. Concise rewrites apply only to the
        // code-owned Product On Model prompts, not seller-edited text.
        // The seller's own wording replaces the template's: it is never one of the code-owned prompts, so no rewrite
        // below applies to it. Its {{...}} placeholders are filled in like the template's.
        var basePrompt = string.IsNullOrWhiteSpace(settings.CustomPrompt)
            ? subtemplate?.BasePrompt ?? template.BasePrompt
            : settings.CustomPrompt.Trim();
        var rewriteNaturalMotion = useH3NaturalMotion && basePrompt == BuiltIns["lifestyle_in_use"].Subtemplates!
            .Single(item => item.Code == "natural_motion").BasePrompt;
        var rewriteProfileTracking = useH3Format && template.Code == "lifestyle_in_use" &&
            subtemplate?.Code == "profile_tracking" && basePrompt == BuiltIns["lifestyle_in_use"].Subtemplates!
                .Single(item => item.Code == "profile_tracking").BasePrompt;
        var rewriteFabricDetail = useH3Format && settings.CameraMovement == "orbit_right" && template.Code == "lifestyle_in_use" &&
            subtemplate?.Code == "fabric_detail" && basePrompt == BuiltIns["lifestyle_in_use"].Subtemplates!
                .Single(item => item.Code == "fabric_detail").BasePrompt;
        var rewriteBrandFocus = useH3Format && settings.CameraMovement == "push_in" && template.Code == "lifestyle_in_use" &&
            subtemplate?.Code == "brand_focus" && basePrompt == BuiltIns["lifestyle_in_use"].Subtemplates!
                .Single(item => item.Code == "brand_focus").BasePrompt;
        // A garment mock-up opened directly: the code-owned showcase prompt is replaced by a complete ripple-and-small-turn shot,
        // whose own rules stand in for the settings line and the rules that would keep the garment still (see GarmentNoun).
        var garmentNoun = GarmentNoun(productType);
        var rewriteGarmentTurn = template.Code == "cinematic_product_showcase" && !stableSingleImage && garmentNoun is not null &&
            basePrompt == BuiltIns["cinematic_product_showcase"].BasePrompt;
        // A garment detail shot: the code-owned macro prompt is replaced by a complete push-in-and-ripple shot, which
        // fixes its own camera and motion, so the scene settings (a pan, "subject motion none") do not apply.
        var rewriteMacroDetail = template.Code == "macro_detail_reveal" && garmentNoun is not null &&
            basePrompt == BuiltIns["macro_detail_reveal"].BasePrompt;
        // A garment fabric glide: the code-owned glide prompt is replaced by a complete collar-arc-and-ripple shot.
        var rewriteFabricGlide = template.Code == FabricGlideCode && garmentNoun is not null &&
            basePrompt == BuiltIns[FabricGlideCode].BasePrompt;
        // The reference glide on a garment: the same collar arc, composed from a reference image rather than a crop.
        var rewriteReferenceGlide = template.Code == FabricGlideReferenceCode && garmentNoun is not null &&
            basePrompt == BuiltIns[FabricGlideReferenceCode].BasePrompt;
        // The reference logo close-up on a garment: the same ripple and push-in, composed from a reference image.
        var rewriteReferenceMacro = template.Code == MacroDetailReferenceCode && garmentNoun is not null &&
            basePrompt == BuiltIns[MacroDetailReferenceCode].BasePrompt;
        // The reference showcase on a garment: the same ripple and slow turn, composed from a reference image.
        var rewriteReferenceShowcase = template.Code == ShowcaseReferenceCode && garmentNoun is not null &&
            basePrompt == BuiltIns[ShowcaseReferenceCode].BasePrompt;
        // Product On Model (Reference): the Natural Motion step and glance, composed from the model photo as a reference.
        var isOnModelReference = template.Code == ProductOnModelReferenceCode;
        // The code-owned prompt of the chosen shot is replaced by the shot written out in full; a seller's own wording is kept.
        var rewriteReferenceOnModel = isOnModelReference && basePrompt == (BuiltIns[ProductOnModelReferenceCode].Subtemplates!
            .FirstOrDefault(item => item.Code == subtemplate?.Code) ?? BuiltIns[ProductOnModelReferenceCode].Subtemplates![0]).BasePrompt;
        var onModelShot = OnModelReferenceShot(subtemplate?.Code);
        // Lights On Reveal on any product: the dim opening, the light coming on and the push-in, written out in full.
        var rewriteLightsOn = template.Code == LightsOnRevealCode && basePrompt == BuiltIns[LightsOnRevealCode].BasePrompt;
        // The fabric orbit on a garment: the upper half in close-up, with the camera circling around it.
        var rewriteFabricOrbit = template.Code == FabricOrbitReferenceCode && garmentNoun is not null &&
            basePrompt == BuiltIns[FabricOrbitReferenceCode].BasePrompt;
        var referenceImage = UsesReferenceImage(template.Code);
        // A reference shot is always filmed in a location, sent as reference image 2: the chosen one, or the white
        // cyclorama. Its light replaces the scene's lighting setting, which would describe another place.
        var location = referenceImage ? background ?? AiVideoBackgrounds.Default : null;
        var lighting = location?.Lighting ?? Lighting(settings.Lighting);
        string FillBackground(string text) => location is null ? text : text
            .Replace("{{BACKGROUND_SETTING}}", location.Setting, StringComparison.Ordinal)
            .Replace("{{BACKGROUND_LOCATION}}", location.Location, StringComparison.Ordinal)
            .Replace("{{BACKGROUND_LIGHTING}}", location.Lighting, StringComparison.Ordinal)
            .Replace("{{BACKGROUND_BACKDROP}}", location.Backdrop, StringComparison.Ordinal);
        // Each rewrite writes out the whole shot and replaces the settings line and the rules that would contradict it.
        var fixedShot = rewriteGarmentTurn || rewriteMacroDetail || rewriteFabricGlide || rewriteReferenceGlide || rewriteReferenceMacro ||
            rewriteReferenceShowcase || rewriteReferenceOnModel || rewriteLightsOn || rewriteFabricOrbit;
        var prompt = FillBackground(rewriteGarmentTurn ? GarmentTurnShowcasePrompt.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            : rewriteMacroDetail ? MacroDetailShotPrompt.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            : rewriteFabricGlide ? FabricGlideShotPrompt.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            : rewriteReferenceGlide ? FabricGlideReferencePrompt.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            : rewriteReferenceMacro ? MacroDetailReferencePrompt.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            : rewriteReferenceShowcase ? ShowcaseReferencePrompt.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            : rewriteFabricOrbit ? FabricOrbitReferencePrompt.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            : rewriteLightsOn ? LightsOnRevealPrompt
                .Replace("{{PRODUCT_FORM}}", LightsOnProductForm(garmentNoun), StringComparison.Ordinal)
                .Replace("{{DARKNESS}}", LightsOnMoment(location!).Darkness, StringComparison.Ordinal)
                .Replace("{{LIGHTS_ON}}", LightsOnMoment(location!).LightsOn, StringComparison.Ordinal)
                .Replace("{0}", garmentNoun ?? productType, StringComparison.Ordinal)
            : rewriteReferenceOnModel ? string.Join("\n\n", OnModelReferenceIntro, onModelShot.Body, onModelShot.Ending)
                .Replace("{{DETAIL_AREA}}", OnModelDetailArea(productType), StringComparison.Ordinal)
                .Replace("{0}", productType, StringComparison.Ordinal)
                .Replace("{{RELATION}}", ProductRelation(productType), StringComparison.Ordinal)
                .Replace("{{PRODUCT_MOTION}}", NaturalProductMotion(productType), StringComparison.Ordinal)
            : rewriteNaturalMotion ? MiniMaxH3NaturalMotionPrompt
            : rewriteProfileTracking ? MiniMaxH3ProfileTrackingPrompt
            : rewriteFabricDetail ? MiniMaxH3FabricDetailPrompt
            : rewriteBrandFocus ? MiniMaxH3BrandFocusPrompt : basePrompt)
            .Replace("{{FRAMING}}", Framing(settings.Framing), StringComparison.Ordinal)
            .Replace("{{CAMERA_ANGLE}}", CameraAngle(settings.CameraAngle), StringComparison.Ordinal)
            .Replace("{{CAMERA_MOVEMENT}}", cameraMovement, StringComparison.Ordinal)
            .Replace("{{SUBJECT_MOTION}}", SubjectMotion(settings.SubjectMotion), StringComparison.Ordinal)
            .Replace("{{MOTION_INTENSITY}}", MotionIntensity(settings.MotionIntensity), StringComparison.Ordinal)
            .Replace("{{LIGHTING}}", lighting, StringComparison.Ordinal)
            .Replace("{{DETAIL_MOTION}}", ruleApplication?.PrimaryAction is null
                ? DetailSubjectMotion(productType) + " Keep the original hand placement. No deliberate gestures, steps or body turns."
                : "Continue naturally from the approved opening image while following the action plan.", StringComparison.Ordinal)
            .Replace("{{NATURAL_MOTION}}", ruleApplication?.PrimaryAction is null
                ? rewriteNaturalMotion
                    ? "Starting from the original pose, the model takes one short, relaxed step toward the camera with the right foot and gently transfers their weight onto it. The torso and shoulders follow the step naturally. Keep the original hand placement; a hand already resting in a pocket stays there. " + NaturalProductMotion(productType) + " After settling into the new stance, the model glances toward the right-hand side of the frame. The head follows with a small, relaxed turn while the torso maintains its direction. Finish comfortably balanced, looking slightly off-camera, with gentle breathing. No additional steps or exaggerated posing."
                    : "Starting immediately from the pose in the image, the model takes one short, relaxed step toward the camera with the right foot. As the foot lands, the model transfers their weight onto it. The hips and upper body move forward together, with a small natural balancing movement in the shoulders and any free arm. A hand already resting in a pocket stays there. " + NaturalProductMotion(productType) + " Once comfortably balanced in the new stance, the model briefly glances toward the right-hand side of the frame. The head gently follows the gaze with a small, relaxed turn while the shoulders and torso keep their direction. Finish looking slightly off-camera, with a relaxed expression and gentle breathing. Perform one short step followed by this small head turn, with soft, unhurried movement. No continuous walking, sudden head movements or exaggerated posing."
                : "Continue naturally from the approved opening image while following the action plan.", StringComparison.Ordinal)
            .Replace("{{PROFILE_MOTION}}", ruleApplication?.PrimaryAction is null
                ? rewriteProfileTracking
                    ? "The model remains in the opening position with the same body orientation, head direction and gaze. " + DetailSubjectMotion(productType) + " The hands keep their original placement. The model does not walk, step or turn to follow the camera."
                    : "The model remains comfortably in the same spot, keeping the body, head and gaze oriented in the direction established by the opening image as the camera moves around them. Gentle breathing creates small, natural movement in the chest, shoulders and fabric. Keep the original hand placement. The model does not turn to follow the camera. No walking, stepping or deliberate body turns."
                : "Continue naturally from the approved opening image while following the action plan.", StringComparison.Ordinal)
            .Replace("{{BRAND_MOTION}}", ruleApplication?.PrimaryAction is null
                ? "Starting from the pose in the opening image, the model gently lifts their gaze upward, then follows with a small, relaxed lift of the chin. Keep the movement soft and unhurried, as if noticing something slightly above the lens, while the shoulders remain relaxed and the torso keeps its original direction. If the opening gaze is already raised, use only a slight comfortable adjustment without tilting the head far back. Keep the original hand placement. " + NaturalProductMotion(productType) + " Settle into the gently raised gaze and continue with natural breathing. No steps, deliberate body turns or gestures across the product."
                : "Continue naturally from the approved opening image while following the action plan.", StringComparison.Ordinal)
            .Replace("{{PRODUCT_ACTION}}", ruleApplication?.PrimaryAction ?? ProductAction(productType), StringComparison.Ordinal)
            .Replace("{{TURN_TIMELINE}}", TurnTimeline(durationSeconds), StringComparison.Ordinal)
            .Replace("{{REFERENCE_TURN_SPEED}}", ReferenceShowcaseTurnSpeed(durationSeconds).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{{REFERENCE_TURN_TIMELINE}}", TurnTimeline(durationSeconds, ReferenceShowcaseTurnSpeed(durationSeconds)), StringComparison.Ordinal)
            .Replace("{{DURATION}}", durationSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);

        var isProductOnModel = template.Code == "lifestyle_in_use";
        var hasOpeningProductContext = isProductOnModel && subtemplate?.Code is "natural_motion" or "profile_tracking" or "fabric_detail" or "brand_focus";
        var productContextPrompt = hasOpeningProductContext
            ? $"Product: {productType}. Keep the product and any visible design as the visual focus. Match the approved image for its visible design, colors, fit and proportions."
            // With two reference images, "the approved image" could be either: the product is named by its image, and the
            // mock-up's background color, which would contradict the location, is not hinted.
            : location is not null ? ReferenceProductContextPrompt(productType, productContext)
            : ProductContextPrompt(template.Code, productType, productContext);
        if (rewriteProfileTracking)
            productContextPrompt = $"The shot features the same {productType} from the opening image. Its design, colors, fit and proportions remain consistent during the shallow change in viewpoint. Preserve artwork where visible, allowing natural perspective and foreshortening.";
        if (rewriteFabricDetail || rewriteBrandFocus)
            productContextPrompt = $"The same {productType} remains on the same model as in the opening image, with its visible design, colors, construction and proportions preserved.";
        // A fixed shot (ripple-and-turn, push-in-and-ripple) says itself how the fabric, background and light behave.
        var sceneGuidance = isProductOnModel || fixedShot ? null : SceneGuidance(template, productType, stableSingleImage);
        var personGuidance = template.RequiresLifestyle && !isProductOnModel && !isOnModelReference
            ? "Keep any person already visible in the source recognizable and let them move naturally. Do not introduce additional people."
            : null;
        var commonPrompt = isProductOnModel
            ? ProductOnModelGuardrail
            : isOnModelReference ? OnModelReferenceIdentityGuardrail.Replace("{0}", productType, StringComparison.Ordinal)
            : EffectiveCommonPrompt(template.CommonPrompt);
        if (rewriteProfileTracking)
            commonPrompt = commonPrompt.Replace("perspective and brief occlusion.",
                "perspective and natural occlusion as surfaces turn out of view.", StringComparison.Ordinal);
        // "Material movement only when required" followed by "these constraints take precedence" read to the Lite model
        // as "keep the garment rigid": in a fixed garment shot the ripple is stated as part of the shot instead.
        if (fixedShot)
            commonPrompt = commonPrompt.Replace(FixedShotMaterialRule,
                rewriteLightsOn ? LightsOnMaterialRule : rewriteFabricOrbit ? FabricOrbitMaterialRule : FixedShotRippleRule, StringComparison.Ordinal);
        // A fixed shot fixes its own camera and motion, so the settings line ("subject motion none; keep the
        // product still", a push-in) would only contradict it.
        var selectedControls = isProductOnModel || fixedShot
            ? null
            : stableSingleImage && template.Code == "cinematic_product_showcase"
            ? $"Selected scene controls: framing {Framing(settings.Framing)}; {CameraAngle(settings.CameraAngle)}; required camera movement {cameraMovement}; motion intensity {MotionIntensity(settings.MotionIntensity)}; {Lighting(settings.Lighting)}. The product itself remains still while the camera performs the selected movement."
            : $"Selected scene controls: framing {Framing(settings.Framing)}; {CameraAngle(settings.CameraAngle)}; {cameraMovement}; subject motion {SubjectMotion(settings.SubjectMotion)}; motion intensity {MotionIntensity(settings.MotionIntensity)}; {lighting}";
        var shared = !AdvancedControlsEnabled || string.IsNullOrWhiteSpace(sharedInstructions)
            ? null
            : $"Shared direction for all scenes: {sharedInstructions.Trim()}";
        var custom = string.IsNullOrWhiteSpace(settings.ExtraInstructions) ? null : settings.ExtraInstructions.Trim();
        // A mock-up shows only the front, so the usual "do not invent a different product side" and "camera movement is
        // mandatory, product still" rules give way to rules for the plain back and the one smooth half turn.
        var sourceGuardrail = isProductOnModel ? null
            : rewriteGarmentTurn ? GarmentTurnSourceGuardrail.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            : rewriteReferenceGlide ? FabricGlideReferenceSourceGuardrail.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            : rewriteReferenceMacro ? MacroDetailReferenceSourceGuardrail.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            : rewriteReferenceShowcase ? ShowcaseReferenceSourceGuardrail.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            : isOnModelReference ? OnModelReferenceSourceGuardrail.Replace("{0}", productType, StringComparison.Ordinal)
            : rewriteLightsOn ? LightsOnRevealSourceGuardrail.Replace("{0}", garmentNoun ?? productType, StringComparison.Ordinal)
            : rewriteFabricOrbit ? FabricOrbitReferenceSourceGuardrail.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            : SourceGuardrail(productContext, stableSingleImage);
        var templateGuardrail = isProductOnModel ? null
            : rewriteGarmentTurn ? GarmentTurnGuardrail.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            // The macro rules would demand the selected pan and a still surface; the detail shot has its own.
            : rewriteMacroDetail ? MacroDetailGuardrail.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            : rewriteFabricGlide ? FabricGlideGuardrail.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            : rewriteReferenceGlide ? FabricGlideReferenceGuardrail.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            : rewriteReferenceMacro ? MacroDetailReferenceGuardrail.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            // Drawn from a reference, the whole garment moved with the ripple: its rule holds the garment in place first.
            : rewriteReferenceShowcase ? ShowcaseReferenceGuardrail.Replace("{0}", garmentNoun, StringComparison.Ordinal)
                .Replace("{{REFERENCE_TURN_SPEED}}", ReferenceShowcaseTurnSpeed(durationSeconds).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            : rewriteReferenceOnModel ? onModelShot.Guardrail.Replace("{0}", productType, StringComparison.Ordinal)
            : rewriteLightsOn ? LightsOnRevealGuardrail.Replace("{0}", garmentNoun ?? productType, StringComparison.Ordinal)
            : rewriteFabricOrbit ? FabricOrbitReferenceGuardrail.Replace("{0}", garmentNoun, StringComparison.Ordinal)
            : TemplateGuardrail(template.Code, settings, stableSingleImage);
        var parts = new List<AiPromptPart>();
        var contextMarker = "{{PRODUCT_CONTEXT}}";
        var contextPosition = hasOpeningProductContext ? prompt.IndexOf(contextMarker, StringComparison.Ordinal) : -1;
        if (contextPosition >= 0)
        {
            AddPart(parts, "template", "Template prompt", prompt[..contextPosition].Trim());
            AddPart(parts, "product_context", "Product and source context", productContextPrompt);
            AddPart(parts, "template_direction", "Motion and camera direction", prompt[(contextPosition + contextMarker.Length)..].Trim());
            AddPart(parts, "prompt_rules", "Prompt rules", ruleApplication?.Guidance);
        }
        else
        {
            AddPart(parts, "template", "Template prompt", prompt);
            AddPart(parts, "prompt_rules", "Prompt rules", ruleApplication?.Guidance);
            AddPart(parts, "product_context", "Product and source context", productContextPrompt);
        }
        // What the product is called in the location's sentences: the garment noun of the fixed shots, else its type. A
        // shot with a person films the person in the location, and the location is empty of anyone else.
        var locationNoun = garmentNoun ?? productType;
        if (location is not null)
            AddPart(parts, "background", $"Background: {location.Name}",
                FillBackground(isOnModelReference
                    ? BackgroundLocationPrompt.Replace("{0}", "person", StringComparison.Ordinal)
                        .Replace("(no people, ", "(no other people, ", StringComparison.Ordinal)
                    : BackgroundLocationPrompt.Replace("{0}", locationNoun, StringComparison.Ordinal)) +
                (location.Note is null ? string.Empty : " " + location.Note));
        AddPart(parts, "scene_guidance", "Scene guidance", sceneGuidance);
        AddPart(parts, "person_guidance", "Person continuity", personGuidance);
        AddPart(parts, "selected_controls", "Effective scene controls", selectedControls);
        AddPart(parts, "shared_instructions", "Shared directions", shared);
        AddPart(parts, "custom_instructions", "Custom direction", custom);
        var ragEnabled = experiences is not null;
        var selectedExperiences = (experiences ?? []).Take(3).ToArray();
        if (selectedExperiences.Length > 0)
        {
            AddPart(parts, "rag", "RAG experience", ExperienceText(selectedExperiences));
        }
        else
        {
            parts.Add(new("rag", "RAG experience", ragEnabled
                ? "No verified experience matched this scene."
                : "Disabled: no retrieved experience was supplied for this prompt snapshot.", false));
        }
        AddPart(parts, "product_guardrails", "Product-preservation rules", commonPrompt);
        AddPart(parts, "source_guardrails", "Source-image rules", sourceGuardrail);
        AddPart(parts, "template_guardrails", "Template-specific rules", templateGuardrail);
        if (location is not null)
            AddPart(parts, "background_guardrails", "Background rules",
                FillBackground(BackgroundGuardrail.Replace("{0}", locationNoun, StringComparison.Ordinal)));
        if (rewriteProfileTracking)
            AddPart(parts, ProfileOrbitGuardrailKey, "Profile orbit and design visibility", ProfileOrbitGuardrail);
        if (rewriteFabricDetail)
            AddPart(parts, FabricDetailGuardrailKey, "Opening detail continuity", FabricDetailGuardrail);
        if (rewriteBrandFocus)
            AddPart(parts, BrandFocusGuardrailKey, "Brand visibility and model performance", BrandFocusGuardrail +
                (ruleApplication?.PrimaryAction is null ? " " + BrandFocusPerformanceGuardrail : string.Empty));
        if (useH3Format) ApplyMiniMaxH3Format(parts, referenceImage, isOnModelReference ? "the person and product" : "the product");
        var ragWarnings = new List<string>();
        var finalPrompt = JoinPrompt(parts);
        while (finalPrompt.Length > MaximumPromptCharacters && selectedExperiences.Length > 0)
        {
            selectedExperiences = selectedExperiences[..^1];
            var ragIndex = parts.FindIndex(part => part.Key == "rag");
            parts[ragIndex] = selectedExperiences.Length > 0
                ? new("rag", "RAG experience", ExperienceText(selectedExperiences), true)
                : new("rag", "RAG experience", "No verified experience matched this scene.", false);
            ragWarnings.Add("A low-relevance RAG lesson was omitted to keep the compiled prompt within its limit.");
            finalPrompt = JoinPrompt(parts);
        }
        return new(ruleApplication?.Version, selectedExperiences.Length > 0 ? "applied" : ragEnabled ? "none" : "disabled", ruleApplication?.AppliedRules ?? [],
            (ruleApplication?.Warnings ?? []).Concat(ragWarnings).ToArray(), parts, finalPrompt, selectedExperiences);
    }

    /// <summary>
    /// How fast the garment showcase turns: slow enough for the ripple to stay the main motion, and short of the side view
    /// even in the longest shot (60 degrees at 15 seconds).
    /// </summary>
    internal const int ShowcaseTurnDegreesPerSecond = 4;

    /// <summary>
    /// Where the garment showcase's turn has reached at each quarter of a <paramref name="durationSeconds"/>-second shot at
    /// <see cref="ShowcaseTurnDegreesPerSecond"/>, so the model spreads the turn over the whole shot instead of finishing it
    /// at the start, and a longer shot turns further.
    /// </summary>
    internal static string TurnTimeline(int durationSeconds, double degreesPerSecond = ShowcaseTurnDegreesPerSecond)
    {
        static string At(double value) => value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        static string Degrees(double value) => Math.Round(value, MidpointRounding.AwayFromZero).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var quarter = durationSeconds / 4d;
        var total = durationSeconds * degreesPerSecond;
        return $"After {At(quarter)} seconds it has turned about {Degrees(total / 4)} degrees, after {At(quarter * 2)} seconds about {Degrees(total / 2)} degrees, " +
            $"after {At(quarter * 3)} seconds about {Degrees(total * 3 / 4)} degrees, and about {Degrees(total)} degrees by the last frame, where it keeps turning slowly.";
    }

    private static void AddPart(List<AiPromptPart> parts, string key, string label, string? content)
    {
        if (!string.IsNullOrWhiteSpace(content)) parts.Add(new(key, label, content, true));
    }

    private static string ExperienceText(IReadOnlyList<VideoPromptExperience> experiences) =>
        "Verified experience for this scene. Apply it only when it does not conflict with the template, source image, or preservation rules:\n"
        + string.Join("\n", experiences.Select(item => $"- {item.Content}"));

    private static string JoinPrompt(IEnumerable<AiPromptPart> parts) => string.Join("\n\n",
        parts.Where(part => part.IncludedInFinalPrompt).Select(part => part.Content));

    private static void ApplyMiniMaxH3Format(List<AiPromptPart> parts, bool referenceImage = false, string subject = "the product")
    {
        // Keep each sent fragment in the trace so review, quote, snapshot and provider payload
        // all use exactly the same string. Include this overhead before trimming optional RAG.
        if (referenceImage)
        {
            // Reference-to-video has no opening frame: the I2VA line would tell the model the reference is frame 0. The
            // header names both images first (the product, then its location), so the model never takes one for the other.
            parts.Insert(0, new("h3_visual_description", "H3 shot and reference images",
                $"integrated_multimodal_description: [Shot 1] A new shot of {subject} shown in reference image 1. It is filmed in the location shown in reference image 2; neither image is the opening frame. The shot follows the movement and preservation requirements below.", true));
        }
        else
        {
            parts.Insert(0, new("h3_i2va_v1", "MiniMax H3 I2VA format v1", MiniMaxH3FirstFrame, true));
            parts.Insert(1, new("h3_visual_description", "H3 shot and opening image",
                "integrated_multimodal_description: [Shot 1] The opening visual style, composition, subject appearance, product, setting and lighting match <Picture 1>. Continue from that opening state with the following movement and preservation requirements.", true));
        }
        var guardrailIndex = parts.FindIndex(part => part.Key == "product_guardrails");
        var guardrail = parts[guardrailIndex];
        parts[guardrailIndex] = guardrail with
        {
            Content = guardrail.Content
                .Replace(" No dialogue, speech, singing or music; use quiet ambient room tone only.", string.Empty, StringComparison.Ordinal)
                .Replace("watermarks, dialogue or music.", "watermarks.", StringComparison.Ordinal)
        };
        AddPart(parts, "h3_soundscape", "H3 ambient sound",
            "overall_soundscape: Quiet ambient sound only. No dialogue, speech, singing or diegetic music.");
        AddPart(parts, "h3_music", "H3 background music", "non_diegetic_music: N/A");
    }

    private static string MiniMaxH3CameraMovement(string value) => value switch
    {
        "locked" => "a static shot with the camera position and lens held still",
        "pull_back" => "a pull-out with small amplitude at slow speed",
        "pan_left" => "a pan left with small amplitude at slow speed",
        "pan_right" => "a pan right with small amplitude at slow speed",
        "orbit_left" => "an arc to the left with small amplitude at slow speed",
        "orbit_right" => "an arc to the right with small amplitude at slow speed",
        "gentle_tracking" => "a tracking movement with small amplitude at slow speed",
        "subtle_handheld" => "a handheld movement with slight shake",
        _ => "a push-in with small amplitude at slow speed"
    };

    private static AiVideoTemplateDefinition WithRequiredGuardrail(AiVideoTemplateDefinition template)
    {
        var defaults = template.Code switch
        {
            "macro_detail_reveal" => template.Defaults with { CameraMovement = "locked", SubjectMotion = "none", MotionIntensity = "subtle" },
            "cinematic_product_showcase" => template.Defaults with { SubjectMotion = "none" },
            _ => template.Defaults
        };
        var commonPrompt = template.Code == "lifestyle_in_use"
            ? ProductOnModelGuardrail
            : EffectiveCommonPrompt(template.CommonPrompt);
        var subtemplates = template.Code == "lifestyle_in_use"
            ? template.Subtemplates?.Select(item => item.Code == "profile_tracking" &&
                item.BasePrompt == BuiltIns["lifestyle_in_use"].Subtemplates!.Single(builtIn => builtIn.Code == "profile_tracking").BasePrompt
                    ? item with { Name = "Profile Tracking", Description = "A slow, smooth, shallow camera arc to frame-right, stopping before the view passes behind the model." }
                    : item).ToArray()
            : template.Subtemplates;
        return template with { CommonPrompt = commonPrompt, Defaults = defaults, Subtemplates = subtemplates };
    }

    private static string EffectiveCommonPrompt(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
            return CommonGuardrail;
        if (configured.Contains(CommonGuardrail, StringComparison.Ordinal))
            return configured.Trim();
        return $"{configured.Trim()}\n\n{CommonGuardrail}";
    }

    private static string SourceGuardrail(AiVideoProductContext context, bool stableSingleImage)
    {
        var sourceConstraint = context.SourceRole switch
        {
            "Hero" => "Hero-source constraint: preserve the product silhouette, support and visible front-facing design; do not invent a different product side or construction.",
            "Lifestyle" => "Lifestyle-source constraint: preserve the visible person's identity, clothing, product, setting and product-to-body relationship. Natural body motion may change folds and perspective, but must not replace, relocate or redesign the product artwork.",
            "ArtworkDetail" => "Detail-source constraint: treat the supplied image as a close view of artwork physically printed on the product. Preserve every visible letter, line, color boundary and graphic element; do not turn it into a separate poster or floating graphic.",
            "AlternativeAngle" => "Alternative-angle constraint: retain the approved viewpoint and all visible construction details; do not infer a conflicting side of the product.",
            "Variant" => "Variant-source constraint: preserve this exact approved color and design variant throughout the shot.",
            _ => "Source constraint: preserve every product detail that is visible in the approved source and do not invent conflicting unseen construction."
        };
        var keyframeConstraint = stableSingleImage
            ? "Reviewed-keyframe constraint: use the supplied keyframe as the exact first frame only. Begin the selected camera movement immediately and continue it throughout the shot; the camera must visibly depart from the opening composition when a non-locked movement is selected. Do not use a hold-then-transition, crossfade, dissolve, double exposure or replacement composition. Extend the visible environment naturally as the camera moves while keeping the support, background style and light direction coherent."
            : null;
        return string.Join(" ", new[] { sourceConstraint, keyframeConstraint }.Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    private static string TemplateGuardrail(string templateCode, AiVideoSceneOptions settings, bool stableSingleImage) => templateCode switch
    {
        "cinematic_product_showcase" when stableSingleImage =>
            $"Showcase camera direction: the selected camera movement is mandatory and is the primary visible action. {StableStudioCameraGuidance(settings.CameraMovement, settings.MotionIntensity)} The product stays attached to its support and does not animate independently. Preserve product identity and set continuity as the viewpoint changes; words such as stable refer to the product, artwork and environment continuity, not to a locked camera. No floating product, invented viewpoint, orbit, camera roll, snap zoom or sudden reframing.",
        "cinematic_product_showcase" =>
            $"Showcase camera direction: the selected camera movement is mandatory and must remain visible from the beginning to the end of the shot. {ShowcaseCameraGuidance(settings.CameraMovement, settings.MotionIntensity)} Keep the product as the visual anchor without freezing the camera; its silhouette, construction and printed design must not drift or transform.",
        "macro_detail_reveal" =>
            $"Macro-detail camera direction: the supplied close-up is the first frame; do not create an establishing shot or a second version of the artwork. The selected movement is mandatory unless Locked is selected. {MacroCameraGuidance(settings.CameraMovement, settings.MotionIntensity)} Keep the focus plane attached to the printed surface and the visible artwork sharply readable while the camera moves. Preserve every visible letter, spelling, line, character feature, color boundary and print edge exactly throughout. Reveal only real surface texture and restrained light response. No artwork redraw, focus pull across lettering, morph, crossfade, ghosting or transition to a newly composed detail.",
        "lifestyle_in_use" =>
            "Lifestyle constraint: allow only physically plausible body and fabric movement. Keep the same garment or product on the same person, with artwork anchored to the same surface location and changing only through natural folds, occlusion and perspective. Do not change the design when the person turns.",
        "creator_pov_ugc" =>
            "UGC constraint: handheld motion belongs to the camera, not to the product geometry. Keep the same product and artwork stable while it is presented; avoid focus hunting, warped edges, anatomy crossing through the product, or hands covering the main design.",
        "everyday_story_moment" =>
            "Story constraint: natural action may change distance, folds and perspective, but the same product must remain identifiable and attached to the same person or object. Do not swap its color, construction, variant or artwork during the action.",
        "signature_product_reveal" =>
            "Reveal constraint: reveal the existing product only through restrained camera and lighting changes. Do not materialize, assemble, dissolve, morph, recolor or redesign any part of the product. Finish with the same product identity and artwork shown in the approved source.",
        _ =>
            "Template constraint: preserve the approved product identity and visible design continuously while applying only the selected camera, subject and lighting motion."
    };

    private static string MacroCameraGuidance(string value, string intensity)
    {
        var amount = MotionAmount(intensity);
        return value switch
        {
            "locked" => "Keep the camera locked with no zoom, pan, reframing or camera-angle change; only a subtle light sweep may move.",
            "push_in" => $"Push the macro camera forward continuously at a constant speed for the entire shot, making the selected detail about {amount}% larger by the final frame. Begin immediately; do not pause or pull back.",
            "pan_left" => $"Pan the macro camera left continuously at a constant speed across the printed surface for the entire shot. The visible artwork detail travels gradually toward the right side of frame, ending about {amount}% from its starting composition. Keep scale constant and maintain surface focus.",
            "pan_right" => $"Pan the macro camera right continuously at a constant speed across the printed surface for the entire shot. The visible artwork detail travels gradually toward the left side of frame, ending about {amount}% from its starting composition. Keep scale constant and maintain surface focus.",
            _ => "Keep one continuous, clearly visible camera movement throughout the shot without changing to a new viewpoint."
        };
    }

    private static string ProductContextPrompt(string templateCode, string productType, AiVideoProductContext context)
    {
        if (templateCode == "lifestyle_in_use")
            return $"Product: {productType}. Match the approved image for its visible design, colors, fit and proportions.";

        var sourceRole = context.SourceRole switch
        {
            "Hero" => "hero product view",
            "Lifestyle" => "lifestyle product view",
            "ArtworkDetail" => "artwork or material detail view",
            "AlternativeAngle" => "alternative product angle",
            "Variant" => "product variant view",
            _ => "approved product view"
        };
        var colorHints = new List<string>();
        AddHint(colorHints, "garment color", context.GarmentColor);
        AddHint(colorHints, "background color", context.BackgroundColor);
        var hints = colorHints.Count == 0
            ? string.Empty
            : $"Optional mockup color hints: {string.Join("; ", colorHints)}. Follow the visible image if a hint differs.";
        return string.Join(" ", new[]
        {
            $"Product context: {productType}. The approved {sourceRole} image is the primary reference for the product's visible design, colors and proportions.",
            hints
        }.Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    private static string ReferenceProductContextPrompt(string productType, AiVideoProductContext context)
    {
        var color = CleanHint(context.GarmentColor);
        return $"Product: {productType}, exactly as in reference image 1." +
            (color.Length == 0 ? string.Empty : $" Its color is {color}; if reference image 1 differs, follow reference image 1.");
    }

    private static void AddHint(List<string> hints, string label, string? value)
    {
        var cleaned = CleanHint(value);
        if (cleaned.Length > 0) hints.Add($"{label}: {cleaned}");
    }

    private static string CleanHint(string? value) => string.IsNullOrWhiteSpace(value)
        ? string.Empty
        : new string(value.Trim().Where(character => !char.IsControl(character)).Take(80).ToArray());

    private static string SceneGuidance(AiVideoTemplateDefinition template, string productType, bool stableSingleImage)
    {
        var product = productType switch
        {
            "T-shirt" or "hoodie" => "Allow natural fabric movement and soft folds; keep printed artwork visually attached to the fabric as it moves.",
            "mug" => "Treat the mug body and handle as a rigid shape; keep the artwork in a consistent position relative to the mug.",
            "poster" => "Keep the printed poster surface flat and readable; do not make it behave like fabric or bend unnaturally.",
            "tote bag" => "Keep the bag body, straps and artwork moving together naturally, with the print attached to the fabric.",
            "cap" => "Keep the cap firmly on the head, its crown and brim rigid, with the artwork fixed on the front panel as the head moves.",
            "phone case" => "Keep the case shape and visible camera or button cutouts consistent; keep artwork fixed relative to the case.",
            _ => "Keep the visible product construction coherent while allowing natural material motion."
        };
        var templateGuidance = template.Code switch
        {
            "cinematic_product_showcase" when stableSingleImage => "The product remains the main subject; keep its reviewed studio set and background stable throughout the shot.",
            "cinematic_product_showcase" or "signature_product_reveal" => "The product remains the main subject while the background and lighting may develop naturally to create a polished showcase.",
            "macro_detail_reveal" => "Prioritize the selected close-up or marked detail, showing its surface texture and artwork clearly; keep the camera focused on that detail.",
            "lifestyle_in_use" or "creator_pov_ugc" or "everyday_story_moment" => "Keep the product integrated naturally into the existing lifestyle scene and visible during the action.",
            _ => string.Empty
        };
        return string.Join(" ", new[] { product, templateGuidance }.Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    /// <summary>The word a garment is called in the fixed garment shots (ripple-and-turn showcase, detail push-in), or null for a product that is not worn.</summary>
    private static string? GarmentNoun(string productType) => productType switch
    {
        "T-shirt" => "shirt",
        "hoodie" => "hoodie",
        _ => null
    };

    private static string NormalizeProductType(string productType) => productType.Trim().ToLowerInvariant() switch
    {
        "tshirt" or "t-shirt" or "t_shirt" => "T-shirt",
        "hoodie" => "hoodie",
        "mug" => "mug",
        "poster" => "poster",
        "tote_bag" or "tote bag" => "tote bag",
        "phone_case" or "phone case" => "phone case",
        "cap" => "cap",
        _ => "product"
    };

    /// <summary>How the person in a model photo has the product: worn, carried or held.</summary>
    private static string ProductRelation(string productType) => productType switch
    {
        "T-shirt" or "hoodie" => "wearing",
        "tote bag" => "carrying",
        "cap" => "wearing",
        _ => "holding"
    };

    private static string NaturalProductMotion(string productType) => productType switch
    {
        "T-shirt" or "hoodie" => "The garment moves naturally with the body, forming small folds where the fabric bends.",
        "tote bag" => "The bag and any visible straps move naturally while maintaining their established relationship to the model.",
        "cap" => "The cap stays on the head and moves with it, keeping its shape and the angle of its brim.",
        "mug" or "poster" or "phone case" => "The product keeps its rigid shape and its established position relative to the person or surroundings.",
        _ => "The product moves naturally with the scene while preserving its shape and established position."
    };

    private static string DetailSubjectMotion(string productType) => productType switch
    {
        "T-shirt" or "hoodie" => "Gentle breathing causes small movement in the visible torso and existing fabric folds.",
        "tote bag" => "The model breathes gently; any small bag or strap movement follows its existing contact with the model.",
        "cap" => "The model breathes gently; the cap stays still on the head with its front panel to the camera.",
        "mug" or "poster" or "phone case" => "The model breathes gently while the product keeps its rigid shape and established placement.",
        _ => "The model breathes gently while the product retains its existing shape and placement."
    };

    public static AiVideoSceneOptions ApplyDefaults(AiVideoTemplateDefinition template, AiVideoSceneOptions options, string? modelKey = null)
    {
        string Value(string key, string value, string fallback) =>
            template.AllowedSettings.TryGetValue(key, out var allowed) && allowed.Contains(value, StringComparer.Ordinal)
                ? value
                : fallback;
        var defaults = ResolveDefaults(template, options.SubtemplateCode);
        var subtemplate = ResolveSubtemplate(template, options.SubtemplateCode);
        var subtemplateCode = subtemplate?.Code;
        if (AiVideoModel.UsesStructuredPrompt(modelKey) && !AiVideoPromptRules.IsRequested(options) &&
            template.Code == "lifestyle_in_use" && subtemplate is { Code: "natural_motion" or "profile_tracking" } &&
            subtemplate.BasePrompt == BuiltIns["lifestyle_in_use"].Subtemplates!
                .Single(item => item.Code == subtemplate.Code).BasePrompt)
        {
            // These are effective controls, not just wording overrides: snapshot and prompt agree.
            // P1 retains its existing normalized template controls for isolated action-plan tests.
            defaults = defaults with { CameraAngle = "source_view", Lighting = "source_image" };
        }
        if (!AdvancedControlsEnabled)
            return options with
            {
                TemplateCode = template.Code,
                SubtemplateCode = subtemplateCode,
                Framing = defaults.Framing,
                CameraAngle = defaults.CameraAngle,
                CameraMovement = defaults.CameraMovement,
                SubjectMotion = defaults.SubjectMotion,
                MotionIntensity = defaults.MotionIntensity,
                Lighting = defaults.Lighting,
                ExtraInstructions = null
            };
        return options with
        {
            TemplateCode = template.Code,
            SubtemplateCode = subtemplateCode,
            Framing = Value("framing", options.Framing, defaults.Framing),
            CameraAngle = Value("cameraAngle", options.CameraAngle, defaults.CameraAngle),
            CameraMovement = Value("cameraMovement", options.CameraMovement, defaults.CameraMovement),
            SubjectMotion = Value("subjectMotion", options.SubjectMotion, defaults.SubjectMotion),
            MotionIntensity = Value("motionIntensity", options.MotionIntensity, defaults.MotionIntensity),
            Lighting = Value("lighting", options.Lighting, defaults.Lighting),
            ExtraInstructions = string.IsNullOrWhiteSpace(options.ExtraInstructions) ? null : options.ExtraInstructions.Trim()
        };
    }

    internal static AiVideoSceneOptions ResolveDefaults(AiVideoTemplateDefinition template, string? requestedCode) =>
        ResolveSubtemplate(template, requestedCode)?.Defaults ?? template.Defaults;

    internal static AiVideoSubtemplateDefinition? ResolveSubtemplate(AiVideoTemplateDefinition template, string? requestedCode)
    {
        if (template.Subtemplates is not { Count: > 0 }) return null;
        var code = string.IsNullOrWhiteSpace(requestedCode) ? template.DefaultSubtemplateCode : requestedCode;
        return template.Subtemplates.FirstOrDefault(item => item.Code == code)
            ?? template.Subtemplates.FirstOrDefault(item => item.Code == template.DefaultSubtemplateCode)
            ?? template.Subtemplates[0];
    }

    private static IReadOnlyDictionary<string, AiVideoTemplateDefinition> ReadPersisted(IEnumerable<VideoTemplate>? rows)
    {
        if (rows == null) return new Dictionary<string, AiVideoTemplateDefinition>(StringComparer.Ordinal);
        var result = new Dictionary<string, AiVideoTemplateDefinition>(StringComparer.Ordinal);
        foreach (var row in rows.Where(row => row.IsActive == true && row.Code != null)
                     .OrderBy(row => row.Code, StringComparer.Ordinal)
                     .ThenBy(row => row.TemplateVersion))
        {
            try
            {
                using var document = JsonDocument.Parse(row.EffectsConfig);
                if (!document.RootElement.TryGetProperty("aiVideo", out var definitionElement)) continue;
                var definition = definitionElement.Deserialize<AiVideoTemplateDefinition>(WorkflowJson.Options);
                if (definition is not null && definition.Code == row.Code && definition.PromptVersion > 0 && !string.IsNullOrWhiteSpace(definition.BasePrompt))
                    result[row.Code!] = definition;
            }
            catch (JsonException)
            {
                // An invalid or older catalog row falls back to the last known built-in prompt.
            }
        }
        return result;
    }

    private static IReadOnlyDictionary<string, AiVideoTemplateDefinition> CreateBuiltIns()
    {
        static Dictionary<string, string[]> Settings(string[] framing, string[] angle, string[] movement, string[] subject, string[] lighting) => new(StringComparer.Ordinal)
        {
            ["framing"] = framing,
            ["cameraAngle"] = angle,
            ["cameraMovement"] = movement,
            ["subjectMotion"] = subject,
            ["motionIntensity"] = ["subtle", "balanced"],
            ["lighting"] = lighting
        };

        var showcase = new AiVideoTemplateDefinition("cinematic_product_showcase", "Cinematic Product Showcase",
            "A polished product hero shot with controlled camera movement.", 5,
            "Create one continuous premium e-commerce hero shot from the approved source image. The selected {{CAMERA_MOVEMENT}} is the primary visible action: it begins in the first frame and continues smoothly for the full {{DURATION}} seconds from {{CAMERA_ANGLE}}, using {{FRAMING}}. Keep the product itself still and preserve its exact identity and artwork while the camera moves. {{LIGHTING}} Use realistic materials, coherent background parallax, clean commercial composition and natural shadows. Camera motion intensity is {{MOTION_INTENSITY}}.",
            false, false, Settings(["wide", "medium", "medium_close", "close_up"], ["eye_level", "three_quarter", "low_angle", "top_down"], ["locked", "push_in", "pull_back", "pan_left", "pan_right"], ["none", "minimal"], ["soft_studio", "bright_clean", "cool_modern", "moody_cinematic"]),
            new(TemplateCode: "cinematic_product_showcase", DurationSeconds: 4, Framing: "medium", CameraAngle: "three_quarter", CameraMovement: "push_in", SubjectMotion: "none", MotionIntensity: "subtle", Lighting: "soft_studio"));

        var macro = new AiVideoTemplateDefinition("macro_detail_reveal", "Macro Detail Reveal",
            "A close commercial view of the printed artwork and material texture.", 3,
            "Create one continuous photorealistic macro commercial shot from the approved detail image. The selected {{CAMERA_MOVEMENT}} is the primary visible action and continues smoothly across the artwork for the full {{DURATION}} seconds from {{CAMERA_ANGLE}}, using {{FRAMING}}. Keep the focus plane locked to the printed surface so fine material texture, print edges and all visible lettering remain sharp and readable while the camera moves. {{LIGHTING}} Use controlled reflections without glare or focus hunting. Keep the artwork physically attached to the product. Camera motion intensity is {{MOTION_INTENSITY}}.",
            false, true, Settings(["macro", "close_up"], ["top_down", "three_quarter", "eye_level"], ["locked", "push_in", "pan_left", "pan_right"], ["none"], ["soft_studio", "bright_clean", "moody_cinematic"]),
            new(TemplateCode: "macro_detail_reveal", DurationSeconds: 4, Framing: "macro", CameraAngle: "three_quarter", CameraMovement: "pan_right", SubjectMotion: "none", MotionIntensity: "subtle", Lighting: "soft_studio"));

        var glide = new AiVideoTemplateDefinition(FabricGlideCode, "Fabric Glide Detail",
            "A slow, curved close-up camera glide around the collar and shoulder fabric.", 2,
            "Create one continuous photorealistic close-up product shot from the approved source image. The camera performs {{CAMERA_MOVEMENT}} along a short, gentle curve around one product detail for the full {{DURATION}} seconds from {{CAMERA_ANGLE}}, using {{FRAMING}}, keeping that detail centred and in focus. Keep the material texture, seams and any visible print sharp while the camera moves. {{LIGHTING}} Camera motion intensity is {{MOTION_INTENSITY}}.",
            false, false, Settings(["close_up", "medium_close"], ["eye_level", "three_quarter"], ["orbit_right", "orbit_left", "pan_right"], ["none", "minimal"], ["soft_studio", "bright_clean", "moody_cinematic"]),
            new(TemplateCode: FabricGlideCode, DurationSeconds: 6, Framing: "close_up", CameraAngle: "eye_level", CameraMovement: "orbit_right", SubjectMotion: "minimal", MotionIntensity: "subtle", Lighting: "soft_studio"));

        var glideReference = new AiVideoTemplateDefinition(FabricGlideReferenceCode, "Fabric Glide Detail",
            "A slow, curved close-up camera glide around the collar and shoulder fabric, made from the mock-up as a reference image.", 1,
            "Create one continuous photorealistic close-up product shot of the product shown in reference image 1, which is a product photo and not the first frame. The camera performs {{CAMERA_MOVEMENT}} along a short, gentle curve around one product detail for the full {{DURATION}} seconds from {{CAMERA_ANGLE}}, using {{FRAMING}}, keeping that detail centred and in focus. Match the product's color, material, construction and any visible print to the reference image. {{LIGHTING}} Camera motion intensity is {{MOTION_INTENSITY}}.",
            false, false, Settings(["close_up", "medium_close"], ["eye_level", "three_quarter"], ["orbit_right", "orbit_left", "pan_right"], ["none", "minimal"], ["soft_studio", "bright_clean", "moody_cinematic"]),
            new(TemplateCode: FabricGlideReferenceCode, DurationSeconds: 6, Framing: "close_up", CameraAngle: "eye_level", CameraMovement: "orbit_right", SubjectMotion: "minimal", MotionIntensity: "subtle", Lighting: "soft_studio"));

        var macroReference = new AiVideoTemplateDefinition(MacroDetailReferenceCode, "Macro Detail Reveal",
            "A close commercial view of the printed artwork and fabric texture, made from the mock-up as a reference image.", 1,
            "Create one continuous photorealistic close-up product shot of the printed artwork on the product shown in reference image 1, which is a product photo and not the first frame. The selected {{CAMERA_MOVEMENT}} continues smoothly for the full {{DURATION}} seconds from {{CAMERA_ANGLE}}, using {{FRAMING}}. Match the product's color and material and the artwork's exact letters, shapes and colors to the reference image, keeping fine texture and print edges sharp. {{LIGHTING}} Camera motion intensity is {{MOTION_INTENSITY}}.",
            false, false, Settings(["macro", "close_up"], ["top_down", "three_quarter", "eye_level"], ["locked", "push_in", "pan_left", "pan_right"], ["none", "minimal"], ["soft_studio", "bright_clean", "moody_cinematic"]),
            new(TemplateCode: MacroDetailReferenceCode, DurationSeconds: 4, Framing: "close_up", CameraAngle: "eye_level", CameraMovement: "push_in", SubjectMotion: "minimal", MotionIntensity: "subtle", Lighting: "soft_studio"));

        var fabricOrbit = new AiVideoTemplateDefinition(FabricOrbitReferenceCode, "Fabric Orbit Close-Up",
            "A close-up of the upper part of the product while the camera circles slowly around it from the front to its side, showing its profile and full shape, made from the mock-up as a reference image and filmed in the shared background.", 1,
            "Create one continuous {{DURATION}}-second close-up of the upper part of the product shown in reference image 1, which is a product photo and not the first frame. The camera performs {{CAMERA_MOVEMENT}} around the product at {{CAMERA_ANGLE}}, using {{FRAMING}}, from its front to close to its side, while the product holds its place. Match the product's color, material, construction and the exact letters, shapes and colors of its printed design to the reference image. {{LIGHTING}}",
            false, false, Settings(["close_up", "medium_close"], ["eye_level", "three_quarter"], ["orbit_right", "orbit_left"], ["none", "minimal"], ["soft_studio", "bright_clean", "moody_cinematic"]),
            new(TemplateCode: FabricOrbitReferenceCode, DurationSeconds: 6, Framing: "close_up", CameraAngle: "eye_level", CameraMovement: "orbit_right", SubjectMotion: "none", MotionIntensity: "subtle", Lighting: "soft_studio"));

        var lightsOn = new AiVideoTemplateDefinition(LightsOnRevealCode, "Lights On Reveal",
            "The product opens in the dark, the light comes on at about 1 second and the camera pushes in, made from the mock-up as a reference image and filmed in the shared background.", 1,
            "Create one continuous {{DURATION}}-second lights-on reveal of the product shown in reference image 1, which is a photo and not the first frame. The shot opens dim, as if the lights are off; at about 1 second the light comes on and reveals the product, while the camera performs {{CAMERA_MOVEMENT}} at {{CAMERA_ANGLE}}, using {{FRAMING}}, from the first frame to the last. Match the product's color, material and printed design to the reference image. {{LIGHTING}}",
            false, false, Settings(["wide", "medium", "medium_close"], ["eye_level", "three_quarter"], ["push_in", "locked"], ["none", "minimal"], ["soft_studio", "bright_clean", "moody_cinematic"]),
            new(TemplateCode: LightsOnRevealCode, DurationSeconds: 6, Framing: "medium", CameraAngle: "eye_level", CameraMovement: "push_in", SubjectMotion: "none", MotionIntensity: "subtle", Lighting: "soft_studio"));

        const string onModelNaturalPrompt = "Create one continuous {{DURATION}}-second product-on-model fashion video of the person and product shown in reference image 1, which is a photo and not the first frame. The person takes one short, relaxed step toward the camera, then glances to the side, while the camera performs {{CAMERA_MOVEMENT}} at {{CAMERA_ANGLE}}, using {{FRAMING}}. Match the person's identity and the product's color, fit and printed design to the reference image. {{LIGHTING}}";
        const string onModelFabricPrompt = "Create one continuous {{DURATION}}-second close-up of one detail of the product worn or held by the person shown in reference image 1, which is a photo and not the first frame, framed below the chin. The camera performs {{CAMERA_MOVEMENT}} around that detail at {{CAMERA_ANGLE}}, keeping it centred and in focus. Match the product's color, fabric and printed design to the reference image. {{LIGHTING}}";
        const string onModelBrandPrompt = "Create one continuous {{DURATION}}-second brand-focused fashion video of the person and product shown in reference image 1, which is a photo and not the first frame. The person gently lifts their gaze and chin while the camera performs {{CAMERA_MOVEMENT}} at {{CAMERA_ANGLE}}, keeping the head and the product's design in frame together. Match the person's identity and the product's printed design to the reference image. {{LIGHTING}}";
        const string onModelProfilePrompt = "Create one continuous {{DURATION}}-second orbit shot of the person and product shown in reference image 1, which is a photo and not the first frame. The person holds one natural pose in one place while the camera performs {{CAMERA_MOVEMENT}} around them, from an angled three-quarter view of their right side to close to a side profile. Match the person's identity and the product's color, fit and printed design to the reference image. {{LIGHTING}}";
        var onModelNaturalDefaults = new AiVideoSceneOptions(TemplateCode: ProductOnModelReferenceCode, SubtemplateCode: "natural_motion", DurationSeconds: 6, Framing: "medium", CameraAngle: "eye_level", CameraMovement: "push_in", SubjectMotion: "natural", MotionIntensity: "subtle", Lighting: "soft_studio");
        var onModelReference = new AiVideoTemplateDefinition(ProductOnModelReferenceCode, "Product On Model",
            "Product-on-model shots made from the model photo as a reference image and filmed in the shared background.", 1,
            onModelNaturalPrompt,
            true, false, Settings(["wide", "medium", "medium_close", "close_up"], ["eye_level", "three_quarter"], ["push_in", "locked", "gentle_tracking", "orbit_right"], ["minimal", "natural"], ["soft_studio", "bright_clean", "warm_natural"]),
            onModelNaturalDefaults,
            Subtemplates:
            [
                new("natural_motion", "Natural Motion", "One relaxed step toward the camera and a glance aside, with a slow camera push.", onModelNaturalPrompt, onModelNaturalDefaults),
                new("fabric_detail", "Fabric Detail Close-Up", "A close-up of one detail of the product below the chin, with a slow, small camera arc to the right.", onModelFabricPrompt,
                    onModelNaturalDefaults with { SubtemplateCode = "fabric_detail", Framing = "close_up", CameraMovement = "orbit_right", SubjectMotion = "minimal" }),
                new("brand_focus", "Brand Focus", "A medium close-up that keeps the design and the head in frame while the model lifts their gaze, with a slow camera push.", onModelBrandPrompt,
                    onModelNaturalDefaults with { SubtemplateCode = "brand_focus", Framing = "medium_close", SubjectMotion = "minimal" }),
                new("profile_tracking", "Profile Tracking", "Opens on an angled three-quarter view of the model's side, then the camera circles slowly to the right to close to a side profile.", onModelProfilePrompt,
                    onModelNaturalDefaults with { SubtemplateCode = "profile_tracking", CameraMovement = "orbit_right", SubjectMotion = "minimal" })
            ],
            DefaultSubtemplateCode: "natural_motion");

        var showcaseReference = new AiVideoTemplateDefinition(ShowcaseReferenceCode, "Cinematic Product Showcase",
            "A polished hero shot of the product, made from the mock-up as a reference image.", 1,
            "Create one continuous premium e-commerce hero shot of the product shown in reference image 1, which is a product photo and not the first frame. The selected {{CAMERA_MOVEMENT}} continues smoothly for the full {{DURATION}} seconds from {{CAMERA_ANGLE}}, using {{FRAMING}}. Match the product's color, material, construction and the exact letters, shapes and colors of its printed design to the reference image. {{LIGHTING}} Use realistic materials, clean commercial composition and natural shadows. Camera motion intensity is {{MOTION_INTENSITY}}.",
            false, false, Settings(["wide", "medium", "medium_close", "close_up"], ["eye_level", "three_quarter", "low_angle", "top_down"], ["locked", "push_in", "pull_back", "pan_left", "pan_right"], ["none", "minimal"], ["soft_studio", "bright_clean", "cool_modern", "moody_cinematic"]),
            new(TemplateCode: ShowcaseReferenceCode, DurationSeconds: 6, Framing: "medium", CameraAngle: "eye_level", CameraMovement: "locked", SubjectMotion: "minimal", MotionIntensity: "subtle", Lighting: "soft_studio"));

        const string naturalMotionPrompt = "Create one continuous {{DURATION}}-second live-action product-on-model fashion advertisement from the approved source image. {{PRODUCT_CONTEXT}} {{NATURAL_MOTION}} The camera performs {{CAMERA_MOVEMENT}} at {{CAMERA_ANGLE}}, starting immediately and continuing in a steady, uninterrupted glide throughout the shot. Begin in {{FRAMING}} and keep the change in framing small; keep the model's head and product artwork in frame when visible in the opening image. {{LIGHTING}} Preserve the source setting and natural shadows.";
        const string fabricDetailPrompt = "Create one continuous {{DURATION}}-second live-action editorial product-detail advertisement using the approved source image as the opening frame. {{PRODUCT_CONTEXT}} Follow the same visible product detail already emphasized by the opening crop throughout the shot. Preserve that region's existing texture, construction and any visible print edges or lettering. Do not switch to a different detail or add features absent from the source. {{DETAIL_MOTION}} From the first frame, the camera performs {{CAMERA_MOVEMENT}}, starting from {{CAMERA_ANGLE}}. Keep the movement stabilized with small amplitude at slow speed, gentle starts and stops, and approximately constant height, distance, focal length and detail scale. Keep the lens aimed at the same product region, allowing natural perspective and restrained background parallax. Shorten any camera arc when the crop is tight and stop before passing behind the shoulder or revealing the back. Keep focus on the same product surface throughout, without a focus pull, zoom or sudden reframing. Preserve the background and setting shown in the source image. {{LIGHTING}}";
        const string brandFocusPrompt = "Create one continuous {{DURATION}}-second live-action brand-focused product-on-model fashion advertisement using the approved source image as the opening frame. {{PRODUCT_CONTEXT}} Keep the product's existing artwork, lettering or logo as the visual focus. If no branding is visible, emphasize the existing silhouette, colors and construction instead. Keep the design area visible in the opening image inside the frame and in focus throughout. Do not invent branding or reveal design areas absent from the source. {{BRAND_MOTION}} From the first frame, the camera performs {{CAMERA_MOVEMENT}}, continuing in a steady, uninterrupted glide. Keep the approach shallow so the visible design stays within the frame. Maintain {{CAMERA_ANGLE}}, without orbiting around the model or shifting focus away from the product. Preserve the background and setting shown in the source image. {{LIGHTING}}";
        const string profileTrackingPrompt = "Create one continuous {{DURATION}}-second live-action product-on-model fashion advertisement using the approved source image as the opening frame. {{PRODUCT_CONTEXT}} {{PROFILE_MOTION}} From the first frame, the camera moves around the model toward the right-hand side of the opening image along a short, shallow arc, at a steady, measured pace, with clearly visible progress throughout the shot. Begin moving immediately and continue in one smooth, uninterrupted glide, without pausing, speeding up or slowing down. Keep approximately the same camera height and distance. Keep the lens aimed at the upper torso and the product in focus as the viewing angle changes. Maintain approximately the same framing throughout the arc. Preserve the background and setting shown in the source image. Any visible design remains unchanged and attached to the same area of the garment. As the camera moves around the model, view the design from the changing camera angle. Do not redraw, stretch or rearrange the design. {{LIGHTING}}";
        const string naturalMotionStartFramePrompt = "Create a photorealistic medium eye-level fashion keyframe. The model faces mostly forward with a slight three-quarter turn, feet planted, relaxed shoulders and natural arms that do not cover the garment or artwork. Keep the full torso, product silhouette and visible design clear in warm editorial light.";
        const string fabricDetailStartFramePrompt = "Create a photorealistic close editorial keyframe of one real product detail visible in the source image, retaining its relationship to the model. Keep existing texture, construction, print edges, lettering and colors clear. Preserve the source viewing direction, lighting and setting. Do not invent stitching, artwork or material features.";
        const string brandFocusStartFramePrompt = "Create a photorealistic medium-close product-on-model keyframe using the source image as the reference. Frame the existing visible artwork, lettering or logo clearly; if none is visible, emphasize the product's real silhouette and colors. Keep hands from covering the design where the source pose allows. Preserve the source viewing direction, lighting, setting and natural product shape. Do not add branding or complete hidden design areas.";
        const string profileTrackingStartFramePrompt = "Create a photorealistic fashion keyframe using the source image as the reference. The model stands comfortably, facing mostly forward with relaxed shoulders and arms away from the garment design. Keep the visible garment front and artwork clear, with space around the model for a short camera arc. Preserve the source setting and lighting. No walking pose.";
        var naturalMotionDefaults = new AiVideoSceneOptions(TemplateCode: "lifestyle_in_use", SubtemplateCode: "natural_motion", DurationSeconds: 4, Framing: "medium", CameraAngle: "eye_level", CameraMovement: "push_in", SubjectMotion: "minimal", MotionIntensity: "subtle", Lighting: "warm_natural");
        var fabricDetailDefaults = new AiVideoSceneOptions(TemplateCode: "lifestyle_in_use", SubtemplateCode: "fabric_detail", DurationSeconds: 4, Framing: "close_up", CameraAngle: "source_view", CameraMovement: "orbit_right", SubjectMotion: "minimal", MotionIntensity: "subtle", Lighting: "source_image");
        var brandFocusDefaults = new AiVideoSceneOptions(TemplateCode: "lifestyle_in_use", SubtemplateCode: "brand_focus", DurationSeconds: 4, Framing: "medium", CameraAngle: "source_view", CameraMovement: "push_in", SubjectMotion: "minimal", MotionIntensity: "subtle", Lighting: "source_image");
        var profileTrackingDefaults = new AiVideoSceneOptions(TemplateCode: "lifestyle_in_use", SubtemplateCode: "profile_tracking", DurationSeconds: 4, Framing: "medium", CameraAngle: "three_quarter", CameraMovement: "orbit_right", SubjectMotion: "minimal", MotionIntensity: "subtle", Lighting: "source_image");
        var lifestyle = new AiVideoTemplateDefinition("lifestyle_in_use", "Product On Model",
            "Fashion videos that keep the exact product naturally presented on the model.", 12,
            naturalMotionPrompt,
            true, false, Settings(["wide", "medium", "medium_close", "close_up"], ["eye_level", "three_quarter", "source_view"], ["locked", "push_in", "gentle_tracking", "orbit_right"], ["minimal", "natural"], ["warm_natural", "golden_hour", "bright_clean", "source_image"]),
            naturalMotionDefaults,
            Subtemplates:
            [
                new("natural_motion", "Natural Motion", "A balanced fashion shot with restrained model movement and a slow camera push.", naturalMotionPrompt, naturalMotionDefaults, naturalMotionStartFramePrompt),
                new("fabric_detail", "Fabric Detail Close-Up", "A slow, small camera arc to frame-right around one existing product detail, keeping its scale and focus stable.", fabricDetailPrompt, fabricDetailDefaults, fabricDetailStartFramePrompt),
                new("brand_focus", "Brand Focus", "A shallow camera approach that keeps the existing visible design or product silhouette in focus.", brandFocusPrompt, brandFocusDefaults, brandFocusStartFramePrompt),
                new("profile_tracking", "Profile Tracking", "A slow, smooth, shallow camera arc to frame-right, stopping before the view passes behind the model.", profileTrackingPrompt, profileTrackingDefaults, profileTrackingStartFramePrompt)
            ],
            DefaultSubtemplateCode: "natural_motion");

        var ugc = new AiVideoTemplateDefinition("creator_pov_ugc", "Creator POV / UGC",
            "An authentic creator-style product demonstration with a phone-camera feel.", 3,
            "Create an authentic creator-style product demonstration featuring the person already visible in the approved source image. Use a realistic phone-camera aesthetic in {{FRAMING}}, {{CAMERA_ANGLE}} composition. The camera uses {{CAMERA_MOVEMENT}} with controlled micro-movement. The creator naturally presents the exact product toward the camera and avoids deliberately hiding its main design; natural hand overlap, folds, and perspective are allowed when product identity remains stable. {{LIGHTING}} Maintain candid UGC realism, accurate anatomy and stable product details. There is no dialogue, lip-sync or exaggerated performance. Create a {{DURATION}}-second shot.",
            true, false, Settings(["medium_close", "close_up"], ["eye_level", "three_quarter"], ["locked", "push_in", "subtle_handheld"], ["minimal", "natural"], ["bright_clean", "warm_natural"]),
            new(TemplateCode: "creator_pov_ugc", DurationSeconds: 4, Framing: "close_up", CameraAngle: "eye_level", CameraMovement: "subtle_handheld", SubjectMotion: "natural", MotionIntensity: "subtle", Lighting: "bright_clean"));

        var story = new AiVideoTemplateDefinition("everyday_story_moment", "Everyday Story Moment",
            "A warm, grounded everyday scene centered on the product.", 3,
            "Create a warm, emotionally grounded everyday moment centered on the person or people already visible in the approved source image and the exact product. The person performs {{PRODUCT_ACTION}} while the camera observes with {{CAMERA_MOVEMENT}} from {{CAMERA_ANGLE}}, using {{FRAMING}}. {{LIGHTING}} Use a natural expression, restrained movement and intimate commercial storytelling. Keep product identity stable and recognizable whenever it is naturally visible; do not require artificial full visibility in every frame. Create a {{DURATION}}-second shot.",
            true, false, Settings(["wide", "medium", "medium_close"], ["eye_level", "three_quarter"], ["locked", "gentle_tracking", "push_in"], ["minimal", "natural"], ["warm_natural", "golden_hour", "moody_cinematic"]),
            new(TemplateCode: "everyday_story_moment", DurationSeconds: 4, Framing: "medium", CameraAngle: "eye_level", CameraMovement: "gentle_tracking", SubjectMotion: "natural", MotionIntensity: "subtle", Lighting: "golden_hour"));

        var reveal = new AiVideoTemplateDefinition("signature_product_reveal", "Signature Product Reveal",
            "A restrained cinematic reveal that finishes on a clean hero frame.", 2,
            "Create a high-impact cinematic reveal of the exact product already shown in the approved source image. Begin from the supplied composition. The camera performs {{CAMERA_MOVEMENT}} from {{CAMERA_ANGLE}}, using {{FRAMING}}, while a restrained lighting transition reveals the product silhouette and artwork. Finish on a clean, stable hero frame suitable for an opening hook or closing shot. {{LIGHTING}} Avoid materialization, particles, smoke, liquid effects and product transformation. Product motion is {{SUBJECT_MOTION}}; camera motion intensity is {{MOTION_INTENSITY}}. Create a {{DURATION}}-second shot.",
            false, false, Settings(["medium", "medium_close", "close_up"], ["three_quarter", "low_angle", "eye_level"], ["locked", "push_in", "orbit_left", "orbit_right"], ["none", "minimal"], ["moody_cinematic", "soft_studio", "cool_modern"]),
            new(TemplateCode: "signature_product_reveal", DurationSeconds: 4, Framing: "medium_close", CameraAngle: "three_quarter", CameraMovement: "orbit_left", SubjectMotion: "minimal", MotionIntensity: "balanced", Lighting: "moody_cinematic"));

        return new[] { showcase, showcaseReference, macro, macroReference, glide, glideReference, lifestyle, onModelReference, lightsOn, fabricOrbit, ugc, story, reveal }.ToDictionary(item => item.Code, StringComparer.Ordinal);
    }

    private static string Framing(string value) => value switch
    {
        "wide" => "a wide composition",
        "medium_close" => "a medium close-up composition",
        "close_up" => "a close-up composition",
        "macro" => "a macro close-up composition",
        _ => "a medium composition"
    };
    private static string CameraAngle(string value) => value switch
    {
        "source_view" => "the viewing direction established by the opening image",
        "top_down" => "a top-down camera angle",
        "low_angle" => "a subtle low camera angle",
        "three_quarter" => "a three-quarter camera angle",
        _ => "an eye-level camera angle"
    };
    private static string CameraMovement(string value) => value switch
    {
        "locked" => "a locked-off camera",
        "pull_back" => "a slow, smooth pull-back",
        "orbit_left" => "a restrained cinematic orbit to the left",
        "orbit_right" => "a restrained cinematic orbit to the right",
        "pan_left" => "a slow horizontal camera pan to the left",
        "pan_right" => "a slow horizontal camera pan to the right",
        "gentle_tracking" => "gentle tracking movement",
        "subtle_handheld" => "subtle controlled handheld movement",
        _ => "a slow, smooth cinematic push-in"
    };
    private static string StableStudioCameraMovement(string value) => value switch
    {
        "locked" => "locked-off camera",
        "pull_back" => "pull-back",
        "pan_left" => "a smooth horizontal pan to the left",
        "pan_right" => "a smooth horizontal pan to the right",
        _ => "push-in"
    };
    private static string StableStudioCameraGuidance(string value, string intensity)
    {
        var amount = MotionAmount(intensity);
        return value switch
        {
            "locked" => "Keep the camera locked off with no reframing.",
            "pull_back" => $"Pull the camera back continuously at a constant speed for the entire shot; the product becomes about {amount}% smaller by the final frame while remaining fully visible.",
            "pan_left" => $"From the opening frame, pan the camera left continuously at a constant speed for the entire shot. Show visible horizontal background motion and natural parallax; the product shifts gradually toward the right side of frame, ending about {amount}% from its starting composition.",
            "pan_right" => $"From the opening frame, pan the camera right continuously at a constant speed for the entire shot. Show visible horizontal background motion and natural parallax; the product shifts gradually toward the left side of frame, ending about {amount}% from its starting composition.",
            _ => $"Push the camera in continuously at a constant speed for the entire shot; the product becomes about {amount}% larger by the final frame while remaining fully visible."
        };
    }

    private static string ShowcaseCameraGuidance(string value, string intensity)
    {
        var amount = MotionAmount(intensity);
        return value switch
        {
            "locked" => "Keep the camera locked off; allow only restrained natural shadow or material movement.",
            "pull_back" => $"Pull back continuously so the product becomes about {amount}% smaller by the final frame.",
            "pan_left" => $"Pan left continuously with visible background parallax; the product ends about {amount}% to the right of its starting position in the composition.",
            "pan_right" => $"Pan right continuously with visible background parallax; the product ends about {amount}% to the left of its starting position in the composition.",
            _ => $"Push in continuously so the product becomes about {amount}% larger by the final frame."
        };
    }

    private static int MotionAmount(string intensity) => intensity == "balanced" ? 16 : 10;
    private static string SubjectMotion(string value) => value switch
    {
        "none" => "none; keep the product still",
        "natural" => "small, believable natural movement",
        _ => "minimal and restrained"
    };
    private static string MotionIntensity(string value) => value == "balanced" ? "balanced and controlled" : "subtle";
    private static string Lighting(string value) => value switch
    {
        "source_image" => "Preserve the lighting shown in the source image.",
        "bright_clean" => "Bright, clean natural lighting with clear product visibility.",
        "warm_natural" => "Warm natural light with soft, realistic shadows.",
        "golden_hour" => "Soft golden-hour light with gentle warm highlights.",
        "cool_modern" => "Cool modern studio lighting with restrained reflections.",
        "moody_cinematic" => "Controlled moody cinematic lighting that keeps the artwork readable.",
        _ => "Soft studio lighting creates gentle highlights and natural shadows."
    };
    private static string ProductAction(string productType) => productType.ToLowerInvariant() switch
    {
        "mug" => "gently lift or place the mug",
        "tote bag" => "walk slowly or adjust the tote strap",
        "cap" => "turn the head slightly or touch the brim of the cap",
        "phone case" => "naturally tilt or hold the phone",
        "poster" => "stand beside or subtly gesture toward the poster",
        "t-shirt" or "hoodie" => "make a slight body turn or subtle sleeve adjustment",
        _ => "make a small natural movement while keeping the product visible"
    };
}
