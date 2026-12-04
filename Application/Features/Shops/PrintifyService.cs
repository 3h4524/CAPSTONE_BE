using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Caching;
using APCS.Application.Abstractions.Commerce;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Abstractions.Storage;
using APCS.Application.Common.Validation;
using APCS.Application.Features.BatchMockups.Common;
using APCS.Application.Features.ListingContent;
using APCS.Application.Features.Shops.Common;
using APCS.Application.Features.Shops.Dtos.Request;
using APCS.Application.Features.Shops.Dtos.Response;
using APCS.Common.Models;
using APCS.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace APCS.Application.Features.Shops;

/// <summary>
/// Printify as the print-on-demand partner of the seller's Etsy shop. The seller's Printify key is managed on the
/// API Keys page (<c>api_keys</c>, provider <c>printify</c>); this service only reads it. The store it publishes
/// through is recorded on <c>printify_integrations</c> (without the key), and each product created is one row of
/// <c>printify_upload_logs</c>, whose <c>api_response</c> follows it from created to published on Etsy.
/// </summary>
public sealed class PrintifyService(
    ICurrentUser currentUser,
    IPrintifyClient printify,
    IApiKeyRepository keys,
    IApiKeyCredentials credentials,
    ShopService shops,
    IEtsyShopClient etsy,
    IListingContentService listingContent,
    IRepository<Product> products,
    IRepository<DesignImage> designs,
    IRepository<MockupImage> mockups,
    IRepository<PrintifyIntegration> integrations,
    IRepository<PrintifyUploadLog> uploads,
    IMediaStorage storage,
    ICacheService cache,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    IValidator<CreatePrintifyProductRequestDto> createValidator,
    IValidator<PublishPrintifyProductRequestDto> publishValidator,
    ILogger<PrintifyService> logger,
    IPrintFileSource? printFiles = null,
    IListingPace? pace = null,
    ICurrentMockups? current = null) : IPrintifyService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan CatalogLifetime = TimeSpan.FromDays(1);

    /// <summary>How long the store found for a key is reused before Printify is asked again.</summary>
    private static readonly TimeSpan StoreLifetime = TimeSpan.FromMinutes(10);

    /// <summary>The provider name the API Keys feature stores a Printify key under.</summary>
    internal const string KeyProvider = "printify";

    /// <summary>How long after asking Printify to publish an unlocked product without an Etsy listing still counts as publishing.</summary>
    internal static readonly TimeSpan PublishGrace = TimeSpan.FromMinutes(3);

    /// <summary>APCS images added in front of Printify's own on the Etsy listing (Etsy shows up to 20 in all).</summary>
    internal const int MaxAttachedImages = 10;

    internal const decimal DefaultPrice = 24.99m;

    internal static string EtsyListingUrl(string listingId) => $"https://www.etsy.com/listing/{listingId}";

    internal static string StoreKey(Guid userId, Guid keyId) => $"printify:store:{userId}:{keyId}";

    public async Task<Result<PrintifyConnectionDto>> GetConnectionAsync(bool refresh, CancellationToken cancellationToken = default)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not Guid userId)
            return Result.Failure<PrintifyConnectionDto>(ShopErrors.Unauthenticated());
        return Result.Success((await ResolveAsync(userId, refresh, cancellationToken)).Connection);
    }

    /// <summary>
    /// The seller's Printify key from API Keys and the store it publishes through. A key counts only while API Keys
    /// shows it as connected (active, last check passed, not expired); the store is the one linked to Etsy.
    /// </summary>
    private async Task<(PrintifyConnectionDto Connection, PrintifyAccess? Access)> ResolveAsync(Guid userId, bool refresh, CancellationToken cancellationToken)
    {
        var key = (await keys.ListOwnedAsync(userId, cancellationToken))
            .Where(row => string.Equals(row.ServiceProvider.Trim(), KeyProvider, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(row => row.CreatedAt)
            .FirstOrDefault();
        if (key is null)
            return (Status(PrintifyStatuses.NotConnected, null, null), null);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (key.IsActive != true || key.LastCheckSucceeded != true || key.ExpiresAt <= now)
            return (Status(PrintifyStatuses.KeyInvalid, key, null), null);

        string token;
        try
        {
            token = credentials.Unprotect(key.KeyValueEncrypted).Trim();
        }
        catch (CryptographicException)
        {
            // Saved under a key ring this server no longer has: the seller replaces it on API Keys.
            return (Status(PrintifyStatuses.KeyInvalid, key, null), null);
        }

        var storeKey = StoreKey(userId, key.Id);
        var store = refresh ? null : await cache.GetAsync<PrintifyShop>(storeKey, cancellationToken);
        if (store is null)
        {
            try
            {
                store = PickStore(await printify.GetShopsAsync(token, cancellationToken));
            }
            catch (PrintifyApiException exception) when (exception.Kind == PrintifyFailureKind.Unauthorized)
            {
                logger.LogWarning("Printify refused the API key of user {UserId}.", userId);
                return (Status(PrintifyStatuses.KeyInvalid, key, null), null);
            }
            catch (PrintifyApiException exception)
            {
                logger.LogWarning("Reading Printify stores for user {UserId} failed: {Kind}.", userId, exception.Kind);
                return (Status(PrintifyStatuses.Unavailable, key, null), null);
            }
            if (store is null)
                return (Status(PrintifyStatuses.NoStore, key, null), null);
            await cache.SetAsync(storeKey, store, StoreLifetime, cancellationToken);
        }

        var integration = await RecordStoreAsync(userId, store, cancellationToken);
        return (Status(PrintifyStatuses.Connected, key, integration), new PrintifyAccess(integration, token, store.Id, key.Id));
    }

    /// <summary>The store that publishes to Etsy (it is the one Printify fulfils Etsy orders from), else the only one.</summary>
    internal static PrintifyShop? PickStore(IReadOnlyList<PrintifyShop> stores) =>
        stores.Where(store => store.SalesChannel == "etsy").OrderBy(store => store.Id).FirstOrDefault()
        ?? stores.OrderBy(store => store.Id).FirstOrDefault();

    /// <summary>
    /// Keeps the seller's <c>printify_integrations</c> row on the store in use: upload logs hang off it. The key is
    /// not copied there; it stays on <c>api_keys</c>.
    /// </summary>
    private async Task<PrintifyIntegration> RecordStoreAsync(Guid userId, PrintifyShop store, CancellationToken cancellationToken)
    {
        var storeId = store.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var rows = await integrations.FindAsync(row => row.UserId == userId && row.DeletedAt == null, cancellationToken);
        var integration = rows.FirstOrDefault(row => row.PrintifyStoreId == storeId) ?? rows.OrderByDescending(row => row.UpdatedAt ?? row.CreatedAt).FirstOrDefault();
        var name = Truncate(store.Title.Length > 0 ? store.Title : $"Store {store.Id}");
        if (integration is not null && integration.PrintifyStoreId == storeId && integration.ShopName == name
            && integration.ShopTitle == store.SalesChannel && integration.IsActive == true && integration.PrintifyApiTokenEncrypted.Length == 0)
            return integration;

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var added = integration is null;
        integration ??= new PrintifyIntegration { Id = Guid.NewGuid(), UserId = userId, TotalProductsUploaded = 0, CreatedAt = now };
        integration.PrintifyStoreId = storeId;
        integration.PrintifyApiTokenEncrypted = string.Empty;
        integration.ShopName = name;
        integration.ShopTitle = store.SalesChannel;
        integration.IsActive = true;
        integration.IsDefault = true;
        integration.LastSyncAt = now;
        integration.UpdatedAt = now;
        if (added)
            await integrations.AddAsync(integration, saveChange: false, cancellationToken);
        else
            await integrations.UpdateAsync(integration, saveChange: false, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return integration;
    }

    private static PrintifyConnectionDto Status(string status, ApiKey? key, PrintifyIntegration? integration) =>
        new(status,
            integration is not null && long.TryParse(integration.PrintifyStoreId, out var id) ? id : null,
            integration?.ShopName,
            integration?.ShopTitle,
            key?.KeyIdentifier,
            key?.LastCheckedAt is { } checkedAt ? new DateTimeOffset(DateTime.SpecifyKind(checkedAt, DateTimeKind.Utc)) : null,
            integration?.TotalProductsUploaded ?? 0);

    public async Task<Result<IReadOnlyList<PrintifyBlueprintDto>>> SearchBlueprintsAsync(string? query, CancellationToken cancellationToken = default)
    {
        var access = await AccessAsync(cancellationToken);
        if (access.IsFailure)
            return Result.Failure<IReadOnlyList<PrintifyBlueprintDto>>(access.Error);
        try
        {
            var blueprints = await CachedAsync("printify:blueprints:v2", () => printify.GetBlueprintsAsync(access.Value.Token, cancellationToken), cancellationToken);
            return Result.Success(RankBlueprints(blueprints, query));
        }
        catch (PrintifyApiException exception)
        {
            return Result.Failure<IReadOnlyList<PrintifyBlueprintDto>>(await FailureAsync(access.Value, exception, cancellationToken));
        }
    }

    public async Task<Result<IReadOnlyList<PrintifyProviderDto>>> GetProvidersAsync(long blueprintId, CancellationToken cancellationToken = default)
    {
        var access = await AccessAsync(cancellationToken);
        if (access.IsFailure)
            return Result.Failure<IReadOnlyList<PrintifyProviderDto>>(access.Error);
        try
        {
            var token = access.Value.Token;
            var makers = await CachedAsync($"printify:blueprint:{blueprintId}:providers:v1", () => printify.GetBlueprintProvidersAsync(token, blueprintId, cancellationToken), cancellationToken);
            var locations = (await CachedAsync("printify:providers:v1", () => printify.GetProvidersAsync(token, cancellationToken), cancellationToken))
                .ToDictionary(provider => provider.Id);
            var providers = makers
                .Select(maker => locations.TryGetValue(maker.Id, out var known) ? known with { Title = maker.Title.Length > 0 ? maker.Title : known.Title } : maker)
                // Buyers are mostly in the United States: a provider there ships fastest and cheapest.
                .OrderByDescending(provider => IsUnitedStates(provider.Country))
                .ThenBy(provider => provider.Title, StringComparer.OrdinalIgnoreCase)
                .Select(provider => new PrintifyProviderDto(provider.Id, provider.Title, provider.Country, provider.Region))
                .ToArray();
            return Result.Success<IReadOnlyList<PrintifyProviderDto>>(providers);
        }
        catch (PrintifyApiException exception)
        {
            return Result.Failure<IReadOnlyList<PrintifyProviderDto>>(await FailureAsync(access.Value, exception, cancellationToken));
        }
    }

    public async Task<Result<PrintifyCatalogDto>> GetCatalogAsync(long blueprintId, long providerId, CancellationToken cancellationToken = default)
    {
        var access = await AccessAsync(cancellationToken);
        if (access.IsFailure)
            return Result.Failure<PrintifyCatalogDto>(access.Error);
        try
        {
            var (variants, shipping) = await CatalogAsync(access.Value.Token, blueprintId, providerId, cancellationToken);
            var us = UsShipping(shipping, variants.Select(variant => variant.Id));
            return Result.Success(new PrintifyCatalogDto(
                blueprintId, providerId,
                variants.Select(variant => new PrintifyVariantOptionDto(variant.Id, variant.Title, variant.Color, variant.Size)).ToArray(),
                variants.Select(variant => variant.Color).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                variants.Select(variant => variant.Size).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                variants.SelectMany(variant => variant.Placeholders).Select(area => area.Position).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                us?.First, us?.Additional,
                variants.SelectMany(variant => variant.Placeholders)
                    .GroupBy(area => area.Position, StringComparer.OrdinalIgnoreCase)
                    .Select(group => new PrintifyPrintAreaDto(group.Key, group.Max(area => area.Width), group.Max(area => area.Height)))
                    .ToArray()));
        }
        catch (PrintifyApiException exception)
        {
            return Result.Failure<PrintifyCatalogDto>(await FailureAsync(access.Value, exception, cancellationToken));
        }
    }

    public async Task<Result<PrintifyDraftResponseDto>> GetDraftAsync(Guid productId, CancellationToken cancellationToken = default)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not Guid userId)
            return Result.Failure<PrintifyDraftResponseDto>(ShopErrors.Unauthenticated());
        var product = await OwnedProductAsync(productId, userId, cancellationToken);
        if (product is null)
            return Result.Failure<PrintifyDraftResponseDto>(ShopErrors.ProductNotFound());

        var warnings = new List<string>();
        var content = await listingContent.GetAsync(productId, cancellationToken);
        if (content.IsFailure)
            warnings.Add("No listing content was generated for this product; write the title, description and tags here.");
        var (title, titleWarnings) = EtsyListingText.Title(content.IsSuccess ? content.Value.Title : product.Name);
        var (tags, tagWarnings) = EtsyListingText.Tags(content.IsSuccess ? content.Value.Tags.OrderBy(tag => tag.Position).Select(tag => tag.Value) : []);
        warnings.AddRange(titleWarnings);
        warnings.AddRange(tagWarnings);

        var approvedDesigns = (await ProductDesigns.ApprovedAsync(designs, mockups, productId, cancellationToken)).Select(ProductDesigns.ToDto).ToArray();
        if (approvedDesigns.Length == 0)
            warnings.Add("This product has no approved design yet; approve one before sending it to Printify.");
        var approvedMockups = (await ApprovedMockupsAsync(productId, cancellationToken))
            .Select(mockup => new EtsyDraftMockupDto(mockup.Id, storage.SignRead(mockup.StorageKey, "image", mockup.StorageVersion), mockup.MockupWidthPx, mockup.MockupHeightPx, ListingPhotos.IsAiMade(mockup)))
            .ToArray();

        var connection = (await ResolveAsync(userId, refresh: false, cancellationToken)).Connection;
        if (connection.Status == PrintifyStatuses.Connected && connection.SalesChannel != "etsy")
            warnings.Add("The connected Printify store is not linked to Etsy, so products published from it will not reach your Etsy shop.");
        var etsyConnected = await EtsyAccessAsync(userId, cancellationToken) is not null;

        var rows = await uploads.Query()
            .Where(row => row.ProductId == productId && row.PrintifyIntegration.UserId == userId)
            .OrderByDescending(row => row.AttemptedAt)
            .Take(5)
            .Select(row => new { row.PrintifyProductId, row.UploadStatus, row.ApiResponse, row.AttemptedAt, row.ErrorMessage })
            .ToListAsync(cancellationToken);
        var history = rows.Select(row =>
        {
            var state = LogState.Read(row.ApiResponse);
            return new PrintifyHistoryDto(row.PrintifyProductId, row.UploadStatus == "failed" ? "failed" : state.Stage, state.EtsyListingId,
                state.EtsyListingId is null ? null : EtsyListingUrl(state.EtsyListingId),
                new DateTimeOffset(DateTime.SpecifyKind(row.AttemptedAt, DateTimeKind.Utc)), row.ErrorMessage);
        }).ToArray();

        return Result.Success(new PrintifyDraftResponseDto(
            product.Id, product.Name, connection, title, content.IsSuccess ? content.Value.Description : product.InputDescription, tags,
            warnings, approvedDesigns, approvedMockups,
            await LastSettingsAsync(userId, cancellationToken), history, etsyConnected, content.IsSuccess));
    }

    public async Task<Result<PrintifyProductDto>> CreateProductAsync(Guid productId, CreatePrintifyProductRequestDto request, CancellationToken cancellationToken = default)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not Guid userId)
            return Result.Failure<PrintifyProductDto>(ShopErrors.Unauthenticated());
        var validation = await createValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
            return Result.Failure<PrintifyProductDto>(validation.ToValidationError());
        if (await OwnedProductAsync(productId, userId, cancellationToken) is null)
            return Result.Failure<PrintifyProductDto>(ShopErrors.ProductNotFound());
        var design = (await ProductDesigns.ApprovedAsync(designs, mockups, productId, cancellationToken)).FirstOrDefault(row => row.Id == request.DesignId);
        if (design is null)
            return Result.Failure<PrintifyProductDto>(ShopErrors.DesignNotApproved());

        var access = await AccessAsync(cancellationToken);
        if (access.IsFailure)
            return Result.Failure<PrintifyProductDto>(access.Error);
        var (integration, token, shopId, _) = access.Value;

        IReadOnlyList<PrintifyCatalogVariant> variants;
        IReadOnlyList<PrintifyShippingRate> shipping;
        try
        {
            (variants, shipping) = await CatalogAsync(token, request.BlueprintId, request.PrintProviderId, cancellationToken);
        }
        catch (PrintifyApiException exception)
        {
            return Result.Failure<PrintifyProductDto>(await FailureAsync(access.Value, exception, cancellationToken));
        }
        var chosen = request.VariantIds.ToHashSet();
        var selected = variants.Where(variant => chosen.Contains(variant.Id)).ToArray();
        if (selected.Length != chosen.Count)
            return Result.Failure<PrintifyProductDto>(Error.Validation("Some chosen colors or sizes are not made by this provider any more; choose them again."));
        var sides = request.PlacementMockupId is { } shownId
            ? await MockupSidesAsync(productId, shownId, request.PrintMockupSides, cancellationToken)
            : new MockupSides(null, []);
        // Mock-ups of only the back (or a sleeve) of the garment are printed there, not on its front.
        var shownSide = sides.PrimaryView is { } shownView && shownView != BatchMockups.Common.MockupRules.ViewFront ? shownView : null;
        var shownPosition = shownSide is null ? null : PrintifyPositionOf(shownSide);
        if (shownSide is not null && (shownPosition is null || selected.Any(variant => variant.Placeholders.All(area => area.Position != shownPosition))))
            return Result.Failure<PrintifyProductDto>(Error.Validation(
                $"The approved mock-ups show only the {SideLabel(shownSide)}, which this provider does not print. Approve the front mock-up, or choose another provider."));
        var position = shownPosition ?? request.Position
            ?? FrontPosition(selected, await EmbroideredAsync(productId, request.PlacementMockupId, cancellationToken));
        if (position is null || selected.Any(variant => variant.Placeholders.All(area => area.Position != position)))
            return Result.Failure<PrintifyProductDto>(Error.Validation("Not every chosen variant can be printed in that area; choose another print area or fewer variants."));

        // The largest print area of the chosen variants: Printify fits the same placement to every size.
        var areas = selected.SelectMany(variant => variant.Placeholders).Where(area => area.Position == position).ToArray();
        var areaWidth = areas.Max(area => area.Width);
        var areaHeight = areas.Max(area => area.Height);
        // A round product is printed as its design is arranged on it: every copy, whichever mock-ups show them.
        var arranged = sides.FrontId is { } shownMockupId
            ? await ArrangedAsync(productId, shownMockupId, design, areaWidth, areaHeight, cancellationToken)
            : PrintArrangement.None;
        var placement = arranged.Copies.Count > 0 ? arranged.Copies[0]
            : sides.FrontId is { } frontId ? await MockupPlacementAsync(productId, frontId, design, areaWidth, areaHeight, cancellationToken)
            : new PrintPlacement(request.X, request.Y, request.Scale);
        var printWidth = arranged.DesignWidthPx ?? arranged.Copies.Append(placement).Max(copy => copy.PrintedWidthPx(areaWidth));

        // Each other side the mock-ups print the design on goes on Printify's area for it, placed as that mock-up shows.
        var morePlacements = arranged.Copies.Skip(1).Select(copy => new PrintifyPlacement(position, copy.Scale, copy.X, copy.Y, copy.Angle)).ToList();
        var sideWarnings = new List<string>();
        foreach (var (view, sideMockupId) in arranged.Copies.Count > 0 ? [] : sides.Others)
        {
            // The places of a round product are all in the one print area that goes around it.
            var sidePosition = WrapPlaces.All.Contains(view) && sides.OnePrintArea ? position : PrintifyPositionOf(view);
            var sideAreas = selected.Select(variant => variant.Placeholders.FirstOrDefault(area => area.Position == sidePosition)).ToArray();
            if (sidePosition is null || sideAreas.Any(area => area is null))
            {
                sideWarnings.Add($"This provider does not print the {SideLabel(view)}, so the design shown there on the mock-ups is not printed.");
                continue;
            }
            var sideWidth = sideAreas.Max(area => area!.Width);
            var sidePlacement = await MockupPlacementAsync(productId, sideMockupId, design, sideWidth, sideAreas.Max(area => area!.Height), cancellationToken);
            morePlacements.Add(new PrintifyPlacement(sidePosition, sidePlacement.Scale, sidePlacement.X, sidePlacement.Y, sidePlacement.Angle));
            if (sidePlacement.Adjusted)
                sideWarnings.Add($"The mock-up places the design partly outside Printify's print area on the {SideLabel(view)}, so it is printed smaller or moved inside it. Check the preview on Printify.");
            printWidth = Math.Max(printWidth, sidePlacement.PrintedWidthPx(sideWidth));
        }

        var (title, _) = EtsyListingText.Title(request.Title);
        var (tags, _) = EtsyListingText.Tags(request.Tags);
        var payload = new CreatePayload(design.Id, request.BlueprintId, request.BlueprintTitle, request.PrintProviderId, request.PrintProviderTitle,
            request.VariantIds.Order().ToArray(),
            selected.Select(variant => variant.Color).OfType<string>().Distinct().ToArray(),
            selected.Select(variant => variant.Size).OfType<string>().Distinct().ToArray(),
            // Printify passes the description on to Etsy, so it carries the AI disclosure Etsy requires.
            title, EtsyListingText.WithAiDisclosure(request.Description), tags, request.Price, placement.Scale, position, placement.X, placement.Y,
            morePlacements.Count == 0 ? null : morePlacements, placement.Angle, arranged.SheetUrl);
        var payloadJson = JsonSerializer.Serialize(payload, Json);
        var key = $"product:{productId}:create:{Hash(payloadJson)}";

        var log = (await uploads.FindAsync(row => row.PrintifyIntegrationId == integration.Id && row.IdempotencyKey == key, cancellationToken)).SingleOrDefault();
        // The same product again, whatever its text: a second one would become a second, paid Etsy listing.
        if (await SameProductLogAsync(integration.Id, productId, payload, cancellationToken) is { PrintifyProductId: { } existingId } pushed)
        {
            PrintifyProduct? existing = null;
            try
            {
                existing = await printify.GetProductAsync(token, shopId, existingId, cancellationToken);
            }
            catch (PrintifyApiException exception) when (exception.Kind != PrintifyFailureKind.Rejected)
            {
                return Result.Failure<PrintifyProductDto>(await FailureAsync(access.Value, exception, cancellationToken));
            }
            catch (PrintifyApiException)
            {
                // Deleted on Printify since: make it again.
            }
            if (existing is not null)
            {
                var pushedState = LogState.Read(pushed.ApiResponse);
                if (request.KeepExistingText || Deserialize<CreatePayload>(pushed.UploadPayload)?.HasSameTextAs(payload) == true)
                    return Result.Success(ToDto(productId, existing, pushedState, shipping, alreadyCreated: true, []));
                if (existing.IsLocked)
                    return Result.Failure<PrintifyProductDto>(Error.Conflict("shop.printify_publishing", "Printify is still publishing this product. Try again in a minute."));
                try
                {
                    var updated = await printify.UpdateTextAsync(token, shopId, existingId, title, payload.Description, tags, cancellationToken);
                    pushed.UploadPayload = payloadJson;
                    await uploads.UpdateAsync(pushed, saveChange: true, cancellationToken);
                    return Result.Success(ToDto(productId, updated, pushedState, shipping, alreadyCreated: true,
                        ["The title, description and tags of the product already on Printify were updated."]));
                }
                catch (PrintifyApiException exception)
                {
                    return Result.Failure<PrintifyProductDto>(await FailureAsync(access.Value, exception, cancellationToken));
                }
            }
        }

        // A product only made on Printify is no Etsy listing yet: the shop's pace is kept when it is published (PublishAsync).
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (log is null)
        {
            log = new PrintifyUploadLog
            {
                Id = Guid.NewGuid(), PrintifyIntegrationId = integration.Id, ProductId = productId, IdempotencyKey = key, SyncType = "create",
                UploadPayload = payloadJson, UploadStatus = "pending", RetryCount = 0, AttemptedAt = now, CreatedAt = now,
            };
            await uploads.AddAsync(log, saveChange: true, cancellationToken);
        }
        else
        {
            log.UploadPayload = payloadJson;
            log.UploadStatus = "retrying";
            log.RetryCount = (log.RetryCount ?? 0) + 1;
            log.AttemptedAt = now;
            log.ErrorMessage = null;
            log.PrintifyProductId = null;
            await uploads.UpdateAsync(log, saveChange: true, cancellationToken);
        }

        PrintifyProduct created;
        // A design narrower than its print is sent enlarged to the print's width, so Printify gets the pixels it prints.
        // A pattern is sent as the one picture its mock-ups show, which is as wide as the print.
        var printFile = arranged.SheetUrl is null && design.ImageWidthPx < printWidth ? printFiles?.Resized(design.ImageUrl, design.ImageWidthPx, design.ImageHeightPx, printWidth) : null;
        try
        {
            // Printify fetches the design from its public URL: the recommended route for large files.
            PrintifyUploadedImage image;
            try
            {
                image = await printify.UploadImageAsync(token, ProductDesigns.FileName(design, 1), arranged.SheetUrl ?? printFile ?? design.ImageUrl, cancellationToken);
            }
            catch (PrintifyApiException exception) when (printFile is not null && exception.Kind is PrintifyFailureKind.Rejected or PrintifyFailureKind.Unavailable)
            {
                // The enlarged file could not be fetched (an upscale the storage plan refuses): the original still prints.
                logger.LogWarning("The enlarged print file of design {DesignId} was refused ({Kind}); sending the original.", design.Id, exception.Kind);
                printFile = null;
                image = await printify.UploadImageAsync(token, ProductDesigns.FileName(design, 1), design.ImageUrl, cancellationToken);
            }
            var priceCents = PrintifyPricing.ToCents(request.Price);
            created = await printify.CreateProductAsync(token, shopId, new PrintifyNewProduct(
                title, payload.Description, tags, request.BlueprintId, request.PrintProviderId,
                // Every variant the provider makes is sent; only the chosen ones are sold.
                variants.Select(variant => new PrintifyVariantPrice(variant.Id, priceCents, chosen.Contains(variant.Id))).ToArray(),
                image.Id, position, placement.Scale, placement.X, placement.Y, morePlacements.Count == 0 ? null : morePlacements, placement.Angle), cancellationToken);
        }
        catch (PrintifyApiException exception)
        {
            await FailAsync(log, exception, cancellationToken);
            return Result.Failure<PrintifyProductDto>(await FailureAsync(access.Value, exception, cancellationToken));
        }

        var state = new LogState(PrintifyStages.Created, null, null, 0, false);
        log.PrintifyProductId = created.Id;
        log.UploadStatus = "success";
        log.CompletedAt = timeProvider.GetUtcNow().UtcDateTime;
        log.ApiResponse = state.Write();
        await uploads.UpdateAsync(log, saveChange: false, cancellationToken);
        integration.TotalProductsUploaded = (integration.TotalProductsUploaded ?? 0) + 1;
        integration.LastSyncAt = log.CompletedAt;
        integration.UpdatedAt = log.CompletedAt;
        // The connection is tracked: only these columns are written, not a store the seller changed meanwhile.
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success(ToDto(productId, created, state, shipping, alreadyCreated: false,
            [.. PrintWarnings(design, placement, printWidth, printFile is not null), .. sideWarnings]));
    }

    public async Task<Result<PrintifyProductDto>> PublishAsync(Guid productId, string printifyProductId, PublishPrintifyProductRequestDto request, CancellationToken cancellationToken = default)
    {
        var validation = await publishValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
            return Result.Failure<PrintifyProductDto>(validation.ToValidationError());
        var context = await ProductContextAsync(productId, printifyProductId, cancellationToken);
        if (context.IsFailure)
            return Result.Failure<PrintifyProductDto>(context.Error);
        var (access, log) = context.Value;
        var (integration, token, shopId, _) = access;
        // Etsy requires items a partner makes to name it; a listing without one can cost the seller the shop.
        if (await MissingProductionPartnerAsync(cancellationToken))
            return Result.Failure<PrintifyProductDto>(ShopErrors.NoProductionPartner());
        // Publishing makes the product an Etsy listing: it counts toward the shop's pace, unless it was sent already.
        if (pace is not null && LogState.Read(log.ApiResponse).PublishRequestedAt is null
            && await pace.CheckAsync(integration.UserId, cancellationToken) is { Allowed: false } paced)
            return Result.Failure<PrintifyProductDto>(ShopErrors.ListingPace(paced.Reason!));

        try
        {
            var current = await printify.GetProductAsync(token, shopId, printifyProductId, cancellationToken);
            var prices = request.Prices.ToDictionary(price => price.VariantId, price => price.Price);
            var unknown = prices.Keys.Except(current.Variants.Select(variant => variant.Id)).Any();
            if (unknown)
                return Result.Failure<PrintifyProductDto>(Error.Validation("A priced variant is not part of this Printify product."));
            var belowCost = current.Variants.FirstOrDefault(variant => prices.TryGetValue(variant.Id, out var price) && PrintifyPricing.ToCents(price) < variant.CostCents);
            if (belowCost is not null)
                return Result.Failure<PrintifyProductDto>(Error.Validation($"{belowCost.Title} is priced below what Printify charges to make it (${PrintifyPricing.FromCents(belowCost.CostCents):0.00})."));

            // Variants left out of the prices are not sold; the ones priced are.
            await printify.UpdatePricesAsync(token, shopId, printifyProductId, current.Variants
                .Select(variant => prices.TryGetValue(variant.Id, out var price)
                    ? new PrintifyVariantPrice(variant.Id, PrintifyPricing.ToCents(price), true)
                    : new PrintifyVariantPrice(variant.Id, variant.PriceCents, false))
                .ToArray(), cancellationToken);
            await printify.PublishAsync(token, shopId, printifyProductId, cancellationToken);
        }
        catch (PrintifyApiException exception)
        {
            return Result.Failure<PrintifyProductDto>(await FailureAsync(access, exception, cancellationToken));
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var state = LogState.Read(log.ApiResponse) with { Stage = PrintifyStages.Publishing, PublishRequestedAt = now };
        log.ApiResponse = state.Write();
        log.ErrorMessage = null;
        await uploads.UpdateAsync(log, saveChange: true, cancellationToken);
        return await SyncAsync(productId, printifyProductId, new SyncPrintifyProductRequestDto([], false), cancellationToken);
    }

    public async Task<Result<PrintifyProductDto>> SyncAsync(Guid productId, string printifyProductId, SyncPrintifyProductRequestDto request, CancellationToken cancellationToken = default)
    {
        var context = await ProductContextAsync(productId, printifyProductId, cancellationToken);
        if (context.IsFailure)
            return Result.Failure<PrintifyProductDto>(context.Error);
        var (access, log) = context.Value;
        var (integration, token, shopId, _) = access;

        PrintifyProduct product;
        IReadOnlyList<PrintifyShippingRate> shipping;
        try
        {
            product = await printify.GetProductAsync(token, shopId, printifyProductId, cancellationToken);
            shipping = await CachedShippingAsync(token, product, log, cancellationToken);
        }
        catch (PrintifyApiException exception)
        {
            return Result.Failure<PrintifyProductDto>(await FailureAsync(access, exception, cancellationToken));
        }

        var state = LogState.Read(log.ApiResponse);
        var warnings = new List<string>();
        var now = timeProvider.GetUtcNow();
        if (product.ExternalId is { } listingId)
        {
            if (state.Stage != PrintifyStages.Published && await MissingProductionPartnerAsync(cancellationToken))
                warnings.Add(NoProductionPartner);
            state = state with { Stage = PrintifyStages.Published, EtsyListingId = listingId };
            if (!state.MediaAttempted && request.MockupIds.Count > 0)
            {
                var (attached, mediaWarnings) = await AttachMediaAsync(productId, listingId, request, product.Title, cancellationToken);
                state = state with { MediaAttempted = true, MediaAttached = attached };
                warnings.AddRange(mediaWarnings);
            }
        }
        else if (state.Stage == PrintifyStages.Publishing && !product.IsLocked && state.PublishRequestedAt is { } asked
            && now.UtcDateTime - asked > PublishGrace)
        {
            // Printify reports an Etsy refusal only on its own site, by unlocking the product without a listing.
            warnings.Add("Printify finished without creating the Etsy listing. Open the product on Printify to see why (often the Etsy shop currency or a price below Etsy's minimum), fix it, then publish again.");
            state = state with { Stage = PrintifyStages.Created };
        }

        if (state.Write() != log.ApiResponse)
        {
            log.ApiResponse = state.Write();
            await uploads.UpdateAsync(log, saveChange: true, cancellationToken);
        }
        return Result.Success(ToDto(productId, product, state, shipping, alreadyCreated: false, warnings));
    }

    public async Task<Result<PrintifyProductDto>> UpdateListingTextAsync(Guid productId, string printifyProductId, CancellationToken cancellationToken = default)
    {
        var context = await ProductContextAsync(productId, printifyProductId, cancellationToken);
        if (context.IsFailure)
            return Result.Failure<PrintifyProductDto>(context.Error);
        var (access, log) = context.Value;
        var (_, token, shopId, _) = access;
        var content = await listingContent.GetAsync(productId, cancellationToken);
        if (content.IsFailure)
            return Result.Failure<PrintifyProductDto>(Error.Validation("This product has no listing to send yet; write its title, description and tags first."));

        // The same cleaning as a new product gets, so Etsy accepts the text Printify passes on.
        var (title, warnings) = EtsyListingText.Title(content.Value.Title);
        var (tags, tagWarnings) = EtsyListingText.Tags(content.Value.Tags.OrderBy(tag => tag.Position).Select(tag => tag.Value));
        var description = EtsyListingText.WithAiDisclosure(content.Value.Description);
        PrintifyProduct product;
        IReadOnlyList<PrintifyShippingRate> shipping;
        var sentToEtsy = false;
        try
        {
            var current = await printify.GetProductAsync(token, shopId, printifyProductId, cancellationToken);
            if (current.IsLocked)
                return Result.Failure<PrintifyProductDto>(Error.Conflict("shop.printify_publishing", "Printify is still publishing this product. Try again in a minute."));
            product = await printify.UpdateTextAsync(token, shopId, printifyProductId, title, description, tags, cancellationToken);
            // On Etsy already: Printify passes the text on only when asked to publish, and only the text is asked for.
            sentToEtsy = current.ExternalId is not null;
            if (sentToEtsy)
                await printify.PublishTextAsync(token, shopId, printifyProductId, cancellationToken);
            shipping = await CachedShippingAsync(token, product, log, cancellationToken);
        }
        catch (PrintifyApiException exception)
        {
            return Result.Failure<PrintifyProductDto>(await FailureAsync(access, exception, cancellationToken));
        }

        // The push of the next run compares its text with this one: the same text is not sent again.
        if (Deserialize<CreatePayload>(log.UploadPayload) is { } payload)
        {
            log.UploadPayload = JsonSerializer.Serialize(payload with { Title = title, Description = description, Tags = tags }, Json);
            await uploads.UpdateAsync(log, saveChange: true, cancellationToken);
        }
        return Result.Success(ToDto(productId, product, LogState.Read(log.ApiResponse), shipping, alreadyCreated: true,
        [
            .. warnings, .. tagWarnings,
            sentToEtsy
                ? "The new title, description and tags were sent to Printify, which updates the Etsy listing in a few minutes."
                : "The new title, description and tags were saved on the Printify product.",
        ]));
    }

    /// <summary>Below this the print looks soft; Printify's print areas are drawn at 300 DPI.</summary>
    internal const int SoftPrintDpi = 150;

    /// <summary>What the seller should check on Printify's preview: a soft print, or a design the mock-up placed off the print area.</summary>
    internal static IReadOnlyList<string> PrintWarnings(DesignImage design, PrintPlacement placement, int printWidth, bool enlarged)
    {
        var warnings = new List<string>();
        // The design's own pixels decide the sharpness; enlarging it only spares Printify's low-resolution refusal.
        var dpi = printWidth > 0 && design.ImageWidthPx > 0 ? (int)Math.Round(300.0 * design.ImageWidthPx / printWidth) : 300;
        if (dpi < SoftPrintDpi)
            warnings.Add($"The design is {design.ImageWidthPx}px wide for a print {printWidth}px wide (about {dpi} DPI){(enlarged ? "; it was enlarged for Printify but may print soft" : "")}. Check the preview on Printify.");
        if (placement.Adjusted)
            warnings.Add("The mock-up places the design partly outside Printify's print area, so it is printed smaller or moved inside it. Check the preview on Printify.");
        return warnings;
    }

    internal const string NoProductionPartner =
        "Your Etsy shop lists no production partner. Etsy requires one for items a partner makes: add Printify under Shop Manager > Settings > Production partners, then add it to this listing.";

    /// <summary>
    /// True when the seller's Etsy shop names no production partner, which Etsy requires for print-on-demand items and
    /// may treat as misrepresenting who makes them. False when it has one or Etsy cannot be asked.
    /// </summary>
    private async Task<bool> MissingProductionPartnerAsync(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not Guid userId || await EtsyAccessAsync(userId, cancellationToken) is not { } connection)
            return false;
        try
        {
            return await etsy.GetProductionPartnersAsync(connection.AccessToken, connection.Integration.EtsyShopId, cancellationToken) is { Count: 0 };
        }
        catch (Exception exception) when (exception is EtsyApiException or HttpRequestException)
        {
            logger.LogWarning("Production partners of Etsy shop {ShopId} could not be read: {Error}.", connection.Integration.EtsyShopId, exception.GetType().Name);
            return false;
        }
    }

    /// <summary>How a design is arranged on the print of a round product.</summary>
    /// <param name="Copies">The copies of it, from left to right; of a pattern, its one picture.</param>
    /// <param name="SheetUrl">The picture a pattern is printed as, instead of the design.</param>
    /// <param name="DesignWidthPx">How wide the largest copy on that picture is printed.</param>
    private sealed record PrintArrangement(IReadOnlyList<PrintPlacement> Copies, string? SheetUrl = null, int? DesignWidthPx = null)
    {
        public static readonly PrintArrangement None = new([]);
    }

    /// <summary>
    /// How the design is arranged on the round product a mock-up shows. Nothing for a mock-up of anything else, or of a job
    /// that keeps no arrangement.
    /// </summary>
    private async Task<PrintArrangement> ArrangedAsync(Guid productId, Guid mockupId, DesignImage design, int areaWidth, int areaHeight,
        CancellationToken cancellationToken)
    {
        var shown = await mockups.Query()
            .Where(mockup => mockup.Id == mockupId && mockup.ProductId == productId && mockup.DeletedAt == null && mockup.MockupTemplateId != null)
            .Select(mockup => new
            {
                mockup.DesignImageId,
                TemplateId = mockup.MockupTemplateId!.Value,
                Area = mockup.MockupTemplate!.PrintAreaConfig,
                Job = mockup.BatchJobProduct != null ? mockup.BatchJobProduct.BatchJob.Config : null,
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (shown?.DesignImageId is not Guid designId || WrapPlaces.Of(shown.Area) is null)
            return PrintArrangement.None;
        var items = BatchMockups.Common.WrapLayouts.Of(shown.Job, designId, BatchMockups.Common.MockupRules.MainTemplateId(shown.Area) ?? shown.TemplateId) ?? [];
        if (BatchMockups.Common.WrapLayouts.NeedsSheet(items))
            return BatchMockups.Common.WrapLayouts.AspectOf(shown.Area) is { } aspect && SheetUrl(design, BatchMockups.Common.WrapLayouts.SheetOf(designId, items, aspect).StorageKey) is { } url
                ? new PrintArrangement([new PrintPlacement(0.5, 0.5, 1)], url,
                    (int)Math.Ceiling(BatchMockups.Common.WrapLayouts.CopiesOf(items.Select(item => item with { Pattern = null }), design.ImageWidthPx, design.ImageHeightPx, areaWidth, areaHeight)
                        .Max(copy => copy.Width)))
                : PrintArrangement.None;
        return new PrintArrangement(items
            .OrderBy(item => item.X + item.Width / 2)
            .Select(item => PrintPlacement.FromMockup(new MockupPosition(0, 0, areaWidth, areaHeight),
                new MockupPosition((int)Math.Round(item.X * areaWidth), (int)Math.Round(item.Y * areaHeight),
                    Math.Max(1, (int)Math.Round(item.Width * areaWidth)), Math.Max(1, (int)Math.Round(item.Height * areaHeight))),
                design.ImageWidthPx, design.ImageHeightPx, areaWidth, areaHeight, item.Rotation))
            .ToList());
    }

    // The pictures made of a design are stored beside it.
    private static string? SheetUrl(DesignImage design, string sheetKey)
    {
        var at = design.ImageUrl.LastIndexOf(design.StorageKey, StringComparison.Ordinal);
        return at < 0 ? null : $"{design.ImageUrl[..at]}{sheetKey}.png";
    }

    /// <summary>
    /// Where the design sits on an approved mock-up of this product, as a placement in Printify's print area. The
    /// template's print area stands for Printify's; a box the seller moved or resized on the mock-up places the design in
    /// it. A mock-up that cannot be read gives the design as large as fits, centered, as the template shows it.
    /// </summary>
    private async Task<PrintPlacement> MockupPlacementAsync(Guid productId, Guid mockupId, DesignImage design, int areaWidth, int areaHeight,
        CancellationToken cancellationToken)
    {
        var fitted = PrintPlacement.Fitted(design.ImageWidthPx, design.ImageHeightPx, areaWidth, areaHeight);
        var shown = await mockups.Query()
            .Where(mockup => mockup.Id == mockupId && mockup.ProductId == productId && mockup.DeletedAt == null && mockup.MockupTemplateId != null)
            .Select(mockup => new
            {
                mockup.DesignImageId,
                TemplateId = mockup.MockupTemplateId!.Value,
                mockup.GarmentColor,
                Area = mockup.MockupTemplate!.PrintAreaConfig,
                Job = mockup.BatchJobProduct != null ? mockup.BatchJobProduct.BatchJob.Config : null,
            })
            .SingleOrDefaultAsync(cancellationToken);
        // Printify's print area on the template photo, and where the template puts the design inside it.
        if (shown is null || BatchMockups.Common.MockupRules.PrintifyFrameOf(shown.Area) is not { } frame
            || BatchMockups.Common.MockupRules.ParsePrintLayout(shown.Area)?.Main is not { } placed)
            return fitted;

        // Where the job puts the design on this template, when the seller moved it for the run.
        if (shown.Job is not null)
            placed = BatchMockups.Common.MockupRules.WithPlacement(new BatchMockups.Common.MockupRules.MockupPrintLayout(BatchMockups.Common.MockupRules.ViewFront, [placed]),
                BatchMockups.Common.MockupRules.ReadTemplatePlacements(shown.Job).GetValueOrDefault(shown.TemplateId)).Main;

        // The seller's own box for this mock-up: same design, template and garment color.
        var color = shown.GarmentColor?.TrimStart('#');
        var own = shown.Job is null || shown.DesignImageId is null
            ? null
            : BatchMockups.Common.MockupRules.ReadOverrides(shown.Job)
                .Where(entry => entry.Key.StartsWith($"{shown.DesignImageId:N}.", StringComparison.Ordinal)
                    && entry.Value is { Removed: false } && entry.Value.MockupTemplateId == shown.TemplateId
                    && string.Equals(entry.Value.GarmentColor?.TrimStart('#'), color, StringComparison.OrdinalIgnoreCase))
                .Select(entry => entry.Value.PrintArea is { } moved
                    ? placed with { X = moved.X, Y = moved.Y, Width = moved.Width, Height = moved.Height, Rotation = 0 }
                    : entry.Value.Areas?.FirstOrDefault(area => area.Key == BatchMockups.Common.MockupRules.MainAreaKey))
                .FirstOrDefault(box => box is not null);
        var box = own ?? placed;
        var boxed = BatchMockups.Common.MockupRules.AreaPosition(box);
        // On a round product both are taken on the unrolled print, as the mock-up draws the design there.
        if (BatchMockups.Common.MockupRules.CurveOf(shown.Area) is { } curve)
            (frame, boxed) = (curve.Unroll(frame), curve.Unroll(boxed));
        // A mug's photo shows one side of the print that wraps around it: the design is placed in that part.
        return BatchMockups.Common.MockupRules.PrintifyBoxOf(shown.Area) is { } part
            ? PrintPlacement.FromMockup(frame, boxed, design.ImageWidthPx, design.ImageHeightPx,
                (int)Math.Round(areaWidth * part.Width), (int)Math.Round(areaHeight * part.Height), box.Rotation).Within(part)
            : PrintPlacement.FromMockup(frame, boxed, design.ImageWidthPx, design.ImageHeightPx, areaWidth, areaHeight, box.Rotation);
    }

    /// <summary>
    /// Adds approved APCS mock-ups (in front of Printify's, or just behind its first photo) to Printify's Etsy listing.
    /// A Printify product carries the design and its mock-ups only: no video goes with it.
    /// </summary>
    private async Task<(int Attached, IReadOnlyList<string> Warnings)> AttachMediaAsync(
        Guid productId, string listingId, SyncPrintifyProductRequestDto request, string title, CancellationToken cancellationToken)
    {
        var warnings = new List<string>();
        if (currentUser.UserId is not Guid userId || await EtsyAccessAsync(userId, cancellationToken) is not { } connection)
        {
            warnings.Add("Connect Etsy on the Shop page to add the APCS mock-ups to this listing.");
            return (0, warnings);
        }

        var approved = (await ApprovedMockupsAsync(productId, cancellationToken)).ToDictionary(mockup => mockup.Id);
        var attached = 0;
        foreach (var (mockupId, index) in request.MockupIds.Where(approved.ContainsKey).Take(MaxAttachedImages).Select((id, index) => (id, index)))
        {
            var mockup = approved[mockupId];
            try
            {
                var image = await storage.ReadImageAsync(mockup.StorageKey, mockup.StorageVersion, cancellationToken);
                // Rank 1 is the photo the listing opens on; behind Printify's, it stays the garment Printify ships.
                await etsy.UploadListingImageAsync(connection.AccessToken, connection.Integration.EtsyShopId, listingId, image,
                    $"apcs-mockup-{index + 1}.png", index + (request.AfterPrintifyPhoto ? 2 : 1), title, cancellationToken);
                attached++;
            }
            catch (Exception exception) when (exception is EtsyApiException or HttpRequestException or IOException)
            {
                logger.LogWarning("Mock-up {Index} for Etsy listing {ListingId} failed: {Error}.", index + 1, listingId, exception.GetType().Name);
                warnings.Add($"Mock-up {index + 1} could not be added to the Etsy listing{(exception is EtsyApiException { Reason: { } reason } ? $": {reason}" : ".")}");
            }
        }
        return (attached, warnings);
    }

    private async Task<(EtsyIntegration Integration, string AccessToken)?> EtsyAccessAsync(Guid userId, CancellationToken cancellationToken)
    {
        try
        {
            return await shops.ConnectedAccessAsync(userId, cancellationToken);
        }
        catch (EtsyApiException exception)
        {
            logger.LogWarning("Etsy access for user {UserId} failed: {Kind}.", userId, exception.Kind);
            return null;
        }
    }

    private async Task<Result<(PrintifyAccess Access, PrintifyUploadLog Log)>> ProductContextAsync(Guid productId, string printifyProductId, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not Guid userId)
            return Result.Failure<(PrintifyAccess, PrintifyUploadLog)>(ShopErrors.Unauthenticated());
        var access = await AccessAsync(cancellationToken);
        if (access.IsFailure)
            return Result.Failure<(PrintifyAccess, PrintifyUploadLog)>(access.Error);
        // Only a Printify product APCS made from this product, in the connected store, can be published or synced here.
        var log = (await uploads.FindAsync(row => row.ProductId == productId && row.PrintifyIntegrationId == access.Value.Integration.Id
                && row.PrintifyProductId == printifyProductId && row.UploadStatus == "success", cancellationToken))
            .OrderByDescending(row => row.AttemptedAt)
            .FirstOrDefault();
        return log is null
            ? Result.Failure<(PrintifyAccess, PrintifyUploadLog)>(ShopErrors.PrintifyProductNotFound())
            : Result.Success((access.Value, log));
    }

    /// <summary>The seller's usable Printify key and store, or why there is none (in words that point to the fix).</summary>
    private async Task<Result<PrintifyAccess>> AccessAsync(CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not Guid userId)
            return Result.Failure<PrintifyAccess>(ShopErrors.Unauthenticated());
        var (connection, access) = await ResolveAsync(userId, refresh: false, cancellationToken);
        return access is not null
            ? Result.Success(access)
            : Result.Failure<PrintifyAccess>(connection.Status switch
            {
                PrintifyStatuses.NotConnected => ShopErrors.PrintifyNotConnected(),
                PrintifyStatuses.NoStore => ShopErrors.PrintifyNoStore(),
                PrintifyStatuses.Unavailable => ShopErrors.PrintifyUnavailable(),
                _ => ShopErrors.PrintifyKeyInvalid(),
            });
    }

    /// <summary>
    /// A key refused mid-way is the seller's to fix on API Keys; the remembered store is dropped so the next call
    /// checks the key again instead of trusting the cache.
    /// </summary>
    private async Task<Error> FailureAsync(PrintifyAccess access, PrintifyApiException exception, CancellationToken cancellationToken)
    {
        logger.LogWarning("Printify call for integration {IntegrationId} failed: {Kind}.", access.Integration.Id, exception.Kind);
        if (exception.Kind == PrintifyFailureKind.Unauthorized)
            await cache.RemoveAsync(StoreKey(access.Integration.UserId, access.KeyId), cancellationToken);
        return ShopErrors.PrintifyRejected(exception.Kind, exception.Reason);
    }
    private async Task FailAsync(PrintifyUploadLog log, PrintifyApiException exception, CancellationToken cancellationToken)
    {
        var message = exception.Reason is { } reason ? $"Printify refused: {reason}" : exception.Message;
        log.UploadStatus = "failed";
        log.ErrorMessage = message.Length <= 2000 ? message : message[..2000];
        log.CompletedAt = timeProvider.GetUtcNow().UtcDateTime;
        await uploads.UpdateAsync(log, saveChange: true, cancellationToken);
    }

    private async Task<(IReadOnlyList<PrintifyCatalogVariant> Variants, IReadOnlyList<PrintifyShippingRate> Shipping)> CatalogAsync(
        string token, long blueprintId, long providerId, CancellationToken cancellationToken)
    {
        var variants = await CachedAsync($"printify:catalog:{blueprintId}:{providerId}:variants:v2",
            () => printify.GetVariantsAsync(token, blueprintId, providerId, cancellationToken), cancellationToken);
        var shipping = await CachedAsync($"printify:catalog:{blueprintId}:{providerId}:shipping:v1",
            () => printify.GetShippingAsync(token, blueprintId, providerId, cancellationToken), cancellationToken);
        return (variants, shipping);
    }

    private async Task<IReadOnlyList<PrintifyShippingRate>> CachedShippingAsync(string token, PrintifyProduct product, PrintifyUploadLog log, CancellationToken cancellationToken)
    {
        var payload = Deserialize<CreatePayload>(log.UploadPayload);
        if (payload is null)
            return [];
        return (await CatalogAsync(token, payload.BlueprintId, payload.PrintProviderId, cancellationToken)).Shipping;
    }

    private async Task<IReadOnlyList<T>> CachedAsync<T>(string key, Func<Task<IReadOnlyList<T>>> load, CancellationToken cancellationToken)
    {
        var cached = await cache.GetAsync<T[]>(key, cancellationToken);
        if (cached is not null)
            return cached;
        var loaded = (await load()).ToArray();
        await cache.SetAsync(key, loaded, CatalogLifetime, cancellationToken);
        return loaded;
    }

    /// <summary>The US rate for one item and each extra one, over the given variants (the highest, to be safe).</summary>
    internal static (decimal First, decimal Additional)? UsShipping(IReadOnlyList<PrintifyShippingRate> rates, IEnumerable<long> variantIds)
    {
        var ids = variantIds.ToHashSet();
        var us = rates.Where(rate => rate.Countries.Any(IsUnitedStates) && (rate.VariantIds.Count == 0 || rate.VariantIds.Any(ids.Contains))).ToArray();
        if (us.Length == 0)
            us = rates.Where(rate => rate.Countries.Any(country => country.Equals("REST_OF_THE_WORLD", StringComparison.OrdinalIgnoreCase))).ToArray();
        return us.Length == 0
            ? null
            : (PrintifyPricing.FromCents(us.Max(rate => rate.FirstItemCents)), PrintifyPricing.FromCents(us.Max(rate => rate.AdditionalItemCents)));
    }

    private static PrintifyProductDto ToDto(Guid productId, PrintifyProduct product, LogState state, IReadOnlyList<PrintifyShippingRate> shipping,
        bool alreadyCreated, IReadOnlyList<string> warnings)
    {
        var enabled = product.Variants.Where(variant => variant.IsEnabled).ToArray();
        var us = UsShipping(shipping, enabled.Select(variant => variant.Id));
        var shippingCost = us?.First ?? 0;
        var listingId = product.ExternalId ?? state.EtsyListingId;
        return new PrintifyProductDto(
            productId, product.Id, product.Title,
            product.ExternalId is not null ? PrintifyStages.Published : state.Stage,
            listingId,
            listingId is null ? null : EtsyListingUrl(listingId),
            enabled.Select(variant =>
            {
                var cost = PrintifyPricing.FromCents(variant.CostCents);
                var price = PrintifyPricing.FromCents(variant.PriceCents);
                return new PrintifyProductVariantDto(variant.Id, variant.Title, cost, price, variant.IsEnabled,
                    PrintifyPricing.EstimatedFees(price, shippingCost), PrintifyPricing.EstimatedProfit(price, cost, shippingCost));
            }).ToArray(),
            us?.First, alreadyCreated, state.MediaAttached, warnings);
    }

    internal static IReadOnlyList<PrintifyBlueprintDto> RankBlueprints(IReadOnlyList<PrintifyBlueprint> blueprints, string? query)
    {
        var words = (string.IsNullOrWhiteSpace(query) ? "unisex tee" : query)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string Haystack(PrintifyBlueprint blueprint) => $"{blueprint.Title} {blueprint.Brand} {blueprint.Model}";
        return blueprints
            .Where(blueprint => words.All(word => Haystack(blueprint).Contains(word, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(blueprint => words.All(word => blueprint.Title.Contains(word, StringComparison.OrdinalIgnoreCase)))
            .ThenBy(blueprint => blueprint.Title.Length)
            .Take(30)
            .Select(blueprint => new PrintifyBlueprintDto(blueprint.Id, blueprint.Title, blueprint.Brand, blueprint.Model, blueprint.ImageUrl, blueprint.ImageUrls))
            .ToArray();
    }

    private static bool IsUnitedStates(string? country) =>
        country is not null && (country.Equals("US", StringComparison.OrdinalIgnoreCase) || country.Equals("United States", StringComparison.OrdinalIgnoreCase)
            || country.Equals("USA", StringComparison.OrdinalIgnoreCase));

    private async Task<PrintifyProductSettingsDto> LastSettingsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var last = await uploads.Query()
            .Where(row => row.PrintifyIntegration.UserId == userId && row.SyncType == "create")
            .OrderByDescending(row => row.AttemptedAt)
            .Select(row => row.UploadPayload)
            .FirstOrDefaultAsync(cancellationToken);
        return Deserialize<CreatePayload>(last) is { } payload
            ? new PrintifyProductSettingsDto(payload.BlueprintId, payload.BlueprintTitle, payload.PrintProviderId, payload.PrintProviderTitle,
                payload.Colors, payload.Sizes, payload.Price)
            : new PrintifyProductSettingsDto(null, null, null, null, [], [], DefaultPrice);
    }

    /// <summary>The latest push that made this same product (design, garment, variants, price and print) in this store.</summary>
    private async Task<PrintifyUploadLog?> SameProductLogAsync(Guid integrationId, Guid productId, CreatePayload payload, CancellationToken cancellationToken) =>
        (await uploads.FindAsync(row => row.PrintifyIntegrationId == integrationId && row.ProductId == productId && row.SyncType == "create"
                && row.UploadStatus == "success" && row.PrintifyProductId != null, cancellationToken))
            .OrderByDescending(row => row.AttemptedAt)
            .FirstOrDefault(row => Deserialize<CreatePayload>(row.UploadPayload)?.MakesSameProductAs(payload) == true);

    private Task<Product?> OwnedProductAsync(Guid productId, Guid userId, CancellationToken cancellationToken) =>
        products.Query().Where(product => product.Id == productId && product.UserId == userId && product.DeletedAt == null)
            .SingleOrDefaultAsync(cancellationToken);

    private async Task<IReadOnlyList<MockupImage>> ApprovedMockupsAsync(Guid productId, CancellationToken cancellationToken)
    {
        var approved = await mockups.Query()
            .Include(mockup => mockup.MockupTemplate)
            .Where(mockup => mockup.ProductId == productId && mockup.DeletedAt == null && mockup.ApprovalStatus == "approved"
                && mockup.ApprovedRevision == mockup.MetadataRevision)
            .OrderBy(mockup => mockup.CreatedAt)
            .ToListAsync(cancellationToken);
        return (await current.SellableAsync(approved, cancellationToken)).Take(Validators.PublishEtsyDraftValidator.MaxImages).ToArray();
    }

    private static T? Deserialize<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            return JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..32].ToLowerInvariant();

    private static string Truncate(string value) => value.Length <= 100 ? value : value[..100];

    private sealed record PrintifyAccess(PrintifyIntegration Integration, string Token, long ShopId, Guid KeyId);

    /// <summary>What a create push sent; also the next push's defaults.</summary>
    internal sealed record CreatePayload(
        Guid DesignId, long BlueprintId, string? BlueprintTitle, long PrintProviderId, string? PrintProviderTitle,
        IReadOnlyList<long> VariantIds, IReadOnlyList<string> Colors, IReadOnlyList<string> Sizes,
        string Title, string Description, IReadOnlyList<string> Tags, decimal Price, double Scale, string Position, double X = 0.5, double Y = 0.5,
        IReadOnlyList<PrintifyPlacement>? MorePlacements = null, int Angle = 0, string? SheetUrl = null)
    {
        public bool MakesSameProductAs(CreatePayload other) =>
            DesignId == other.DesignId && BlueprintId == other.BlueprintId && PrintProviderId == other.PrintProviderId
            && VariantIds.SequenceEqual(other.VariantIds) && Price == other.Price && Position == other.Position
            && SheetUrl == other.SheetUrl && Same(Scale, other.Scale) && Same(X, other.X) && Same(Y, other.Y) && Angle == other.Angle
            && (MorePlacements ?? []).SequenceEqual(other.MorePlacements ?? []);

        // A share of the print area read back from the last push: equal within rounding.
        private static bool Same(double a, double b) => Math.Abs(a - b) < 1e-9;

        public bool HasSameTextAs(CreatePayload other) =>
            Title == other.Title && Description == other.Description && Tags.SequenceEqual(other.Tags);
    }

    /// <summary>The front mock-up a print follows, and an approved mock-up of each other side of its garment, by side.</summary>
    /// <param name="FrontId">The mock-up the main print follows: the garment's front, or the side shown when only sides are approved.</param>
    /// <param name="PrimaryView">The side that mock-up shows; null when it is not a template's photo.</param>
    /// <param name="OnePrintArea">The sides are places of a round product, named left, center and right: they share its print area.</param>
    internal sealed record MockupSides(Guid? FrontId, IReadOnlyList<(string View, Guid MockupId)> Others, string? PrimaryView = null, bool OnePrintArea = false);

    // Each place of a round product an approved mock-up shows, the one shown first.
    private static MockupSides PlacesShown(IReadOnlyList<MockupImage> approved, MockupImage shown, Guid mainId, bool withSides)
    {
        var shownPlace = WrapPlaces.Of(shown.MockupTemplate!.PrintAreaConfig);
        var others = new List<(string, Guid)>();
        foreach (var place in WrapPlaces.All.Where(place => withSides && place != shownPlace))
        {
            var ofPlace = approved.FirstOrDefault(mockup => mockup.MockupTemplate is { } template && WrapPlaces.Of(template.PrintAreaConfig) == place
                && (BatchMockups.Common.MockupRules.MainTemplateId(template.PrintAreaConfig) ?? template.Id) == mainId);
            if (ofPlace is not null)
                others.Add((place, ofPlace.Id));
        }
        return new MockupSides(shown.Id, others, OnePrintArea: true);
    }

    /// <summary>
    /// Only other sides of the garment are approved, not its front: the one shown is printed on its own Printify area
    /// instead of the front, with each other approved side beside it.
    /// </summary>
    private static MockupSides OtherSidesOnly(IReadOnlyList<MockupImage> approved, MockupImage shown, Guid mainId, bool withSides)
    {
        var view = BatchMockups.Common.MockupRules.ParseView(shown.MockupTemplate!.PrintAreaConfig);
        if (!withSides)
            return new MockupSides(shown.Id, [], view);
        var others = new List<(string, Guid)>();
        foreach (var other in BatchMockups.Common.MockupRules.OtherViews.Where(item => item != view))
        {
            var onSide = approved.Where(mockup => mockup.MockupTemplate is not null
                && BatchMockups.Common.MockupRules.MainTemplateId(mockup.MockupTemplate.PrintAreaConfig) == mainId
                && BatchMockups.Common.MockupRules.ParseView(mockup.MockupTemplate.PrintAreaConfig) == other).ToArray();
            var side = onSide.FirstOrDefault(mockup => string.Equals(mockup.GarmentColor, shown.GarmentColor, StringComparison.OrdinalIgnoreCase))
                ?? onSide.FirstOrDefault();
            if (side is not null)
                others.Add((other, side.Id));
        }
        return new MockupSides(shown.Id, others, view);
    }

    /// <summary>
    /// The print area the front of the design goes on: one every chosen variant has, embroidered for an embroidered product
    /// and printed for any other when the provider does the front both ways (a cap's <c>front</c> and <c>front_dtf</c>,
    /// whose names do not say which is which), else the front however it is done, else the first area.
    /// </summary>
    internal static string? FrontPosition(IReadOnlyList<PrintifyCatalogVariant> selected, bool embroidered)
    {
        if (selected.Count == 0) return null;
        var shared = selected[0].Placeholders
            .Where(area => selected.All(variant => variant.Placeholders.Any(other => other.Position == area.Position)))
            .ToList();
        var front = BatchMockups.Common.MockupRules.ViewFront;
        return BatchMockups.Printify.PrintifyTemplateBuilder.PositionIn(front, shared.Where(area => area.IsEmbroidery == embroidered).Select(area => area.Position))
            ?? BatchMockups.Printify.PrintifyTemplateBuilder.PositionIn(front, shared.Select(area => area.Position))
            ?? (selected[0].Placeholders.Count > 0 ? selected[0].Placeholders[0].Position : null);
    }

    /// <summary>
    /// Whether the mock-ups were made from a template of embroidered products (an embroidered cap): the Printify link of
    /// the template the mock-up's side belongs to says so. False without a mock-up or a link.
    /// </summary>
    private async Task<bool> EmbroideredAsync(Guid productId, Guid? mockupId, CancellationToken cancellationToken)
    {
        if (mockupId is not Guid id) return false;
        var template = await mockups.Query()
            .Where(mockup => mockup.Id == id && mockup.ProductId == productId && mockup.MockupTemplate != null)
            .Select(mockup => mockup.MockupTemplate)
            .FirstOrDefaultAsync(cancellationToken);
        if (template is null) return false;
        var mainId = BatchMockups.Common.MockupRules.MainTemplateId(template.PrintAreaConfig) ?? template.Id;
        return await mockups.Query()
            .Where(mockup => mockup.MockupTemplateId == mainId && mockup.MockupTemplate != null)
            .Select(mockup => mockup.MockupTemplate!.MockupTemplatePrintifyLink != null && mockup.MockupTemplate.MockupTemplatePrintifyLink.Embroidered)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Printify's print area for a side of an APCS template, or null for a side Printify has no area for.</summary>
    internal static string? PrintifyPositionOf(string view) => view switch
    {
        BatchMockups.Common.MockupRules.ViewBack => "back",
        BatchMockups.Common.MockupRules.ViewLeft => "left_sleeve",
        BatchMockups.Common.MockupRules.ViewRight => "right_sleeve",
        _ => null,
    };

    private static string SideLabel(string view) => view switch
    {
        BatchMockups.Common.MockupRules.ViewLeft => "left sleeve",
        BatchMockups.Common.MockupRules.ViewRight => "right sleeve",
        _ => view,
    };

    /// <summary>
    /// The front mock-up of the garment the given mock-up shows (itself, or its front when it shows another side), and
    /// with <paramref name="withSides"/> the first approved mock-up of each other side of that template, preferring the
    /// front's garment color.
    /// </summary>
    private async Task<MockupSides> MockupSidesAsync(Guid productId, Guid shownId, bool withSides, CancellationToken cancellationToken)
    {
        var approved = await current.SellableAsync(await mockups.Query()
            .Include(mockup => mockup.MockupTemplate)
            .Where(mockup => mockup.ProductId == productId && mockup.DeletedAt == null && mockup.ApprovalStatus == "approved"
                && mockup.ApprovedRevision == mockup.MetadataRevision && mockup.MockupTemplate != null)
            .OrderBy(mockup => mockup.CreatedAt)
            .ToListAsync(cancellationToken), cancellationToken);
        var shown = approved.FirstOrDefault(mockup => mockup.Id == shownId);
        if (shown is null)
            return new MockupSides(shownId, []);
        var mainId = BatchMockups.Common.MockupRules.MainTemplateId(shown.MockupTemplate!.PrintAreaConfig) ?? shown.MockupTemplate.Id;
        if (WrapPlaces.Of(shown.MockupTemplate.PrintAreaConfig) is not null)
            return PlacesShown(approved, shown, mainId, withSides);
        var front = shown.MockupTemplateId == mainId ? shown : approved.FirstOrDefault(mockup => mockup.MockupTemplateId == mainId);
        if (front is null)
            return OtherSidesOnly(approved, shown, mainId, withSides);
        if (!withSides)
            return new MockupSides(front.Id, []);

        var others = new List<(string, Guid)>();
        var views = BatchMockups.Common.MockupRules.ViewTemplateIds(front.MockupTemplate!.PrintAreaConfig);
        foreach (var view in BatchMockups.Common.MockupRules.OtherViews.Where(views.ContainsKey))
        {
            var sideTemplateId = views[view];
            var onSide = approved.Where(mockup => mockup.MockupTemplateId == sideTemplateId).ToArray();
            var side = onSide.FirstOrDefault(mockup => string.Equals(mockup.GarmentColor, front.GarmentColor, StringComparison.OrdinalIgnoreCase))
                ?? onSide.FirstOrDefault();
            if (side is not null)
                others.Add((view, side.Id));
        }
        return new MockupSides(front.Id, others);
    }

    /// <summary>How far a created product got, kept as the log row's <c>api_response</c>.</summary>
    internal sealed record LogState(string Stage, string? EtsyListingId, DateTime? PublishRequestedAt, int MediaAttached, bool MediaAttempted)
    {
        public static LogState Read(string? json) => Deserialize<LogState>(json) ?? new LogState(PrintifyStages.Created, null, null, 0, false);

        public string Write() => JsonSerializer.Serialize(this, Json);
    }
}

public static class PrintifyStatuses
{
    public const string NotConnected = "not_connected";
    public const string Connected = "connected";
    /// <summary>The key on API Keys is disabled, expired, failed its last check, or Printify refuses it.</summary>
    public const string KeyInvalid = "key_invalid";
    /// <summary>The key works but the Printify account has no store.</summary>
    public const string NoStore = "no_store";
    /// <summary>Printify could not be reached; the key itself may be fine.</summary>
    public const string Unavailable = "unavailable";
}

public static class PrintifyStages
{
    /// <summary>On Printify only.</summary>
    public const string Created = "created";
    /// <summary>Printify was asked to publish to Etsy and has not finished.</summary>
    public const string Publishing = "publishing";
    /// <summary>The Etsy listing exists.</summary>
    public const string Published = "published";
}
