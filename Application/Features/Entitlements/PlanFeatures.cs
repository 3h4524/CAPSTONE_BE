namespace APCS.Application.Features.Entitlements;

/// <summary>
/// The <c>plan_features.feature_code</c> values that gate a Seller's access to a feature.
/// </summary>
/// <remarks>
/// A flag enables a feature, and a limit sets its scope (variations per product, a daily cap or a
/// monthly allowance). Batch size,
/// concurrent jobs and priority support keep their own <c>subscription_plans</c> columns.
/// The codes and kinds are fixed here because the backend checks them; how each feature is shown
/// (label, group, order, whether the trial has it) lives in the <c>features</c> table, read through
/// <see cref="IFeatureCatalog"/>. <see cref="All"/> is the fallback when a row is missing.
/// </remarks>
public static class PlanFeatures
{
    public const string DesignImages = "design_images";
    public const string DesignVariations = "design_variations";
    public const string AutoApproval = "auto_approval";
    public const string SystemKeysOnly = "system_keys_only";
    public const string SystemImageKeys = "system_image_keys";
    public const string DailyDesignImageCap = "daily_design_image_cap";
    public const string TemplateMockups = "template_mockups";
    public const string CustomMockupTemplates = "custom_mockup_templates";
    public const string LifestyleMockup = "lifestyle_mockup";
    public const string DailyLifestyleCap = "daily_lifestyle_cap";
    public const string MonthlyLifestyleMockups = "monthly_lifestyle_mockups";
    public const string ListingRegenerate = "listing_regenerate";
    public const string DailySeoCap = "daily_seo_cap";
    public const string MonthlySeoEvaluations = "monthly_seo_evaluations";
    public const string MonthlyListings = "monthly_listings";
    public const string MonthlyDesignImages = "monthly_design_images";
    public const string MonthlyMockups = "monthly_mockups";
    public const string MonthlyStandardVideos = "monthly_standard_videos";
    public const string StandardVideo = "standard_video";
    public const string AllVideoFormats = "all_video_formats";
    public const string AiVideo = "ai_video";
    public const string SystemLiteAiClips = "system_lite_ai_clips";
    public const string DailyAiClipCap = "daily_ai_clip_cap";
    public const string MonthlyAiClips = "monthly_ai_clips";
    public const string StudioKeyframe = "studio_keyframe";
    public const string SystemStudioKeyframes = "system_studio_keyframes";
    public const string DailyStudioKeyframeCap = "daily_studio_keyframe_cap";
    public const string MonthlyStudioKeyframes = "monthly_studio_keyframes";
    public const string DailyMockupCap = "daily_mockup_cap";
    public const string DailyListingCap = "daily_listing_cap";
    public const string DailyVideoCap = "daily_video_cap";
    public const string DailyZipCap = "daily_zip_cap";
    public const string MonthlyZipExports = "monthly_zip_exports";
    public const string WorkflowListing = "workflow_listing";
    public const string WorkflowPublish = "workflow_publish";
    public const string ZipExport = "zip_export";
    public const string MarketRadarFull = "market_radar_full";
    public const string DailyOpportunityAnalysisCap = "daily_opportunity_analysis_cap";

    /// <summary>Every feature an Admin can configure on a plan, in display order.</summary>
    public static readonly IReadOnlyList<PlanFeatureDefinition> All =
    [
        new(DesignImages, "Design images from prompt", PlanFeatureKinds.Flag, "Design images",
            "Generate design images from a prompt, on their own or in a workflow."),
        new(DesignVariations, "Design variations per product", PlanFeatureKinds.Limit, "Design images",
            "How many design variations a Seller can generate for one product."),
        new(AutoApproval, "Automatic design approval", PlanFeatureKinds.Flag, "Design images",
            "Approve generated designs automatically instead of reviewing each one."),
        new(SystemKeysOnly, "Platform keys only", PlanFeatureKinds.Flag, "Workflow",
            "Run all AI features exclusively on APCS platform keys without using Seller-owned API keys."),
        new(SystemImageKeys, "Ideogram images on the platform's keys", PlanFeatureKinds.Flag, "Design images",
            "Make Ideogram design images, lifestyle mockups and model photos with the platform's own keys, so the Seller needs no Ideogram key of their own."),
        new(DailyDesignImageCap, "Daily AI image safety cap", PlanFeatureKinds.Limit, "Safety caps",
            "Most AI images (designs, lifestyle mockups, model photos) made with the platform's keys per day. Leave empty for no cap."),
        new(TemplateMockups, "Mockups from templates", PlanFeatureKinds.Flag, "Mockups",
            "Render mockups with the built-in templates."),
        new(CustomMockupTemplates, "Custom mockup templates", PlanFeatureKinds.Flag, "Mockups",
            "Create and edit the Seller's own mockup templates and garment masks."),
        new(LifestyleMockup, "Lifestyle mockups (AI)", PlanFeatureKinds.Flag, "Mockups",
            "Generate lifestyle mockups with the Seller's own Gemini key."),
        new(DailyLifestyleCap, "Daily lifestyle mockup cap", PlanFeatureKinds.Limit, "Safety caps",
            "Most AI lifestyle edits made per UTC day on a system-key plan."),
        new(MonthlyLifestyleMockups, "Lifestyle mockups per month", PlanFeatureKinds.Limit, "Mockups",
            "AI lifestyle edits generated in a UTC calendar month."),
        new(ListingRegenerate, "Listing regeneration and SEO score", PlanFeatureKinds.Flag, "Listing",
            "Regenerate a listing and score its SEO."),
        new(DailySeoCap, "Daily SEO evaluation cap", PlanFeatureKinds.Limit, "Safety caps",
            "Most listing SEO evaluations scored per UTC day on a system-key plan."),
        new(MonthlySeoEvaluations, "SEO evaluations per month", PlanFeatureKinds.Limit, "Listing",
            "Listing SEO evaluations scored in a UTC calendar month."),
        new(MonthlyListings, "Listings per month", PlanFeatureKinds.Limit, "Listing",
            "Most listings a Seller can write each calendar month. Leave empty for no limit."),
        new(MonthlyDesignImages, "Design images per month", PlanFeatureKinds.Limit, "Design images",
            "Design images generated in a UTC calendar month, including regenerated designs."),
        new(MonthlyMockups, "Template mockups per month", PlanFeatureKinds.Limit, "Mockups",
            "Template mockups generated in a UTC calendar month."),
        new(MonthlyStandardVideos, "Standard videos per month", PlanFeatureKinds.Limit, "Video",
            "Standard video renders in a UTC calendar month."),
        new(StandardVideo, "Standard video", PlanFeatureKinds.Flag, "Video",
            "Render standard videos in square and portrait."),
        new(AllVideoFormats, "Landscape video", PlanFeatureKinds.Flag, "Video",
            "Render standard videos in landscape as well as square and portrait."),
        new(AiVideo, "AI video (Veo)", PlanFeatureKinds.Flag, "Video",
            "Build videos from AI scenes, billed to the Seller's own Google key."),
        new(SystemLiteAiClips, "Included MiniMax H3 Lite clips", PlanFeatureKinds.Flag, "Video",
            "Use the platform's MiniMax H3 Lite model, with up to six seconds per AI clip."),
        new(DailyAiClipCap, "Daily AI clip cap", PlanFeatureKinds.Limit, "Safety caps",
            "Most AI video clips generated per UTC day on a system-key plan."),
        new(MonthlyAiClips, "AI clips per month", PlanFeatureKinds.Limit, "Video",
            "AI video clips generated in a UTC calendar month."),
        new(StudioKeyframe, "AI studio keyframes", PlanFeatureKinds.Flag, "Video",
            "Generate AI studio start frames for AI video scenes."),
        new(SystemStudioKeyframes, "Included studio keyframes", PlanFeatureKinds.Flag, "Video",
            "Generate studio keyframes with the platform's Gemini key."),
        new(DailyStudioKeyframeCap, "Daily studio keyframe cap", PlanFeatureKinds.Limit, "Safety caps",
            "Most AI studio keyframes generated per UTC day on a system-key plan."),
        new(MonthlyStudioKeyframes, "Studio keyframes per month", PlanFeatureKinds.Limit, "Video",
            "AI studio keyframes generated in a UTC calendar month."),
        new(DailyMockupCap, "Daily mockup safety cap", PlanFeatureKinds.Limit, "Safety caps",
            "Most mockups rendered per day. Leave empty for no cap."),
        new(DailyListingCap, "Daily listing safety cap", PlanFeatureKinds.Limit, "Safety caps",
            "Most listings generated per day. Leave empty for no cap."),
        new(DailyVideoCap, "Daily video safety cap", PlanFeatureKinds.Limit, "Safety caps",
            "Most standard videos rendered per day. Leave empty for no cap."),
        new(DailyZipCap, "Daily ZIP export cap", PlanFeatureKinds.Limit, "Safety caps",
            "Most ZIP export packages built per UTC day on a system-key plan."),
        new(MonthlyZipExports, "ZIP exports per month", PlanFeatureKinds.Limit, "Workflow",
            "ZIP export packages built in a UTC calendar month."),
        new(WorkflowListing, "Listing content", PlanFeatureKinds.Flag, "Workflow",
            "Write listing titles, tags and descriptions, in a workflow or on their own."),
        new(WorkflowPublish, "Publish to Etsy and Printify", PlanFeatureKinds.Flag, "Workflow",
            "Publish finished products to Etsy and Printify, once those steps are available."),
        new(ZipExport, "ZIP export", PlanFeatureKinds.Flag, "Workflow",
            "Download a finished product's files as a ZIP."),
        new(MarketRadarFull, "Full Market Radar", PlanFeatureKinds.Flag, "Market Radar",
            "Every opportunity of the radar with its niche's competitors, keywords, charts, action plan and risks, an on-demand refresh and the AI analysis. Without it a Seller sees the top three opportunities."),
        new(DailyOpportunityAnalysisCap, "Daily opportunity analyses", PlanFeatureKinds.Limit, "Market Radar",
            "Most AI analyses of opportunities a Seller asks for per day. An analysis whose evidence has not changed is reused and does not count. Leave empty for no cap."),
    ];

    /// <summary>
    /// Features excluded from trial only when no database catalog row exists. Current trial plans
    /// include the Pro plan's configured features; their trial allowances cap usage separately.
    /// </summary>
    public static readonly IReadOnlySet<string> TrialExcluded = new HashSet<string>(StringComparer.Ordinal);

    private static readonly HashSet<string> Codes = All.Select(feature => feature.Code).ToHashSet(StringComparer.Ordinal);

    /// <summary>Checks whether a code is one of <see cref="All"/>.</summary>
    public static bool IsKnown(string code) => Codes.Contains(code);

    /// <summary>Finds the definition of a code, or null when it is not one of <see cref="All"/>.</summary>
    public static PlanFeatureDefinition? Find(string code) => All.FirstOrDefault(feature => feature.Code == code);
}

/// <summary>Whether a plan feature is switched on and off, or carries a number.</summary>
public static class PlanFeatureKinds
{
    public const string Flag = "flag";
    public const string Limit = "limit";
}

/// <summary>Describes one configurable plan feature.</summary>
public sealed record PlanFeatureDefinition(string Code, string Label, string Kind, string Group, string Description);
