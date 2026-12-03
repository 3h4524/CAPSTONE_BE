using APCS.Application.Abstractions.AI;
using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Moderation;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.BatchMockups.Common;
using APCS.Application.Features.Entitlements;
using APCS.Application.Features.Moderation;
using APCS.Application.Features.UsageStatistics;
using APCS.Common.Models;
using APCS.Domain.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace APCS.Application.Features.Workflows;

public interface IAiStudioFrameService
{
    Task<Result<AiStudioFrameQuote>> QuoteAsync(Guid productId, AiStudioFrameRequest request, CancellationToken ct);
    Task<Result<AiStudioFrameGenerationResponse>> GenerateAsync(Guid productId, AiStudioFrameRequest request, CancellationToken ct);
}

public sealed class StudioFrameSystemKeyOptions
{
    public const string SectionName = "GeminiStudioFrame";
    public string? ApiKey { get; set; }
}

/// <summary>Prepares, prices and reuses reviewed product studio keyframes for showcase scenes.</summary>
public sealed class AiStudioFrameService(ICurrentUser user, IRepository<Product> products, IRepository<MockupImage> assets,
    IRepository<ApiUsageRecord> usage, IApiKeyRepository keys, IApiKeyCredentials credentials, IEnumerable<IImageGenerationProvider> imageProviders,
    IMediaStorage storage, IMockupAssetService mockups, IUnitOfWork uow, TimeProvider time,
    ILogger<AiStudioFrameService> logger, IPlanEntitlementService entitlements,
    IContentModerationService? moderation = null,
    IOptions<StudioFrameSystemKeyOptions>? systemKey = null,
    IWorkflowStateRepository? workflowState = null,
    SystemPlanUsage? systemPlanUsage = null) : IAiStudioFrameService
{
    // Gemini is the provider that can make a frame from the product source and its reference images.
    private readonly IImageGenerationProvider images = imageProviders.First(provider => provider.Provider == ImageGenerationProviders.Gemini);

    public const int MaximumSourceBytes = 20 * 1024 * 1024;
    public const int MaximumReferenceCount = 3;
    public const int MaximumCombinedSourceBytes = 40 * 1024 * 1024;

    private sealed record StudioFrameContext(Product Product, MockupImage Source,
        IReadOnlyList<AiStudioFrameReferenceInput> References, IReadOnlyList<AiStudioFrameReferenceMetadata> ReferenceMetadata,
        string AspectRatio, string Fingerprint);

    public async Task<Result<AiStudioFrameQuote>> QuoteAsync(Guid productId, AiStudioFrameRequest request, CancellationToken ct)
    {
        // Generating goes through this quote first, so the plan check here covers both.
        if (user.UserId is Guid userId)
        {
            var planCheck = await entitlements.RequireFeatureAsync(userId, PlanFeatures.StudioKeyframe, ct);
            if (planCheck.IsFailure) return Result.Failure<AiStudioFrameQuote>(planCheck.Error);
        }

        var context = await ResolveAsync(productId, request, ct);
        if (context.IsFailure) return Result.Failure<AiStudioFrameQuote>(context.Error);
        var (_, source, _, referenceMetadata, aspectRatio, fingerprint) = context.Value;

        // The seller's own keyframe direction, before it is priced. Generating goes through this quote, so the prompt
        // is checked before every Gemini call too.
        if (moderation is not null && !string.IsNullOrWhiteSpace(request.CustomPrompt))
        {
            var verdict = await moderation.CheckTextAsync(
                [new ModerationText("the keyframe prompt", request.CustomPrompt)],
                new ModerationContext(user.UserId, ModerationFeatures.AiStudioFrame, ModerationDirection.Input,
                    ModerationSubjects.StudioFramePrompt, productId),
                ct);
            if (verdict.IsBlocked) return Result.Failure<AiStudioFrameQuote>(ModerationErrors.Blocked(verdict));
        }

        MockupResponse? existing = null;
        if (!request.Regenerate)
        {
            var candidates = await assets.FindAsync(x => x.ProductId == productId && x.DeletedAt == null &&
                x.SourceType == MockupSources.AiGenerated && x.ApprovalStatus != "rejected", ct);
            var match = candidates.Where(frame =>
                    AiStudioFrameIdentity.Read(frame.Regions)?.Fingerprint == fingerprint &&
                    AiStudioFrameIdentity.IsCurrent(frame, source, request.Layout, aspectRatio, request.CustomPrompt,
                        request.TemplateCode, referenceMetadata.Select(reference => reference.ContentHash).ToArray()))
                .OrderBy(frame => frame.ApprovalStatus == "approved" && frame.ApprovedRevision == frame.MetadataRevision ? 0 : 1)
                .ThenByDescending(frame => frame.CreatedAt).FirstOrDefault();
            if (match is not null)
            {
                var listed = await mockups.ListAsync(productId, ct);
                if (listed.IsFailure) return Result.Failure<AiStudioFrameQuote>(listed.Error);
                existing = listed.Value.SingleOrDefault(frame => frame.Id == match.Id);
            }
        }

        var isApproved = existing is { ApprovalStatus: "approved" } && existing.ApprovedRevision == existing.Revision;
        return Result.Success(new AiStudioFrameQuote(fingerprint,
            AiStudioFrameIdentity.PromptVersionFor(request.Layout, request.CustomPrompt),
            existing is null ? images.EstimatedCostPerImageUsd : 0m, existing,
            existing is null
                ? "This Gemini image estimate is for one new studio keyframe. A new frame must be approved before it can be sent to Veo."
                : isApproved
                    ? "A matching approved studio keyframe already exists and can be reused without another image generation call."
                    : "A matching unreviewed keyframe already exists. Review and approve it before using it in a video; no new image call is needed."));
    }

    public async Task<Result<AiStudioFrameGenerationResponse>> GenerateAsync(Guid productId, AiStudioFrameRequest request, CancellationToken ct)
    {
        var quote = await QuoteAsync(productId, request, ct);
        if (quote.IsFailure) return Result.Failure<AiStudioFrameGenerationResponse>(quote.Error);
        if (quote.Value.ExistingFrame is { } reusable && !request.Regenerate)
            return Result.Success(new AiStudioFrameGenerationResponse(reusable, true, 0m));
        if (string.IsNullOrWhiteSpace(request.ExpectedFingerprint) || request.ExpectedFingerprint != quote.Value.Fingerprint ||
            request.ConfirmedEstimatedCostUsd is null || request.ConfirmedEstimatedCostUsd.Value != quote.Value.EstimatedCostUsd)
            return Result.Failure<AiStudioFrameGenerationResponse>(Error.Conflict("StudioFrameQuoteChanged", "The source or image estimate changed. Review the updated keyframe quote before generating."));

        var context = await ResolveAsync(productId, request, ct);
        if (context.IsFailure) return Result.Failure<AiStudioFrameGenerationResponse>(context.Error);
        var (_, source, references, referenceMetadata, aspectRatio, fingerprint) = context.Value;
        var userId = user.UserId!.Value;
        var plan = await entitlements.GetAsync(userId, ct);
        var useSystemKey = plan?.IsEnabled(PlanFeatures.SystemStudioKeyframes) == true;
        var platformKey = systemKey?.Value.ApiKey;
        var sellerKey = useSystemKey ? null : (await keys.ListOwnedAsync(userId, ct))
            .FirstOrDefault(x => x.ServiceProvider == "gemini" && x.IsActive == true && x.LastCheckSucceeded == true);
        if (useSystemKey && (string.IsNullOrWhiteSpace(platformKey) || workflowState is null))
            return Result.Failure<AiStudioFrameGenerationResponse>(Error.Conflict(
                "SystemStudioFrameUnavailable", "Studio keyframe generation is temporarily unavailable. Try again later."));
        if (!useSystemKey && sellerKey is null)
            return Result.Failure<AiStudioFrameGenerationResponse>(Error.Conflict("MissingApiKey", "Connect a valid Gemini API key before generating a studio keyframe."));

        ImageGenerationResult generated;
        try
        {
            var providerReferences = new List<ImageReference>(references.Count + 1);
            var sourceBytes = await storage.ReadImageAsync(source.StorageKey, source.StorageVersion, ct);
            if (sourceBytes.Length is <= 0 or > MaximumSourceBytes || DetectMimeType(sourceBytes) is not { } sourceMimeType)
                return Result.Failure<AiStudioFrameGenerationResponse>(Error.Validation("The approved source must be a PNG, JPEG or WebP image no larger than 20 MB."));
            providerReferences.Add(new ImageReference(sourceBytes, sourceMimeType));
            var combinedBytes = sourceBytes.Length;
            foreach (var reference in references)
            {
                var bytes = reference.Bytes;
                if (bytes.Length is <= 0 or > MaximumSourceBytes || DetectMimeType(bytes) is not { } mimeType)
                    return Result.Failure<AiStudioFrameGenerationResponse>(Error.Validation("Every reference must be a PNG, JPEG or WebP image no larger than 20 MB."));
                combinedBytes += bytes.Length;
                if (combinedBytes > MaximumCombinedSourceBytes)
                    return Result.Failure<AiStudioFrameGenerationResponse>(Error.Validation("The product source and reference images must total 40 MB or less."));
                providerReferences.Add(new ImageReference(bytes, mimeType));
            }
            var apiKey = useSystemKey ? platformKey!.Trim() : credentials.Unprotect(sellerKey!.KeyValueEncrypted);
            if (plan?.IsTrial == true)
            {
                if (systemPlanUsage is null)
                    return Result.Failure<AiStudioFrameGenerationResponse>(SystemPlanUsage.ConfigurationMissing("AI studio keyframe"));
                // Trial caps apply regardless of whether this plan routes the frame through a platform or Seller key.
                var trialQuota = await systemPlanUsage.ReserveAsync(userId, "keyframe",
                    PlanFeatures.DailyStudioKeyframeCap, PlanFeatures.MonthlyStudioKeyframes, ct);
                if (trialQuota.IsFailure)
                    return Result.Failure<AiStudioFrameGenerationResponse>(trialQuota.Error);
            }
            else if (useSystemKey)
            {
                var quotaLimits = plan!.ConfiguredSystemQuota(PlanFeatures.DailyStudioKeyframeCap, PlanFeatures.MonthlyStudioKeyframes);
                if (quotaLimits is not { } limits)
                    return Result.Failure<AiStudioFrameGenerationResponse>(SystemPlanUsage.ConfigurationMissing("AI studio keyframe"));
                // Keep the reservation after submission, including when Gemini's outcome is unknown.
                // The transaction is closed before calling the provider.
                await using var quota = await uow.BeginTransactionAsync(ct);
                var reserved = await workflowState!.TryReserveSystemAiAsync(Guid.NewGuid(), userId,
                    time.GetUtcNow().UtcDateTime, "keyframe", limits.Daily, limits.Monthly, ct);
                if (!reserved)
                    return Result.Failure<AiStudioFrameGenerationResponse>(Error.Conflict(
                        "SystemStudioFrameQuotaReached",
                        $"Your plan includes {limits.Daily?.ToString() ?? "unlimited"} studio {(limits.Daily == 1 ? "keyframe" : "keyframes")} per UTC day and {limits.Monthly?.ToString() ?? "unlimited"} per UTC month."));
                await quota.CommitAsync(ct);
            }
            generated = await images.ComposeAsync(apiKey,
                BuildPrompt(context.Value.Product.ProductType, source, aspectRatio, request.CustomPrompt,
                    request.TemplateCode, references), providerReferences, ct);
        }
        catch (HttpRequestException error)
        {
            logger.LogWarning(error, "Could not read approved mock-up {MockupId} for an AI studio keyframe", source.Id);
            return Result.Failure<AiStudioFrameGenerationResponse>(Error.Failure("StudioFrameGenerationFailed", "Could not read the approved product image. Try again."));
        }

        if (!generated.IsSuccess)
        {
            logger.LogWarning("Studio keyframe for product {ProductId} was not generated: {Reason}", productId, generated.ErrorMessage);
            return Result.Failure<AiStudioFrameGenerationResponse>(generated.IsBlocked
                ? Error.Validation("Gemini declined to generate this studio keyframe. Try a different product image or layout.")
                : Error.Failure("StudioFrameGenerationFailed", "Gemini could not generate the studio keyframe. Try again."));
        }
        if (!MockupAssetService.IsStaticImage(generated.ImageBytes!) || !AllowedMimeType(generated.MimeType))
            return Result.Failure<AiStudioFrameGenerationResponse>(Error.Failure("StudioFrameGenerationFailed", "Gemini returned an unsupported image. Try again."));

        var id = Guid.NewGuid();

        // The platform's own look at the keyframe before it is kept. One that could not be checked is kept as usual
        // (it is pending review anyway); approving it checks it again.
        if (moderation is not null)
        {
            var verdict = await moderation.CheckImageAsync(generated.ImageBytes!, generated.MimeType!,
                new ModerationContext(userId, ModerationFeatures.AiStudioFrame, ModerationDirection.Output,
                    ModerationSubjects.MockupImage, id), ct);
            if (verdict.IsBlocked) return Result.Failure<AiStudioFrameGenerationResponse>(ModerationErrors.Blocked(verdict));
        }

        var now = time.GetUtcNow().UtcDateTime;
        var metadata = new AiStudioFrameMetadata(fingerprint, source.Id, source.ContentHash!, source.MetadataRevision,
            request.Layout, aspectRatio, AiStudioFrameIdentity.PromptVersionFor(request.Layout, request.CustomPrompt),
            AiStudioFrameIdentity.NormalizeCustomPrompt(request.CustomPrompt),
            AiStudioFrameIdentity.NormalizeTemplateCode(request.TemplateCode), referenceMetadata);
        using var content = new MemoryStream(generated.ImageBytes!);
        StoredMockup saved;
        try
        {
            saved = await storage.UploadMockupAsync(content, $"{id}{FileExtension(generated.MimeType!)}",
                $"mockups/{userId}/{productId}/{id}", ct);
        }
        catch (InvalidOperationException error)
        {
            logger.LogWarning(error, "Could not store AI studio keyframe for product {ProductId}", productId);
            return Result.Failure<AiStudioFrameGenerationResponse>(Error.Failure("StudioFrameGenerationFailed", "Could not store the generated studio keyframe. Try again."));
        }

        var usageId = Guid.NewGuid();
        await usage.AddAsync(new ApiUsageRecord
        {
            Id = usageId, UserId = userId, ProductId = productId, Provider = "gemini", Feature = UsageFeatures.ImageGeneration,
            ModelName = generated.ModelUsed, RequestUnits = 1, CostUsd = generated.EstimatedCostUsd, Status = "success", CreatedAt = now
        }, cancellationToken: ct);
        await assets.AddAsync(new MockupImage
        {
            Id = id, ProductId = productId, ApiUsageRecordId = usageId, SourceType = MockupSources.AiGenerated,
            StorageProvider = "cloudinary", StorageKey = saved.StorageKey, StorageVersion = saved.Version, ContentHash = saved.Hash,
            StorageBytes = saved.Bytes,
            MockupWidthPx = saved.Width, MockupHeightPx = saved.Height, Role = "VideoScene",
            ArtworkGroupKey = source.ArtworkGroupKey ?? productId.ToString(), MetadataRevision = MockupSources.FirstRevision,
            ApprovalStatus = "pending", Regions = AiStudioFrameIdentity.SerializeRegions(metadata), IsFinal = false, CreatedAt = now
        }, cancellationToken: ct);
        await uow.SaveChangesAsync(ct);

        var listedAssets = await mockups.ListAsync(productId, ct);
        if (listedAssets.IsFailure) return Result.Failure<AiStudioFrameGenerationResponse>(listedAssets.Error);
        var response = listedAssets.Value.Single(frame => frame.Id == id);
        return Result.Success(new AiStudioFrameGenerationResponse(response, false, generated.EstimatedCostUsd));
    }

    private async Task<Result<StudioFrameContext>> ResolveAsync(
        Guid productId, AiStudioFrameRequest request, CancellationToken ct)
    {
        if (user.UserId is not Guid userId || await products.GetByIdAsync(productId, ct) is not { DeletedAt: null } product || product.UserId != userId)
            return Result.Failure<StudioFrameContext>(Error.NotFound("ProductNotFound", "Product not found."));
        if (!AiStudioFrameIdentity.IsSupportedLayout(request.Layout))
            return Result.Failure<StudioFrameContext>(Error.Validation("Choose a supported keyframe template."));
        if (request.CustomPrompt?.Length > 500)
            return Result.Failure<StudioFrameContext>(Error.Validation("Keep custom keyframe directions under 500 characters."));
        if (!VideoOutputFormats.IsSupported(request.OutputFormat))
            return Result.Failure<StudioFrameContext>(Error.Validation("Choose a supported video output format."));
        var source = await assets.GetByIdAsync(request.SourceMockupId, ct);
        if (source is null || source.ProductId != productId || source.DeletedAt != null || source.ContentHash is null ||
            source.ApprovalStatus != "approved" || source.ApprovedRevision != source.MetadataRevision)
            return Result.Failure<StudioFrameContext>(Error.Conflict("SourceNotApproved", "Choose a current, approved product image as the keyframe source."));

        var requestedReferences = request.References ?? [];
        if (requestedReferences.Count > MaximumReferenceCount)
            return Result.Failure<StudioFrameContext>(Error.Validation($"Use no more than {MaximumReferenceCount} keyframe reference images."));

        long totalReferenceBytes = 0;
        var referenceMetadata = new List<AiStudioFrameReferenceMetadata>(requestedReferences.Count);
        foreach (var reference in requestedReferences)
        {
            if (reference.Bytes.Length is <= 0 or > MaximumSourceBytes || !AllowedMimeType(reference.MimeType) ||
                DetectMimeType(reference.Bytes) != reference.MimeType || !MockupAssetService.IsStaticImage(reference.Bytes))
                return Result.Failure<StudioFrameContext>(Error.Validation("Each reference must be a static JPEG, PNG or WebP image no larger than 20 MB."));
            totalReferenceBytes += reference.Bytes.Length;
            if (totalReferenceBytes > MaximumSourceBytes)
                return Result.Failure<StudioFrameContext>(Error.Validation("Reference images must total 20 MB or less."));
            referenceMetadata.Add(new AiStudioFrameReferenceMetadata(
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(reference.Bytes)).ToLowerInvariant()));
        }

        var aspectRatio = VideoOutputFormats.Resolve(request.OutputFormat).AspectRatio;
        var fingerprint = AiStudioFrameIdentity.Fingerprint(source, request.Layout, aspectRatio, request.CustomPrompt,
            request.TemplateCode, referenceMetadata);
        return Result.Success(new StudioFrameContext(product, source, requestedReferences, referenceMetadata, aspectRatio, fingerprint));
    }

    private static string BuildPrompt(string productType, MockupImage source, string aspectRatio,
        string? customPrompt, string? templateCode, IReadOnlyList<AiStudioFrameReferenceInput> references)
    {
        var type = NormalizeProductType(productType);
        var normalizedTemplate = AiStudioFrameIdentity.NormalizeTemplateCode(templateCode);
        var isLifestyleComposition = RequiresPersonRights(normalizedTemplate);
        var additionalDirection = string.IsNullOrWhiteSpace(customPrompt)
            ? ""
            : $"Additional visual direction from the user: {customPrompt.Trim()}. Follow it only where it is consistent with the reference image and the product's real construction.";
        var referenceGuide = references.Count == 0 ? "" : $"""
            Image 1 is the product source. {string.Join(" ", references.Select((_, index) => $"Image {index + 2} is user reference {index + 1}."))} Interpret how each user reference should influence the result from the user's additional visual direction. References may guide the person, pose, environment, composition, lighting or photographic style. Image 1 always remains authoritative for the product and artwork. Never copy a different product, artwork, logo, lettering or watermark from a reference, and never let a reference replace or redesign image 1's product.
            """;
        if (source.Role == "Lifestyle" && !isLifestyleComposition)
            return $"""
                Image 1 is the authoritative approved product source. Create one photorealistic keyframe based on it. Preserve the same visible person or people, their identity, clothing, pose and natural proportions, the product in use, and the existing location and background. Keep the product recognizable and preserve visible artwork, lettering, logos and product details. {referenceGuide} {additionalDirection} Improve only the photographic polish with natural light, coherent shadows and subtle depth; do not replace the environment with a studio, change the activity, add people or objects, or invent text. Compose the existing scene for a {aspectRatio} frame with comfortable margins.
                """;
        if (isLifestyleComposition)
            return $"""
                Create one photorealistic lifestyle keyframe for a {normalizedTemplate.Replace('_', ' ')} scene. Image 1 is the authoritative identity reference for the {type}: preserve its construction, main color, proportions, distinctive details, and the exact placement, scale, colors and lettering of all visible artwork and logos. Keep printed designs attached to the product surface; do not invent, redraw, translate or replace them. {referenceGuide}
                Show one person naturally using or wearing the product in a believable setting. Use the additional reference images according to the user's direction. If image 1 already contains a person and the user does not request a different approved reference person, preserve that person. {additionalDirection} Use coherent natural light, realistic anatomy, fabric behavior, contact shadows and perspective. No extra products, copied reference branding, added text, borders or watermarks. Compose for a {aspectRatio} frame with comfortable margins.
                """;
        return $"""
            Create one photorealistic product keyframe. Image 1 is the authoritative identity reference for the {type} and every visible product detail or artwork. {referenceGuide}
            Follow the user's additional visual direction for product placement, staging, background, composition, lighting, framing and camera angle. If no direction is given, preserve the product's natural arrangement from the source image. Preserve the visible product construction, main color, proportions, distinctive details and the placement, scale, colors and lettering of any artwork or logo. Keep printed designs attached to the product surface and do not invent or redraw them. {additionalDirection} No extra products, added text, extra logos, borders or watermarks. Compose for a {aspectRatio} frame with comfortable margins.
            """;
    }

    private static bool RequiresPersonRights(string? templateCode) =>
        AiStudioFrameIdentity.NormalizeTemplateCode(templateCode) is "lifestyle_in_use" or "creator_pov_ugc" or "everyday_story_moment";

    private static string NormalizeProductType(string productType) => productType.Trim().ToLowerInvariant() switch
    {
        "tshirt" or "t-shirt" or "t_shirt" => "T-shirt",
        "hoodie" => "hoodie",
        "mug" => "mug",
        "poster" => "poster",
        "tote_bag" => "tote bag",
        "phone_case" => "phone case",
        "cap" => "cap",
        _ => "product"
    };

    private static bool AllowedMimeType(string? mimeType) => mimeType is "image/png" or "image/jpeg" or "image/webp";
    private static string FileExtension(string mimeType) => mimeType switch { "image/jpeg" => ".jpg", "image/webp" => ".webp", _ => ".png" };
    private static string? DetectMimeType(byte[] bytes)
    {
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4e && bytes[3] == 0x47)
            return "image/png";
        if (bytes.Length >= 3 && bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff)
            return "image/jpeg";
        if (bytes.Length >= 12 && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
            bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
            return "image/webp";
        return null;
    }
}
