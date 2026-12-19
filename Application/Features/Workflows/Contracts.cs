using System.Text.Json;

namespace APCS.Application.Features.Workflows;

public static class WorkflowJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Read<T>(string value) => JsonSerializer.Deserialize<T>(value, Options)
        ?? throw new InvalidOperationException("Invalid persisted workflow data.");
    public static T Config<T>(WorkflowNode node) => node.Config.Deserialize<T>(Options)
        ?? throw new JsonException("Missing node configuration.");
    public static string Hash(string value) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}

/// <summary>Duration rules for videos created after the Etsy policy update.</summary>
public static class VideoDurationPolicy
{
    public const int CurrentVersion = 2;
    public const int MinimumVideoSeconds = 5;
    public const int MaximumVideoSeconds = 15;
    public const int MinimumAiSceneSeconds = 4;
    public const int FramesPerSecond = 30;
    public const int MinimumVideoFrames = MinimumVideoSeconds * FramesPerSecond;
    public const int MaximumVideoFrames = MaximumVideoSeconds * FramesPerSecond;
}

public sealed record Point(double X = .5, double Y = .5);
public sealed record Region(double X, double Y, double Width, double Height);
public sealed record MockupRegions(Point? FocalPoint = null, Region? Product = null, Region? Artwork = null,
    Region? Detail = null, AiStudioFrameMetadata? StudioFrame = null);
public sealed record WorkflowNode(string Id, string Type, string Label, Point Position, JsonElement Config);
public sealed record WorkflowEdge(string Id, string Source, string Target, IReadOnlyList<Point>? Waypoints = null);
public sealed record WorkflowDefinition(int Version, IReadOnlyList<WorkflowNode> Nodes, IReadOnlyList<WorkflowEdge> Edges, JsonElement? Viewport = null);
public sealed record SaveWorkflowRequest(string Name, string Description, WorkflowDefinition Definition, long? ExpectedRevision = null);
public sealed record WorkflowResponse(Guid Id, string Name, string Description, int NodeCount, long Revision, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, WorkflowDefinition Definition);
public sealed record ProductInputConfig(Guid BatchId, Guid ProductId);
public sealed record MockupConfig(IReadOnlyList<Guid>? MockupIds = null, string? ArtworkGroupKey = null);
public sealed record StandardOptions(string MotionPreset = "zoom", string Crop = "safe", string Transition = "none");
public sealed record StandardSceneOptions(Guid MockupId, Region? StartCrop = null, Region? EndCrop = null, Region? BaseCrop = null,
    double StartScale = 1, double EndScale = 1, double StartRotation = 0, double EndRotation = 0);
public sealed record AiVideoSceneOptions(
    Guid? MockupId = null,
    string TemplateCode = "cinematic_product_showcase",
    string? SubtemplateCode = null,
    int DurationSeconds = 5,
    string Framing = "medium",
    string CameraAngle = "three_quarter",
    string CameraMovement = "push_in",
    string SubjectMotion = "none",
    string MotionIntensity = "subtle",
    string Lighting = "soft_studio",
    string? ExtraInstructions = null,
    bool RightsConfirmed = false,
    string Mode = "ai",
    string? StartFrameMode = null,
    string? StudioLayout = null,
    Guid? StudioFrameId = null,
    string? StudioPrompt = null,
    IReadOnlyList<string>? StudioReferenceHashes = null,
    string? StandardMotionPreset = null,
    Region? StandardBaseCrop = null,
    Region? StandardStartCrop = null,
    Region? StandardEndCrop = null,
    double? StandardStartScale = null,
    double? StandardEndScale = null,
    double? StandardStartRotation = null,
    double? StandardEndRotation = null,
    int? DisplayDurationFrames = null,
    int? TrimStartFrames = null,
    int? TrimEndFrames = null,
    string? TransitionIn = null,
    int? TransitionDurationFrames = null,
    int? PromptRuleVersion = null,
    string? StartingState = null,
    string? PrimaryAction = null,
    string? EndingState = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? AiVideoModelKey = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Point? AiCropPosition = null,
    // Where a batch run finds this scene's image for each design; resolved to MockupId before planning.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    SceneSource? Source = null,
    // The seller's own wording of the scene's template prompt; null uses the template's. The product-preservation rules
    // are added after it either way.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? CustomPrompt = null);
/// <summary>
/// The image of a scene described without naming one product's mock-up, so one scene list fits every design of a
/// batch run. <see cref="Kind"/> is "template" (the mock-up made from <see cref="TemplateId"/>, in
/// <see cref="VariantKey"/> when given), "role" (the first approved mock-up with <see cref="Role"/>) or "same_as"
/// (the image of scene <see cref="RefScene"/>, an earlier scene).
/// </summary>
public sealed record SceneSource(string Kind, Guid? TemplateId = null, string? VariantKey = null, string? Role = null, int? RefScene = null);
/// <param name="Animation">
/// How the text comes in, lives and goes (one of <see cref="VideoOverlay.Animations"/>); null for the plain fade every overlay
/// had before text animations, left out of the JSON so the snapshots of those videos do not change.
/// </param>
public sealed record VideoOverlay(string Id, string Type, string Text, int StartFrame, int EndFrame, double X, double Y,
    string Align, string Preset, double FontScale, string TextColor, string BackgroundColor,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Animation = null)
{
    /// <summary>The text animations the composition draws (OVERLAY_ANIMATIONS in media-worker/src/video-composition.tsx).</summary>
    public static readonly IReadOnlySet<string> Animations = new HashSet<string>(
        ["fade", "pop", "slide_up", "bounce", "typewriter", "word_pop", "highlight", "neon", "stamp", "pulse", "shine", "glitch"],
        StringComparer.Ordinal);
}
public sealed record VideoMusicConfig(Guid TrackId, int StartFrame = 0, int SourceOffsetFrames = 0, double Volume = .25,
    int FadeInFrames = 15, int FadeOutFrames = 15, bool Loop = true, bool Muted = false);
public sealed record VideoEditConfig(int Version = 1, VideoMusicConfig? Music = null, IReadOnlyList<VideoOverlay>? Overlays = null);
public sealed record VideoOutputSpec(string Format, int Width, int Height, string AspectRatio);
public static class VideoOutputFormats
{
    public const string Default = "portrait";
    public static bool IsSupported(string format) => format is "square" or "portrait" or "landscape" or "classic_landscape" or "classic_portrait";
    /// <summary>Formats beyond square and portrait, which need the "all video formats" plan feature.</summary>
    public static bool NeedsAllFormats(string? format) => format is "landscape" or "classic_landscape" or "classic_portrait";
    /// <summary>The ratios MiniMax H3 makes image-to-video clips in; the first frame is cut to one of them.</summary>
    public static bool SupportsAiAspect(string? aspectRatio) => aspectRatio is "9:16" or "16:9" or "1:1" or "4:3" or "3:4";
    /// <summary>
    /// The ratio an AI scene's first frame is cut to and its clip is made in. MiniMax makes clips in the output's own
    /// ratio, so the renderer has nothing left to crop. A scene made by Veo (older videos) only knows 9:16 and 16:9.
    /// </summary>
    public static string AiSourceAspect(string? format, string? providerKey = null)
    {
        var spec = Resolve(format);
        if (providerKey is null || providerKey == AiVideoModel.ProviderKey) return spec.AspectRatio;
        return spec.Width > spec.Height ? "16:9" : "9:16";
    }
    public static VideoOutputSpec Resolve(string? format) => format switch
    {
        "square" => new("square", 1080, 1080, "1:1"),
        "portrait" => new("portrait", 1080, 1920, "9:16"),
        "landscape" => new("landscape", 1920, 1080, "16:9"),
        "classic_landscape" => new("classic_landscape", 1440, 1080, "4:3"),
        "classic_portrait" => new("classic_portrait", 1080, 1440, "3:4"),
        _ => new(Default, 1080, 1920, "9:16"),
    };
}
public sealed record AiShotOptions(string Coverage = "single_scene", string Concept = "product_cinematic", int SceneIndex = 0,
    Guid? MockupId = null, string? Prompt = null, bool RightsConfirmed = false, IReadOnlyList<Guid>? FullSceneMockupIds = null);
public sealed record GenerateVideoConfig(
    string Mode = "standard", string Target = "etsy", string Template = "auto", int DurationSeconds = 12,
    string AssetSelection = "automatic", IReadOnlyList<Guid>? SelectedMockupIds = null,
    IReadOnlyList<Guid>? SceneOrder = null, string TextOverlay = "", StandardOptions? StandardOptions = null,
    AiShotOptions? AiShotOptions = null, bool FallbackToStandard = true,
    IReadOnlyList<string?>? SceneMotionPresets = null, int? TemplateVersion = null, string OutputFormat = VideoOutputFormats.Default,
    IReadOnlyList<AiVideoSceneOptions>? AiScenes = null, string? AiGlobalInstructions = null,
    string AiStudioMode = "direct", string AiStudioLayout = "hanging_window",
    Guid? AiStudioSourceMockupId = null, Guid? AiStudioFrameId = null, Guid? AiCharacterModelId = null,
    Guid? SharedMockupId = null,
    IReadOnlyList<StandardSceneOptions>? StandardScenes = null, VideoEditConfig? VideoEdit = null,
    int DurationPolicyVersion = VideoDurationPolicy.CurrentVersion, string? AiVideoModelKey = null,
    // A batch run's answer when a design has no image for a scene: "hero" (its first approved mock-up, the default)
    // or "skip" (leave the scene out).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? MissingSourcePolicy = null,
    // Before a batch run, some products' own settings, set in Generate Video: every design of such a product renders
    // with them instead of the shared ones (see ForProduct).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<Guid, GenerateVideoConfig>? ProductConfigs = null,
    // The location every reference-to-video scene is filmed in (AiVideoBackgrounds); null uses the white cyclorama.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? AiBackgroundCode = null)
{
    /// <summary>The settings one product's videos use: its own when it has them, else these, without the other products'.</summary>
    public GenerateVideoConfig ForProduct(Guid productId) =>
        (ProductConfigs?.TryGetValue(productId, out var own) == true ? own : this) with { ProductConfigs = null };
}
public sealed record VideoTemplateRequirements(int MinimumAssets, bool RequiresDetail, int MinimumVariants);
public sealed record VideoTemplateCatalogItem(string Code, int Version, string Name, string Description,
    string? PreviewVideoUrl, int DefaultDurationSeconds, string DefaultTransition, string DefaultMotionPreset,
    VideoTemplateRequirements Requirements);
public sealed record VideoPackSceneDefinition(string Id, string Mode, int DurationSeconds,
    string? TemplateCode = null, string? SubtemplateCode = null, string? TransitionIn = null,
    int? TransitionDurationFrames = null, string? StandardMotionPreset = null);
public sealed record VideoPackDefinition(string Code, int Version, string Name, string Description,
    string? PreviewVideoUrl, int TotalDurationSeconds, bool RequiresCharacter, bool RequiresSharedMockup,
    IReadOnlyList<VideoPackSceneDefinition> Scenes);
public sealed record AiCharacterCatalogItem(Guid Id, string Code, string Name, string Continent, string Gender,
    short AgeMin, short AgeMax, string BodyType, string SkinTone, string Description, string ImageUrl,
    string PreviewUrl, bool IsDefault);
public sealed record CostRange(string Currency, decimal Minimum, decimal Maximum, string Note);
public sealed record VideoModeCapability(string Mode, bool Enabled, string Availability, string Description, bool SupportsFallback, CostRange? EstimatedCostRange = null);
public sealed record NodeCapability(string Type, bool Enabled, string Description);
public sealed record WorkflowCapabilities(int DefinitionVersion, IReadOnlyList<NodeCapability> Nodes, IReadOnlyList<VideoModeCapability> VideoModes);
public sealed record StartRunRequest(long ExpectedWorkflowRevision, string IdempotencyKey, Guid? ListingStreamId = null);
public sealed record RunActionRequest(long ExpectedRevision, string Action, Guid? VideoId = null, long? ReviewRevision = null,
    GenerateVideoConfig? Config = null, string? ExpectedStoryboardFingerprint = null, string? AiShotQuoteToken = null,
    int? SceneOrder = null, Guid? ListingStreamId = null);
public sealed record NodeRunResponse(Guid Id, string NodeId, string NodeType, string Status, int Attempt, string? Stage, int Progress, string? ErrorMessage, JsonElement Output);
public sealed record RunResponse(Guid Id, Guid WorkflowId, Guid ProductId, string Status, long Revision, long WorkflowRevision, DateTimeOffset CreatedAt, string? ErrorMessage, IReadOnlyList<NodeRunResponse> Nodes,
    Guid? RunGroupId = null, string? ArtworkGroupKey = null);
/// <summary>Identifies a previous workflow run that still has generated video versions available.</summary>
public sealed record VideoRunSummaryResponse(Guid Id, string Status, DateTimeOffset CreatedAt, int VideoCount, int LatestVersion);
public sealed record MockupMetadataRequest(long ExpectedRevision, string Role, string ArtworkGroupKey, string? VariantKey, MockupRegions Regions);
public sealed record MockupReviewRequest(long ExpectedRevision, bool Approved);
/// <summary>Approves or rejects every color and side of one design's mock-ups at once.</summary>
/// <param name="ArtworkGroupKey">The design's artwork group, as the mock-ups carry it.</param>
/// <summary>Approves or rejects a design's composites as one product; approving leaves out the mock-ups of
/// <paramref name="LeftOut"/> (the colors the seller does not sell), which are rejected.</summary>
public sealed record MockupDesignReviewRequest(string ArtworkGroupKey, bool Approved, IReadOnlyList<Guid>? LeftOut = null);
public sealed record MockupResponse(Guid Id, Guid ProductId, string SourceType, string Role, string? ArtworkGroupKey, string? VariantKey, long Revision, string ApprovalStatus, long? ApprovedRevision, int Width, int Height, MockupRegions Regions, string PreviewUrl, IReadOnlyList<string> Warnings,
    Guid? MockupTemplateId = null, Guid? DesignImageId = null, bool Outdated = false);
public sealed record AiStudioFrameReferenceInput(byte[] Bytes, string MimeType);
public sealed record AiStudioFrameRequest(Guid SourceMockupId, string Layout, string OutputFormat, bool Regenerate = false,
    string? ExpectedFingerprint = null, decimal? ConfirmedEstimatedCostUsd = null, string? CustomPrompt = null,
    string? TemplateCode = null, IReadOnlyList<AiStudioFrameReferenceInput>? References = null,
    bool ReferenceRightsConfirmed = false);
public sealed record AiStudioFrameQuote(string Fingerprint, int PromptVersion, decimal EstimatedCostUsd,
    MockupResponse? ExistingFrame, string Note);
public sealed record AiStudioFrameGenerationResponse(MockupResponse Frame, bool Reused, decimal EstimatedCostUsd);
/// <summary>One readable section of the exact prompt assembled for an AI scene.</summary>
public sealed record AiPromptPart(string Key, string Label, string Content, bool IncludedInFinalPrompt);
/// <summary>A verified, owner-scoped lesson selected for one AI video scene.</summary>
public sealed record VideoPromptExperience(Guid LessonId, string? Revision, string Content);
/// <summary>Explains the prompt supplied to the provider without exposing a separate prompt-building endpoint.</summary>
public sealed record AiPromptTrace(int? RuleVersion, string RagStatus, IReadOnlyList<string> AppliedRules,
    IReadOnlyList<string> Warnings, IReadOnlyList<AiPromptPart> Parts, string FinalPrompt,
    IReadOnlyList<VideoPromptExperience>? RetrievedExperiences = null,
    VideoPromptPreparationTrace? Preparation = null);
/// <summary>Model observations are reviewable hypotheses, not verified OCR or product measurements.</summary>
public sealed record VideoPromptPreparationTrace(string Status, string Version, string? AnalysisModel = null,
    string? RewriteModel = null, string? PreparedFrameHash = null, string? OpeningDescription = null,
    IReadOnlyList<string>? Uncertainties = null);
public sealed record ScenePlan(Guid MockupId, long SourceRevision, string SourceHash, string Role, int SceneOrder, int DurationFrames, Region Crop, Region EndCrop, string Motion, string Transition, string Text, string GenerationStrategy, IReadOnlyList<string> Warnings,
    string? AiTemplateCode = null, int? PromptVersion = null, string? CompiledPrompt = null, AiVideoSceneOptions? AiSettings = null, Region? SourceCrop = null,
    string? AiProviderKey = null, string? AiModelKey = null, string? AiModelName = null, double StartScale = 1, double EndScale = 1, double StartRotation = 0, double EndRotation = 0,
    int TrimStartFrames = 0, int TrimEndFrames = 0, int TransitionFrames = 0, string? AiResolution = null, decimal? AiPricePerSecondUsd = null,
    AiPromptTrace? AiPromptTrace = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Point? AiCropPosition = null);
public sealed record AiShotPlan(int SceneOrder, Guid MockupId, string SourceHash, string Model, string Preset, string Prompt, int DurationSeconds, string Fingerprint,
    string ProviderKey = VeoVideoModel.ProviderKey, string ModelKey = VeoVideoModel.ModelKey, int PromptVersion = 1, Region? SourceCrop = null,
    string Resolution = VeoVideoModel.Resolution, decimal PricePerSecondUsd = VeoVideoModel.PricePerSecondUsd,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? ImageRole = null,
    // A reference shot's location: a public image sent after the product as reference image 2 (AiVideoBackgrounds).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? BackgroundImageUrl = null);

/// <summary>
/// How an AI shot gives the provider its approved image. Absent (null) means the opening frame, as every shot did before;
/// <see cref="Reference"/> sends it as a reference to the product instead, with no opening frame and no crop.
/// </summary>
public static class AiShotImageRoles
{
    public const string Reference = "reference_image";
}
public sealed record Storyboard(string Template, int TemplateVersion, int DurationSeconds, string ProductType, IReadOnlyList<ScenePlan> Scenes, string Fingerprint,
    string OutputFormat = VideoOutputFormats.Default, int Width = 1080, int Height = 1920, string AspectRatio = "9:16",
    string Mode = "standard", int TransitionOverlapFrames = 0, IReadOnlyList<AiShotPlan>? AiShots = null, int? OutputDurationFrames = null,
    VideoEditConfig? VideoEdit = null, int DurationPolicyVersion = VideoDurationPolicy.CurrentVersion);
/// <summary>An approved mock-up as the browser draws it into the video: a short-lived signed link and its size.</summary>
public sealed record VideoPreviewSource(string Url, int Width, int Height);
/// <summary>
/// What the browser needs to play a video that has no file yet, with the same composition the media worker renders: the storyboard,
/// each scene's mock-up by id, and the stored AI clip of each AI scene by scene order. The links are short-lived.
/// </summary>
public sealed record VideoPreviewData(Storyboard Storyboard, IReadOnlyDictionary<Guid, VideoPreviewSource> Sources, IReadOnlyDictionary<int, string> Clips);
/// <param name="Preview">Present while the video has no file (<c>ready</c> or <c>rendering</c>): the seller plays it from its scenes.</param>
public sealed record VideoResponse(Guid Id, Guid RunId, string Mode, string Template, int Version, long ReviewRevision, string Status, string ApprovalStatus, string? PreviewUrl, string? ThumbnailUrl, JsonElement Qa, IReadOnlyList<ScenePlan> Scenes,
    string OutputFormat = VideoOutputFormats.Default, int Width = 1080, int Height = 1920, string AspectRatio = "9:16",
    GenerateVideoConfig? Config = null, string? ArtworkGroupKey = null, IReadOnlyList<Guid>? MockupIds = null, VideoPreviewData? Preview = null);
public sealed record AiSceneVideoResponse(int SceneOrder, string Status, string? PreviewUrl, string? Failure);
/// <summary>Evidence produced by the locally configured OCR and VBench tools for one scene.</summary>
public sealed record VideoSceneEvaluationResponse(string Status, DateTimeOffset? EvaluatedAtUtc,
    string EvaluatorVersion, IReadOnlyDictionary<string, object?> Metrics, string? Detail = null);
/// <summary>A suggestion produced from explicit review facts; the seller always confirms the target.</summary>
public sealed record CorrectionSuggestionResponse(string Target, string Reason, string Confidence);
/// <summary>One timestamped observation made by the seller while reviewing a scene.</summary>
public sealed record VideoSceneReviewResponse(Guid Id, int StartMilliseconds, int EndMilliseconds,
    string Category, string Severity, bool PresentInSourceImage, string Description, string Status,
    CorrectionSuggestionResponse Suggestion, string? ConfirmedTarget, Guid? LessonId,
    string? LessonStatus, string? LessonRevision, string? LessonContent,
    DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc);
/// <summary>All quality evidence and seller observations saved for a single scene.</summary>
public sealed record VideoSceneQualityResponse(Guid VideoId, int SceneOrder,
    VideoSceneEvaluationResponse? Evaluation, IReadOnlyList<VideoSceneReviewResponse> Reviews);
/// <summary>One automatically assessed AI scene shown in the video-level QA summary.</summary>
public sealed record VideoQualitySceneSummary(int SceneOrder, string Status, string? Detail,
    IReadOnlyDictionary<string, object?> Metrics);
/// <summary>Quality evidence for the completed video and each generated AI scene.</summary>
public sealed record VideoQualitySummaryResponse(Guid VideoId, string Status, JsonElement Technical,
    JsonElement? EtsyCompliance, IReadOnlyList<VideoQualitySceneSummary> Scenes);
/// <summary>Creates or updates one seller observation for a scene.</summary>
public sealed record SaveVideoSceneReviewRequest(int StartMilliseconds, int EndMilliseconds, string Category,
    string Severity, bool PresentInSourceImage, string Description, bool ConfirmSuggestion = false,
    string? TargetOverride = null, string? CandidateLesson = null, Guid? ReviewId = null,
    bool SuspectRagExperience = false);
/// <summary>Changes a candidate lesson after the seller has reviewed its text and evidence.</summary>
public sealed record SetVideoExperienceStatusRequest(string Status);
/// <summary>Creates a new candidate revision from an existing private video lesson.</summary>
public sealed record ReviseVideoExperienceRequest(Guid ReviewId, string Content);
/// <summary>Returns the lifecycle state of a lesson that originated from a reviewed video scene.</summary>
public sealed record VideoExperienceResponse(Guid LessonId, string Status, string? Revision, string Content);
public sealed record WorkerAsset(Guid MockupId, string Url, string FileName);
public sealed record UploadGrant(string Url, IReadOnlyDictionary<string, string> Fields, string StorageKey, string ResourceType);
public sealed record WorkerJob(Guid Id, Guid LeaseToken, string Kind, JsonElement Payload, IReadOnlyList<WorkerAsset> Assets, IReadOnlyDictionary<string, UploadGrant> Uploads);
public sealed record JobHeartbeat(Guid LeaseToken, string Stage, int Progress);
/// <summary>Identifies the queue generation delivered by the media stream.</summary>
public sealed record MediaStreamClaimRequest(long QueueVersion);
/// <summary>The claim result and, when claimed, the media work assigned to the worker.</summary>
public sealed record MediaStreamClaimResponse(string Status, WorkerJob? Job);
public sealed record MediaQa(string Codec, string PixelFormat, int Width, int Height, double Fps, double DurationSeconds, long Bytes, bool HasAudio, bool FullDecode);
public sealed record JobCompletion(Guid LeaseToken, string StorageKey, string StorageVersion, string? ThumbnailStorageKey, string? ThumbnailStorageVersion, MediaQa? Qa, long? OutputBytes = null);
public sealed record JobFailure(Guid LeaseToken, string Message);
public sealed record RenderJobPayload(Guid VideoId, Storyboard Storyboard);
/// <summary>Stable stored-clip reference used by an automatic scene-quality job.</summary>
public sealed record VideoQualitySceneJobTarget(int SceneOrder, Guid MockupId, string Fingerprint,
    string? StorageKey, string? StorageVersion, string? ProviderKey = null, string? SourceHash = null,
    string? InputAspectRatio = null, Region? SourceCrop = null);
/// <summary>Durable background request to assess every AI scene, or one requested scene, for a completed video.</summary>
public sealed record VideoQualityJobPayload(Guid VideoId, int? SceneOrder = null,
    IReadOnlyList<VideoQualitySceneJobTarget>? SceneTargets = null);
/// <param name="Failure">Why the scene has no clip, when Google answered without one.</param>
/// <param name="Resubmissions">How often the scene was sent again after Google dropped a clip without charging for it.</param>
/// <param name="KeyId">The platform key the operation was started with, which its progress is asked with too; null for a
/// Seller's own key or a scene started before the platform had several keys.</param>
/// <param name="SubmittedAt">When the provider accepted the scene. The API makes the clips of a job in
/// <c>generating_clips</c> and gives a scene up this long after it, and asks about it only once it has had time to finish.</param>
/// <param name="NextAttemptAt">When a scene the provider could not take for now (over quota, overloaded) is sent again.</param>
/// <param name="BusyAttempts">How often the provider could not take the scene for now.</param>
/// <param name="Callback">The scene was submitted with a callback URL (<see cref="AiVideoCallbackUrls"/>): the provider says
/// when it is done, so it is only asked about now and then, in case that call never comes.</param>
/// <param name="AnnouncedAt">When the provider called back to say the scene finished: it is asked about on the next pass,
/// which is what is trusted, never the call itself.</param>
/// <param name="PolledAt">When a scene with a callback was last asked about and was still being made.</param>
public sealed record AiShotJobState(int SceneOrder, string Fingerprint, string? OperationName = null, string? DownloadUri = null,
    string? StorageKey = null, string? StorageVersion = null, string Status = "pending", string? Failure = null, int Resubmissions = 0,
    string? KeyId = null, DateTime? SubmittedAt = null, DateTime? NextAttemptAt = null, int BusyAttempts = 0,
    bool Callback = false, DateTime? AnnouncedAt = null, DateTime? PolledAt = null, Guid? QuotaReservationId = null,
    Guid? SubmissionId = null, DateTime? SubmissionStartedAt = null);
/// <param name="TargetSceneOrder">The one scene selected for an isolated generation or regeneration. Stored clips for the other scenes remain reusable.</param>
public sealed record AiRenderJobPayload(Guid VideoId, Storyboard Storyboard, IReadOnlyList<AiShotJobState> AiShotStates,
    int? TargetSceneOrder = null, bool EnforceSystemClipQuota = false);
/// <summary>Immutable media references for reconstructing one scene of a completed video.</summary>
public sealed record VideoSceneExportSource(int SceneOrder, Guid MockupId, long SourceRevision, string SourceHash,
    string ImageStorageKey, string? ImageStorageVersion, string? ClipFingerprint = null,
    string? ClipStorageKey = null, string? ClipStorageVersion = null);
/// <summary>Render-time media references tied to the exact completed video version.</summary>
public sealed record VideoExportSourceSnapshot(int Version, Guid VideoId, string StoryboardFingerprint,
    IReadOnlyList<VideoSceneExportSource> Scenes);
/// <summary>Protected prompt snapshot written after quote confirmation and consumed once by the render step.</summary>
public sealed record AiShotPromptSnapshot(string ConfigFingerprint, Storyboard Storyboard);
/// <param name="AiMade">A photo made or edited with AI; a physical listing needs one besides such photos.</param>
public sealed record ExportAssetSnapshot(Guid Id, string StorageKey, string? StorageVersion, string? Sha256 = null, long Revision = 0, string? FileFormat = null, bool AiMade = false);
public sealed record ExportListingSnapshot(string Title, string Description, IReadOnlyList<string> Tags, int Version);
/// <summary>One product's package for the media worker.</summary>
/// <param name="VideoId">The approved video, or null when the seller rejected it at review: the product is packaged without it.</param>
/// <param name="VideoStorageKey">The approved video's final file, with <paramref name="VideoStorageVersion"/> the version it was approved at: the package carries it as it is.</param>
/// <param name="Storyboard">The approved render's saved timeline: scene clips are cut from its final file, excluding transitions.</param>
/// <param name="Sources">Kept to read older queued jobs. Scene cuts need no source images or AI clips.</param>
public sealed record ExportJobPayload(Guid ExportId, Guid? VideoId, string? VideoStorageKey, string? VideoStorageVersion,
    string? ThumbnailStorageKey, string? ThumbnailStorageVersion, JsonElement Manifest, string? ProductName = null,
    string? ProductType = null, IReadOnlyList<ExportAssetSnapshot>? ApprovedMockups = null,
    IReadOnlyList<ExportAssetSnapshot>? Designs = null, ExportListingSnapshot? Listing = null,
    Storyboard? Storyboard = null, VideoExportSourceSnapshot? Sources = null, string? EtsyGuide = null);
