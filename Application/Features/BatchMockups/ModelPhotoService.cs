using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Abstractions.Storage;
using APCS.Application.Common.Validation;
using APCS.Application.Features.BatchMockups.Common;
using APCS.Application.Features.BatchMockups.Dtos.Request;
using APCS.Application.Features.BatchMockups.Dtos.Response;
using APCS.Common.Models;
using APCS.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace APCS.Application.Features.BatchMockups;

/// <summary>
/// Model photos: photos of a person wearing a plain, light garment, which an existing mock-up dresses. They are
/// mock-up templates of the 'model' kind. With <see cref="ModelPhotoSettings.PrintWithoutAi"/> on, compositing works as
/// for any template, on the garment the seller selected; off, a photo is only stored, for dressing with AI.
/// </summary>
public interface IModelPhotoService
{
    /// <summary>What the app offers for model photos.</summary>
    ModelPhotoOptionsDto GetOptions();

    /// <summary>
    /// The model photos a seller can use for a product type: the shared library and their own, narrowed to who is in
    /// them when <paramref name="filter"/> says.
    /// </summary>
    Task<Result<IReadOnlyList<MockupTemplateResponseDto>>> ListAsync(string? productType, ModelPhotoFilter? filter = null, CancellationToken cancellationToken = default);

    /// <summary>The shared library of model photos, as an admin manages it.</summary>
    Task<Result<IReadOnlyList<MockupTemplateResponseDto>>> ListSystemAsync(ModelPhotoFilter? filter = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// The person found in a photo that is not saved yet, for selecting the garment on it: the mask's alpha is
    /// the person.
    /// </summary>
    Task<Result<GarmentMaskPreviewResponseDto>> PreviewAsync(UploadFileDto? photo, CancellationToken cancellationToken = default);

    /// <summary>Saves a model photo; <paramref name="system"/> puts it in the shared library instead of the seller's own.</summary>
    Task<Result<MockupTemplateResponseDto>> CreateAsync(SaveModelPhotoRequestDto request, bool system, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves a model photo made with AI straight from the provider's link, which storage fetches itself. Only while
    /// photos are stored without print maps, which would need the file here. A link storage could not read is reported
    /// as <see cref="MockupErrors.PhotoLinkNotStoredCode"/>.
    /// </summary>
    Task<Result<MockupTemplateResponseDto>> CreateFromLinkAsync(ModelPhotoLinkDto photo, bool system, CancellationToken cancellationToken = default);

    /// <summary>Changes a model photo of the seller's own, or of the shared library when <paramref name="system"/>.</summary>
    Task<Result<MockupTemplateResponseDto>> UpdateAsync(Guid id, SaveModelPhotoRequestDto request, bool system, CancellationToken cancellationToken = default);

    /// <summary>Takes a model photo out of use. Mock-ups already made on it keep working.</summary>
    Task<Result> DeleteAsync(Guid id, bool system, CancellationToken cancellationToken = default);
}

public sealed class ModelPhotoService(
    ICurrentUser currentUser,
    IRepository<MockupTemplate> templates,
    IPublicImageService images,
    IMockupCompositor compositor,
    IMockupMapService mapService,
    IValidator<SaveModelPhotoRequestDto> validator,
    TimeProvider timeProvider,
    ILogger<ModelPhotoService> logger,
    IOptions<ModelPhotoSettings> settings) : IModelPhotoService
{
    private bool PrintWithoutAi => settings.Value.PrintWithoutAi;

    public ModelPhotoOptionsDto GetOptions() => new(PrintWithoutAi);

    public async Task<Result<IReadOnlyList<MockupTemplateResponseDto>>> ListAsync(string? productType, ModelPhotoFilter? filter = null, CancellationToken cancellationToken = default)
    {
        if (currentUser.TryGetUserId() is not Guid userId)
            return Result.Failure<IReadOnlyList<MockupTemplateResponseDto>>(MockupErrors.Unauthenticated("view"));

        // A t-shirt and a hoodie share their model photos (apparel): either can dress the other.
        var types = string.IsNullOrWhiteSpace(productType) ? null : MockupRules.ModelTypesFor(productType).ToList();
        var items = await Matching(templates.Query(), filter)
            .Where(template => template.IsActive == true && template.Kind == MockupRules.ModelKind
                && (template.UserId == null || template.UserId == userId)
                && (types == null || types.Contains(template.ProductType.ToLower())))
            // A newly made photo should be the first practical choice in workflow pickers. Legacy rows
            // without a creation time follow the dated photos and retain a stable alphabetical order.
            .OrderByDescending(template => template.CreatedAt.HasValue)
            .ThenByDescending(template => template.CreatedAt)
            .ThenBy(template => template.Name)
            .ToListAsync(cancellationToken);

        return Result.Success<IReadOnlyList<MockupTemplateResponseDto>>(items.Select(template => Map(template, userId)).ToList());
    }

    public async Task<Result<IReadOnlyList<MockupTemplateResponseDto>>> ListSystemAsync(ModelPhotoFilter? filter = null, CancellationToken cancellationToken = default)
    {
        if (currentUser.TryGetUserId() is not Guid userId)
            return Result.Failure<IReadOnlyList<MockupTemplateResponseDto>>(MockupErrors.Unauthenticated("view"));

        var items = await Matching(templates.Query(), filter)
            .Where(template => template.IsActive == true && template.Kind == MockupRules.ModelKind && template.UserId == null)
            .OrderByDescending(template => template.CreatedAt.HasValue)
            .ThenByDescending(template => template.CreatedAt)
            .ThenBy(template => template.ProductType)
            .ThenBy(template => template.Name)
            .ToListAsync(cancellationToken);

        return Result.Success<IReadOnlyList<MockupTemplateResponseDto>>(items.Select(template => Map(template, userId)).ToList());
    }

    public async Task<Result<GarmentMaskPreviewResponseDto>> PreviewAsync(UploadFileDto? photo, CancellationToken cancellationToken = default)
    {
        if (currentUser.TryGetUserId() is not Guid)
            return Result.Failure<GarmentMaskPreviewResponseDto>(MockupErrors.Unauthenticated("preview"));
        if (!PrintWithoutAi)
            return Result.Failure<GarmentMaskPreviewResponseDto>(MockupErrors.PrintWithoutAiOff());
        if (!MockupImageValidators.IsSupportedImage(photo) || !MockupImageValidators.IsWithinSizeLimit(photo))
            return Result.Failure<GarmentMaskPreviewResponseDto>(MockupErrors.InvalidPreviewPhoto());
        if (!mapService.IsAvailable)
            return Result.Failure<GarmentMaskPreviewResponseDto>(MockupErrors.ProcessingUnavailable());

        var bytes = await ReadAllAsync(photo!.Content, cancellationToken);
        PreparedBasePhoto? person = null;
        if (MockupImageValidators.IsDirectlyReadable(bytes))
        {
            try
            {
                person = await mapService.PreviewModelPhotoAsync(bytes, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Could not find the person on a model photo.");
            }
        }

        // Without the person the garment can still be selected; it is just not kept from running onto the background.
        if (person is null)
            return Result.Success(new GarmentMaskPreviewResponseDto(false, "the person could not be found on this photo.", null));

        var found = MockupRules.IsSeparated(person.Stats);
        return Result.Success(new GarmentMaskPreviewResponseDto(
            found, found ? null : "the person could not be told apart from the background.",
            $"data:image/png;base64,{Convert.ToBase64String(person.MaskPng)}",
            person.WornGarmentPng is { } garment ? $"data:image/png;base64,{Convert.ToBase64String(garment)}" : null,
            person.GarmentCount));
    }

    public async Task<Result<MockupTemplateResponseDto>> CreateAsync(SaveModelPhotoRequestDto request, bool system, CancellationToken cancellationToken = default)
    {
        if (currentUser.TryGetUserId() is not Guid userId)
            return Result.Failure<MockupTemplateResponseDto>(MockupErrors.Unauthenticated("create"));

        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
            return Result.Failure<MockupTemplateResponseDto>(validation.ToValidationError());
        if (request.Photo is null)
            return Result.Failure<MockupTemplateResponseDto>(MockupErrors.ModelPhotoRequired());
        if (PrintWithoutAi && request.GarmentSelection is null && !request.FindGarment)
            return Result.Failure<MockupTemplateResponseDto>(MockupErrors.GarmentSelectionRequired());
        if (!await TakeNameAsync(request.Name, null, cancellationToken))
            return Result.Failure<MockupTemplateResponseDto>(MockupErrors.DuplicateName());
        if (PrintWithoutAi && !mapService.IsAvailable)
            return Result.Failure<MockupTemplateResponseDto>(MockupErrors.ProcessingUnavailable());

        var templateId = Guid.NewGuid();
        var storageKey = MockupRules.BaseImageKey(templateId);
        var photo = await ReadAllAsync(request.Photo.Content, cancellationToken);
        var selection = PrintWithoutAi ? await SelectionOfAsync(request, cancellationToken) : null;
        var position = PrintArea(request);

        // Checked before anything is stored, so a refused photo leaves nothing behind.
        var readable = MockupImageValidators.IsDirectlyReadable(photo);
        PreparedBasePhoto? prepared = null;
        if (PrintWithoutAi && readable)
        {
            var analyzed = await PrepareAsync(photo, selection, SearchOf(request), cancellationToken);
            if (analyzed.IsFailure)
                return Result.Failure<MockupTemplateResponseDto>(analyzed.Error);
            prepared = analyzed.Value;
            if (prepared is { WidthPx: > 0, HeightPx: > 0 } && !FitsWithin(position, prepared.WidthPx, prepared.HeightPx))
                return Result.Failure<MockupTemplateResponseDto>(MockupErrors.InvalidPrintArea());
        }

        // Print maps already worked out go up alongside the photo rather than after it.
        var mapsVersion = timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        var mapsKey = MockupRules.HelperKeyPrefix(templateId, mapsVersion);
        var maps = prepared is null ? null : UploadHelpersAsync(templateId, mapsKey, prepared, cancellationToken);
        async Task CleanUpAsync()
        {
            await TryDeleteImageAsync(storageKey, cancellationToken);
            if (maps is not null)
                await TryDeleteHelpersAsync(mapsKey, cancellationToken);
        }
        async Task<Result<MockupTemplateResponseDto>> RefuseAsync(Error error)
        {
            await CleanUpAsync();
            return Result.Failure<MockupTemplateResponseDto>(error);
        }

        var photoUpload = UploadPhotoAsync(request.Photo, photo, storageKey, cancellationToken);
        PublicImageUploadResult uploaded;
        try
        {
            if (maps is not null)
                await Task.WhenAll(photoUpload, maps);
            uploaded = await photoUpload;
        }
        catch
        {
            if (maps is not null)
                await TryDeleteHelpersAsync(mapsKey, cancellationToken);
            throw;
        }

        if (PrintWithoutAi && !FitsWithin(position, uploaded.WidthPx, uploaded.HeightPx))
            return await RefuseAsync(MockupErrors.InvalidPrintArea());

        // A format the analysis can't read is analyzed from the JPEG the CDN makes of it.
        if (PrintWithoutAi && prepared is null)
        {
            var analyzed = await PrepareStoredAsync(uploaded.Url, selection, SearchOf(request), cancellationToken);
            if (analyzed.IsFailure)
                return await RefuseAsync(analyzed.Error);
            prepared = analyzed.Value;
            maps = UploadHelpersAsync(templateId, mapsKey, prepared, cancellationToken);
        }
        if (maps is not null && await maps is { } storeError)
            return await RefuseAsync(storeError);

        var template = NewPhoto(templateId, system ? null : userId, request.Name, request.ProductType, uploaded,
            PrintWithoutAi ? PrintAreaConfig(request, position) : ChestPrintArea(uploaded.WidthPx, uploaded.HeightPx), request.Attributes);
        if (PrintWithoutAi)
            UseHelpers(template, mapsVersion);

        try
        {
            await templates.AddAsync(template, saveChange: true, cancellationToken);
        }
        catch (DbUpdateException)
        {
            await CleanUpAsync();
            if (await IsNameTakenAsync(request.Name, null, cancellationToken))
                return Result.Failure<MockupTemplateResponseDto>(MockupErrors.DuplicateName());
            throw;
        }
        catch
        {
            await CleanUpAsync();
            throw;
        }

        return Result.Success(Map(template, userId));
    }

    public async Task<Result<MockupTemplateResponseDto>> CreateFromLinkAsync(ModelPhotoLinkDto photo, bool system, CancellationToken cancellationToken = default)
    {
        if (currentUser.TryGetUserId() is not Guid userId)
            return Result.Failure<MockupTemplateResponseDto>(MockupErrors.Unauthenticated("create"));
        if (PrintWithoutAi)
            return Result.Failure<MockupTemplateResponseDto>(MockupErrors.PhotoLinkNotStored());
        if (!await TakeNameAsync(photo.Name, null, cancellationToken))
            return Result.Failure<MockupTemplateResponseDto>(MockupErrors.DuplicateName());

        var templateId = Guid.NewGuid();
        var storageKey = MockupRules.BaseImageKey(templateId);
        PublicImageUploadResult uploaded;
        try
        {
            uploaded = await images.UploadJpegFromUrlAsync(photo.ImageUrl, storageKey, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not store model photo {TemplateId} from its link.", templateId);
            return Result.Failure<MockupTemplateResponseDto>(MockupErrors.PhotoLinkNotStored());
        }

        var template = NewPhoto(templateId, system ? null : userId, photo.Name, photo.ProductType, uploaded,
            ChestPrintArea(uploaded.WidthPx, uploaded.HeightPx), photo.Attributes);
        try
        {
            await templates.AddAsync(template, saveChange: true, cancellationToken);
        }
        catch (DbUpdateException)
        {
            await TryDeleteImageAsync(storageKey, cancellationToken);
            if (await IsNameTakenAsync(photo.Name, null, cancellationToken))
                return Result.Failure<MockupTemplateResponseDto>(MockupErrors.DuplicateName());
            throw;
        }
        catch
        {
            await TryDeleteImageAsync(storageKey, cancellationToken);
            throw;
        }

        return Result.Success(Map(template, userId));
    }

    // A photo saved without saying who is in it is taken as one person.
    private MockupTemplate NewPhoto(Guid id, Guid? ownerId, string name, string productType, PublicImageUploadResult uploaded,
        string printAreaConfig, ModelAttributesDto? attributes)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var template = new MockupTemplate
        {
            Id = id,
            UserId = ownerId,
            Name = name.Trim(),
            ProductType = productType,
            BaseImageUrl = uploaded.Url,
            PrintAreaConfig = printAreaConfig,
            OutputWidthPx = uploaded.WidthPx,
            OutputHeightPx = uploaded.HeightPx,
            IsSystemTemplate = ownerId is null,
            IsActive = true,
            UsageCount = 0,
            Kind = MockupRules.ModelKind,
            CreatedAt = now,
            UpdatedAt = now
        };
        ModelPeople.Apply(template, attributes ?? new ModelAttributesDto(ModelPeople.Single));
        return template;
    }

    public async Task<Result<MockupTemplateResponseDto>> UpdateAsync(Guid id, SaveModelPhotoRequestDto request, bool system, CancellationToken cancellationToken = default)
    {
        if (currentUser.TryGetUserId() is not Guid userId)
            return Result.Failure<MockupTemplateResponseDto>(MockupErrors.Unauthenticated("update"));

        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
            return Result.Failure<MockupTemplateResponseDto>(validation.ToValidationError());

        var template = await templates.GetByIdAsync(id, cancellationToken);
        if (template is null || template.IsActive != true || !MockupRules.IsModelPhoto(template))
            return Result.Failure<MockupTemplateResponseDto>(MockupErrors.ModelPhotoNotFound());
        if (!CanChange(template, system, userId))
            return Result.Failure<MockupTemplateResponseDto>(MockupErrors.ModelPhotoNotOwner());
        // The garment selected before was drawn on the old photo.
        var newGarment = PrintWithoutAi && (request.GarmentSelection is not null || request.FindGarment);
        if (PrintWithoutAi && request.Photo is not null && !newGarment)
            return Result.Failure<MockupTemplateResponseDto>(MockupErrors.GarmentSelectionRequired());
        if (!await TakeNameAsync(request.Name, id, cancellationToken))
            return Result.Failure<MockupTemplateResponseDto>(MockupErrors.DuplicateName());
        if (newGarment && !mapService.IsAvailable)
            return Result.Failure<MockupTemplateResponseDto>(MockupErrors.ProcessingUnavailable());

        var position = PrintArea(request);
        var outputWidth = template.OutputWidthPx;
        var outputHeight = template.OutputHeightPx;
        // Set once a new photo is stored. A refused update removes it again; the photo in use is never touched.
        string? replacementKey = null;
        async Task<Result<MockupTemplateResponseDto>> RefuseAsync(Error error)
        {
            if (replacementKey is not null)
                await TryDeleteImageAsync(replacementKey, cancellationToken);
            return Result.Failure<MockupTemplateResponseDto>(error);
        }

        PreparedBasePhoto? prepared = null;
        if (newGarment)
        {
            var selection = await SelectionOfAsync(request, cancellationToken);
            if (request.Photo is not null)
            {
                var photo = await ReadAllAsync(request.Photo.Content, cancellationToken);
                var readable = MockupImageValidators.IsDirectlyReadable(photo);
                if (readable)
                {
                    var analyzed = await PrepareAsync(photo, selection, SearchOf(request), cancellationToken);
                    if (analyzed.IsFailure)
                        return Result.Failure<MockupTemplateResponseDto>(analyzed.Error);
                    prepared = analyzed.Value;
                    if (prepared is { WidthPx: > 0, HeightPx: > 0 } && !FitsWithin(position, prepared.WidthPx, prepared.HeightPx))
                        return Result.Failure<MockupTemplateResponseDto>(MockupErrors.InvalidPrintArea());
                }

                replacementKey = MockupRules.ReplacementImageKey(template.Id, timeProvider.GetUtcNow().ToUnixTimeMilliseconds());
                var uploaded = await UploadPhotoAsync(request.Photo, photo, replacementKey, cancellationToken);
                template.BaseImageUrl = uploaded.Url;
                outputWidth = uploaded.WidthPx;
                outputHeight = uploaded.HeightPx;
                if (!readable)
                {
                    var analyzed = await PrepareStoredAsync(uploaded.Url, selection, SearchOf(request), cancellationToken);
                    if (analyzed.IsFailure)
                        return await RefuseAsync(analyzed.Error);
                    prepared = analyzed.Value;
                }
            }
            else
            {
                var analyzed = await PrepareStoredAsync(template.BaseImageUrl, selection, SearchOf(request), cancellationToken);
                if (analyzed.IsFailure)
                    return Result.Failure<MockupTemplateResponseDto>(analyzed.Error);
                prepared = analyzed.Value;
            }
        }
        else if (!PrintWithoutAi && request.Photo is not null)
        {
            // Only the photo changes. Print maps made from the old one stop counting, as they name the photo they came from.
            var photo = await ReadAllAsync(request.Photo.Content, cancellationToken);
            replacementKey = MockupRules.ReplacementImageKey(template.Id, timeProvider.GetUtcNow().ToUnixTimeMilliseconds());
            var uploaded = await UploadPhotoAsync(request.Photo, photo, replacementKey, cancellationToken);
            template.BaseImageUrl = uploaded.Url;
            outputWidth = uploaded.WidthPx;
            outputHeight = uploaded.HeightPx;
        }

        if (PrintWithoutAi && !FitsWithin(position, outputWidth, outputHeight))
            return await RefuseAsync(MockupErrors.InvalidPrintArea());

        if (prepared is not null && await StoreHelpersAsync(template, prepared, cancellationToken) is { } storeError)
            return await RefuseAsync(storeError);

        template.Name = request.Name.Trim();
        template.ProductType = request.ProductType;
        if (PrintWithoutAi)
            template.PrintAreaConfig = PrintAreaConfig(request, position);
        else if (request.Photo is not null)
            template.PrintAreaConfig = ChestPrintArea(outputWidth, outputHeight);
        if (request.Attributes is not null)
            ModelPeople.Apply(template, request.Attributes);
        template.OutputWidthPx = outputWidth;
        template.OutputHeightPx = outputHeight;
        template.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;

        try
        {
            await templates.UpdateAsync(template, saveChange: true, cancellationToken);
        }
        catch (DbUpdateException)
        {
            if (await IsNameTakenAsync(request.Name, id, cancellationToken))
                return await RefuseAsync(MockupErrors.DuplicateName());
            throw;
        }

        return Result.Success(Map(template, userId));
    }

    public async Task<Result> DeleteAsync(Guid id, bool system, CancellationToken cancellationToken = default)
    {
        if (currentUser.TryGetUserId() is not Guid userId)
            return Result.Failure(MockupErrors.Unauthenticated("delete"));

        var template = await templates.GetByIdAsync(id, cancellationToken);
        if (template is null || template.IsActive != true || !MockupRules.IsModelPhoto(template))
            return Result.Failure(MockupErrors.ModelPhotoNotFound());
        if (!CanChange(template, system, userId))
            return Result.Failure(MockupErrors.ModelPhotoNotOwner());

        // Mock-ups made on it reference the row, so it is only taken out of use, as other templates are.
        template.IsActive = false;
        template.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
        await templates.UpdateAsync(template, saveChange: true, cancellationToken);
        return Result.Success();
    }

    // The photos that match a filter's attributes; a part left empty matches any.
    private static IQueryable<MockupTemplate> Matching(IQueryable<MockupTemplate> query, ModelPhotoFilter? filter)
    {
        var clean = ModelPeople.Clean(filter ?? ModelPhotoFilter.Any);
        if (clean.People is { } people) query = query.Where(template => template.People == people);
        if (clean.AgeGroup is { } age) query = query.Where(template => template.AgeGroup == age);
        if (clean.Gender is { } gender) query = query.Where(template => template.Gender == gender);
        if (clean.GroupType is { } group) query = query.Where(template => template.GroupType == group);
        return query;
    }

    // An admin changes the shared library; a seller only their own photos.
    // Corners count only when designs go in the print area; automatic placement measures the garments instead.
    private static IReadOnlyList<MockupPoint>? QuadOf(SaveModelPhotoRequestDto request) =>
        request.AutoPlacement ? null : request.PrintQuad is { Count: 4 } quad ? quad : null;

    // A print area marked by its corners is checked against the photo as the box around them.
    private static MockupPosition PrintArea(SaveModelPhotoRequestDto request) =>
        QuadOf(request) is { } quad ? MockupRules.QuadBounds(quad) : new MockupPosition(request.X, request.Y, request.Width, request.Height);

    private static string PrintAreaConfig(SaveModelPhotoRequestDto request, MockupPosition position) =>
        QuadOf(request) is { } quad ? MockupRules.SerializePrintQuad(quad) : MockupRules.SerializePrintArea(position, request.AutoPlacement);

    // What a photo saved without print maps keeps as its print area, for when they are made: nothing reads it until then.
    private static string ChestPrintArea(int width, int height) =>
        MockupRules.SerializePrintArea(ModelPhotoGenerationService.ChestArea(width, height), automatic: true);

    // A tote bag is found as the bag the person carries; any other product as the top they wear.
    private static GarmentSearch SearchOf(SaveModelPhotoRequestDto request) =>
        new(MockupRules.WornGarmentOf(request.ProductType), request.PlainBackdrop);

    private static bool CanChange(MockupTemplate template, bool system, Guid userId) =>
        system ? template.UserId is null : template.UserId == userId;

    // The garment the seller selected, or null to find it automatically.
    private static async Task<byte[]?> SelectionOfAsync(SaveModelPhotoRequestDto request, CancellationToken cancellationToken) =>
        request.FindGarment || request.GarmentSelection is null ? null : await ReadAllAsync(request.GarmentSelection.Content, cancellationToken);

    private async Task<Result<PreparedBasePhoto>> PrepareAsync(byte[] photo, byte[]? selection, GarmentSearch search,
        CancellationToken cancellationToken)
    {
        PreparedBasePhoto? prepared;
        try
        {
            prepared = await mapService.PrepareModelPhotoAsync(photo, selection, search, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not analyze a model photo.");
            return Result.Failure<PreparedBasePhoto>(MockupErrors.ModelPhotoUnusable("the photo or the garment selection could not be read."));
        }

        if (prepared is null)
            return Result.Failure<PreparedBasePhoto>(MockupErrors.GarmentNotFound());

        return MockupRules.ModelPhotoProblem(prepared.Stats) is { } problem
            ? Result.Failure<PreparedBasePhoto>(MockupErrors.ModelPhotoUnusable(problem))
            : Result.Success(prepared);
    }

    private async Task<Result<PreparedBasePhoto>> PrepareStoredAsync(string baseImageUrl, byte[]? selection, GarmentSearch search,
        CancellationToken cancellationToken)
    {
        byte[] jpeg;
        try
        {
            jpeg = await mapService.DownloadAsync(baseImageUrl, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not download model photo {Url}.", baseImageUrl);
            return Result.Failure<PreparedBasePhoto>(MockupErrors.ModelPhotoUnusable("the photo could not be read. Try again."));
        }

        return await PrepareAsync(jpeg, selection, search, cancellationToken);
    }

    private async Task<Error?> StoreHelpersAsync(MockupTemplate template, PreparedBasePhoto prepared, CancellationToken cancellationToken)
    {
        var version = timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        if (await UploadHelpersAsync(template.Id, MockupRules.HelperKeyPrefix(template.Id, version), prepared, cancellationToken) is { } error)
            return error;
        UseHelpers(template, version);
        return null;
    }

    private async Task<Error?> UploadHelpersAsync(Guid templateId, string keyPrefix, PreparedBasePhoto prepared, CancellationToken cancellationToken)
    {
        try
        {
            await mapService.StoreHelpersAsync(keyPrefix, prepared, cancellationToken);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not store the print maps of model photo {TemplateId}.", templateId);
            return MockupErrors.ModelPhotoUnusable("its print maps could not be stored. Try again.");
        }
    }

    // The garment is always recolored: the photo's garment passed the light-garment check, so its own color is white.
    private static void UseHelpers(MockupTemplate template, long version)
    {
        template.PrintMapsSourceUrl = template.BaseImageUrl;
        template.PrintMapsVersion = version;
        template.AllowRecolor = true;
        template.GarmentIsLight = true;
        template.GarmentColor = null;
        template.BackgroundRemoved = false;
    }

    // Best effort, as for the photo: a model photo's print maps are its displacement map and garment mask.
    private async Task TryDeleteHelpersAsync(string keyPrefix, CancellationToken cancellationToken)
    {
        await TryDeleteImageAsync(MockupRules.DisplacementMapKey(keyPrefix), cancellationToken);
        await TryDeleteImageAsync(MockupRules.GarmentMaskKey(keyPrefix), cancellationToken);
    }

    private MockupTemplateResponseDto Map(MockupTemplate template, Guid userId)
    {
        var mapsReady = MockupRules.HasCurrentMaps(template);
        return new(template.Id, template.Name, template.ProductType, template.BaseImageUrl, template.PreviewImageUrl,
            template.PrintAreaConfig, template.OutputWidthPx, template.OutputHeightPx, template.UsageCount ?? 0,
            template.IsSystemTemplate == true, template.UserId == userId, mapsReady, mapsReady && template.AllowRecolor,
            mapsReady ? compositor.BuildAssetUrl(template.BaseImageUrl, MockupRules.GarmentMaskKey(template)) : null,
            null, AllowBackground: false, Kind: MockupRules.ModelKind, Attributes: ModelPeople.Of(template), AiGenerated: template.AiGenerated);
    }

    private Task<bool> TakeNameAsync(string name, Guid? excludeId, CancellationToken cancellationToken) =>
        TemplateNames.TakeAsync(templates, name, excludeId, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);

    private async Task<bool> IsNameTakenAsync(string name, Guid? excludeId, CancellationToken cancellationToken)
    {
        var candidate = name.Trim().ToLowerInvariant();
        return await templates.Query()
            .AnyAsync(template => template.Name.ToLower() == candidate && template.Id != excludeId, cancellationToken);
    }

    private static bool FitsWithin(MockupPosition position, int outputWidth, int outputHeight) =>
        position.X >= 0 && position.Y >= 0 && position.Width > 0 && position.Height > 0
        && position.X + position.Width <= outputWidth && position.Y + position.Height <= outputHeight;

    private static async Task<byte[]> ReadAllAsync(Stream content, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
    }

    // The upload's stream was already read, so the photo is sent from its bytes.
    private async Task<PublicImageUploadResult> UploadPhotoAsync(UploadFileDto upload, byte[] photo, string storageKey, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(photo);
        return await images.UploadImageWithMetadataAsync(new UploadFileDto(upload.FileName, upload.ContentType, stream.Length, stream), storageKey, cancellationToken);
    }

    private async Task TryDeleteImageAsync(string storageKey, CancellationToken cancellationToken)
    {
        try
        {
            await images.DeleteImageAsync(storageKey, cancellationToken);
        }
        catch (Exception)
        {
            // Best effort: the original failure must reach the caller unchanged.
        }
    }
}
