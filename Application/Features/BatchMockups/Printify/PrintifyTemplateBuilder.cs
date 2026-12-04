using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Caching;
using APCS.Application.Abstractions.Commerce;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.BatchMockups.Common;
using APCS.Application.Features.BatchMockups.Dtos.Request;
using APCS.Application.Features.BatchMockups.Dtos.Response;
using APCS.Common.Models;
using APCS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace APCS.Application.Features.BatchMockups.Printify;

/// <summary>
/// Makes shared mock-up templates of Printify products, without AI and without uploading photos. A background job
/// prints a magenta sheet on a throwaway product (the magenta on its mock-ups is the print area) and a bare one (the
/// photo of the template, and the photos of each garment color), reads them and deletes both products. The admin
/// then picks a photo per side and the template, its sides, its Printify link and its colors are saved together.
/// </summary>
public interface IPrintifyTemplateBuilder
{
    /// <summary>Starts measuring a Printify product for a new template.</summary>
    Task<Result<PrintifyTemplateJobDto>> StartAsync(StartPrintifyTemplateJobRequestDto request, CancellationToken cancellationToken = default);

    /// <summary>Starts measuring more sides or colors of a shared template already linked to Printify.</summary>
    Task<Result<PrintifyTemplateJobDto>> StartForTemplateAsync(Guid templateId, StartPrintifyTemplateUpdateRequestDto request, CancellationToken cancellationToken = default);

    Task<Result<PrintifyTemplateJobDto>> GetAsync(Guid jobId, CancellationToken cancellationToken = default);

    /// <summary>The jobs of the last hour that no template was made from yet, the newest first: what a closed window left behind.</summary>
    Task<Result<IReadOnlyList<PrintifyTemplateJobDto>>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Forgets a job that is over, with the photos kept for it.</summary>
    Task<Result> DismissAsync(Guid jobId, CancellationToken cancellationToken = default);

    /// <summary>Runs a queued job; called by the background worker. Failures end up on the job, never thrown.</summary>
    Task RunAsync(Guid jobId, CancellationToken cancellationToken = default);

    /// <summary>Saves the template (or the new sides and colors of a linked one) from a finished job, all or nothing.</summary>
    Task<Result<MockupTemplateResponseDto>> CreateAsync(Guid jobId, CreatePrintifyTemplateRequestDto request, CancellationToken cancellationToken = default);
}

public sealed class PrintifyTemplateBuilder(
    ICurrentUser currentUser,
    IPrintifyClient printify,
    IPrintifyAdminToken adminToken,
    PrintifyAdminCatalog catalog,
    PrintifyColorMapService colorMap,
    IPrintifyMockupCalibrator calibrator,
    IPrintifyTemplateJobQueue queue,
    ICacheService cache,
    IPublicImageService images,
    IMockupMapService mapService,
    IMockupTemplateService templateService,
    IRepository<MockupTemplate> templates,
    IRepository<MockupTemplatePrintifyLink> links,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<PrintifyTemplateBuilder> logger) : IPrintifyTemplateBuilder
{
    internal const string Queued = "queued";
    internal const string Running = "running";
    internal const string Done = "done";
    internal const string Failed = "failed";

    /// <summary>The title of the throwaway products, so one left by a stopped server is easy to find and delete.</summary>
    internal const string ProbeTitle = "APCS template probe (delete me)";

    internal const int MaximumColors = 20;

    /// <summary>The color a garment is photographed in whenever the provider makes it: the other colors are measured against it.</summary>
    internal const string White = "White";

    /// <summary>Cameras tried per side: Printify shows a side from one to a few angles.</summary>
    internal const int MaximumCameras = 4;

    /// <summary>How far the measured print area's shape may be from Printify's before the admin is warned.</summary>
    internal const double AspectTolerance = 0.08;

    private static readonly TimeSpan JobLifetime = TimeSpan.FromHours(1);
    internal const int MaximumJobsListed = 10;

    // Longer than any job takes: one still at work then was stopped with its server.
    private static readonly TimeSpan StuckAfter = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan StoreLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan SheetLifetime = TimeSpan.FromDays(1);
    private static readonly IReadOnlyList<string> PreferredSizes = ["M", "L", "S", "XL"];
    private static readonly IReadOnlyList<string> DefaultSizes = ["S", "M", "L", "XL", "2XL"];

    /// <summary>The ids of the jobs in <see cref="JobKey"/>, as the cache cannot list its keys.</summary>
    internal const string JobsKey = "printify-template-jobs:v1";

    // Jobs are started by hand and run in one process, so this is enough to keep the list whole.
    private static readonly SemaphoreSlim JobsLock = new(1, 1);

    internal static string JobKey(Guid jobId) => $"printify-template-job:v1:{jobId:N}";

    /// <summary>
    /// The colors a blueprint keeps, one per hex: a blueprint's colors are told apart by their hex, which a Seller picks.
    /// Colors that look the same where the design goes (the white foam front of a two-tone trucker hat in Black/White and
    /// Red/White) keep the base color, then White, then a color of one tone, then the first; the order is kept.
    /// </summary>
    internal static List<PrintifyMeasuredColorDto> OnePerHex(IEnumerable<PrintifyMeasuredColorDto> colors, string? baseColor)
    {
        var all = colors.ToList();
        var kept = all.GroupBy(color => color.RecolorHex.Trim().ToUpperInvariant())
            .Select(group => group
                .OrderBy(color => string.Equals(color.Name, baseColor, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(color => IsWhite(color.Name) ? 0 : 1)
                .ThenBy(color => color.Name.Contains('/') ? 1 : 0)
                .First())
            .ToHashSet();
        return all.Where(kept.Contains).ToList();
    }

    /// <summary>
    /// Whether the provider prints the front, and whether it embroiders it: a cap often has both, and which one a template
    /// stands for decides where its products are made (<see cref="Shops.PrintifyService.FrontPosition"/>).
    /// </summary>
    internal static (bool Print, bool Embroider) FrontDecorations(IEnumerable<PrintifyCatalogVariant> variants)
    {
        var areas = variants.SelectMany(variant => variant.Placeholders).ToList();
        bool Does(bool embroidery) =>
            PositionIn(MockupRules.ViewFront, areas.Where(area => area.IsEmbroidery == embroidery).Select(area => area.Position)) is not null;
        return (Does(false), Does(true));
    }

    /// <summary>
    /// Whether a template stands for embroidered products: as asked, when the provider does it; else embroidered only when
    /// the provider cannot print the front. A template measured again keeps its own unless asked.
    /// </summary>
    internal static Result<bool> EmbroideredOf(PrintifyTemplateJobDto job, bool? asked, bool? kept)
    {
        if (asked is true && !job.CanEmbroider)
            return Result.Failure<bool>(Error.Validation($"{job.PrintProviderTitle} does not embroider this product. Choose printed, or another provider."));
        if (asked is false && !job.CanPrint)
            return Result.Failure<bool>(Error.Validation($"{job.PrintProviderTitle} only embroiders this product. Choose embroidered, or another provider."));
        return Result.Success(asked ?? kept ?? (job.CanEmbroider && !job.CanPrint));
    }

    /// <summary>What is said of the colors <see cref="OnePerHex"/> leaves out, one line per hex.</summary>
    internal static IEnumerable<string> SameHexWarnings(IReadOnlyList<PrintifyMeasuredColorDto> colors, string? baseColor)
    {
        var kept = OnePerHex(colors, baseColor);
        foreach (var color in kept)
        {
            var same = colors.Where(other => other != color
                && string.Equals(other.RecolorHex.Trim(), color.RecolorHex.Trim(), StringComparison.OrdinalIgnoreCase)).Select(other => other.Name).ToList();
            if (same.Count > 0)
                yield return $"{string.Join(", ", same)} look{(same.Count == 1 ? "s" : "")} the same as {color.Name} where the design is printed "
                    + $"({color.RecolorHex.Trim().ToUpperInvariant()}), so only {color.Name} is kept as a color of this blueprint.";
        }
    }

    /// <summary>The Printify print area a side of the garment is printed through.</summary>
    internal static string PositionOf(string view) => view switch
    {
        MockupRules.ViewLeft => "left_sleeve",
        MockupRules.ViewRight => "right_sleeve",
        _ => view,
    };

    /// <summary>
    /// The print area a provider prints a side through: the side's own name, else that name followed by how it is
    /// printed (Fulfill Engine names its areas front_dtf, back_dtf, left_sleeve_dtf…). Null when it does not print the side.
    /// </summary>
    internal static string? PositionIn(string view, IEnumerable<string> positions)
    {
        var plain = PositionOf(view);
        var known = positions.ToList();
        return known.FirstOrDefault(position => string.Equals(position, plain, StringComparison.OrdinalIgnoreCase))
            ?? known.FirstOrDefault(position => IsPrintedVariantOf(position, plain));
    }

    /// <summary>
    /// The print area a side is measured through: one where the provider prints, when it also embroiders the side (a cap
    /// with a DTF and an embroidered front), since an embroidered calibration sheet is turned into a few thread colors
    /// and cannot be found on the photo. The photo of the side is the same either way. Null when it does not do the side.
    /// </summary>
    internal static string? MeasuredPositionIn(string view, IEnumerable<PrintifyPlaceholder> areas)
    {
        var known = areas.ToList();
        return PositionIn(view, known.Where(area => !area.IsEmbroidery).Select(area => area.Position))
            ?? PositionIn(view, known.Select(area => area.Position));
    }

    /// <summary>Why no print area was found on the photos of a side measured through an embroidered area.</summary>
    internal const string EmbroideredOnlyProblem =
        "This provider only embroiders this side, and an embroidered calibration sheet cannot be found on Printify's photos. "
        + "Choose a provider that also prints it (DTF), such as Printify Choice for the Classic Dad Cap or the Foam Trucker Hat.";

    // Small areas named after a side (front_left_chest, back_neck), which are not the side itself.
    private static readonly HashSet<string> SmallAreas = ["neck", "chest", "pocket", "collar", "hood", "label", "tag", "yoke"];

    // The plain name, then "side" (Gildan 42000's front_side_dtf) and one word for how it is printed, each optional.
    private static bool IsPrintedVariantOf(string position, string plain)
    {
        if (position.Length <= plain.Length + 1 || !position.StartsWith(plain + "_", StringComparison.OrdinalIgnoreCase))
            return false;
        var rest = position[(plain.Length + 1)..].ToLowerInvariant().Split('_');
        if (rest[0] == "side")
            rest = rest[1..];
        return rest.Length == 0
            || rest.Length == 1 && rest[0].Length > 0 && rest[0].All(char.IsLetterOrDigit) && !SmallAreas.Contains(rest[0]);
    }

    private static readonly IReadOnlyList<string> JobViews = [MockupRules.ViewFront, .. MockupRules.OtherViews];

    public async Task<Result<PrintifyTemplateJobDto>> StartAsync(StartPrintifyTemplateJobRequestDto request, CancellationToken cancellationToken = default)
    {
        var views = Normalize(request.Views);
        if (!views.Contains(MockupRules.ViewFront))
            return Result.Failure<PrintifyTemplateJobDto>(PrintifyTemplateErrors.FrontRequired());
        return await QueueAsync(request.BlueprintId, request.PrintProviderId, null, views, request.Colors, request.BaseColor, request.Curved, cancellationToken);
    }

    public async Task<Result<PrintifyTemplateJobDto>> StartForTemplateAsync(Guid templateId, StartPrintifyTemplateUpdateRequestDto request, CancellationToken cancellationToken = default)
    {
        var views = Normalize(request.Views);
        if (views.Contains(MockupRules.ViewFront))
            return Result.Failure<PrintifyTemplateJobDto>(PrintifyTemplateErrors.FrontIsTheTemplate());
        var link = await LinkedSystemTemplateAsync(templateId, cancellationToken);
        if (link is null)
            return Result.Failure<PrintifyTemplateJobDto>(PrintifyTemplateErrors.TemplateNotLinked());
        if (link.PrintProviderId is not long providerId)
            return Result.Failure<PrintifyTemplateJobDto>(PrintifyTemplateErrors.TemplateNotLinked());
        // A round product has one photo and one color: there is nothing more of it to measure.
        if (await templates.GetByIdAsync(templateId, cancellationToken) is { } template && MockupRules.CurveOf(template.PrintAreaConfig) is not null)
            return Result.Failure<PrintifyTemplateJobDto>(PrintifyTemplateErrors.CurvedFrontOnly());
        return await QueueAsync(link.BlueprintId, providerId, templateId, views, request.Colors, request.BaseColor, false, cancellationToken);
    }

    private async Task<Result<PrintifyTemplateJobDto>> QueueAsync(long blueprintId, long providerId, Guid? templateId,
        IReadOnlyList<string> views, IReadOnlyList<string>? colors, string? baseColor, bool curved, CancellationToken cancellationToken)
    {
        if (views.FirstOrDefault(view => !JobViews.Contains(view)) is { } unknown)
            return Result.Failure<PrintifyTemplateJobDto>(PrintifyTemplateErrors.UnknownView(unknown));
        if (curved && views.Any(view => view != MockupRules.ViewFront))
            return Result.Failure<PrintifyTemplateJobDto>(PrintifyTemplateErrors.CurvedFrontOnly());
        if (adminToken.Token is not { } token)
            return Result.Failure<PrintifyTemplateJobDto>(PrintifyTemplateErrors.NoToken());
        // A round product's mock-ups are made in its photo's own color: a mug's colors are its handle and inside, which
        // recoloring the whole of it would not give.
        var wanted = curved ? [] : (colors ?? []).Select(color => color.Trim()).Where(color => color.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (views.Count == 0 && wanted.Count == 0)
            return Result.Failure<PrintifyTemplateJobDto>(PrintifyTemplateErrors.NothingToMeasure());
        if (wanted.Count > MaximumColors)
            return Result.Failure<PrintifyTemplateJobDto>(PrintifyTemplateErrors.TooManyColors(MaximumColors));

        PrintifyBlueprint? blueprint;
        PrintifyProvider? provider;
        IReadOnlyList<PrintifyCatalogVariant> variants;
        try
        {
            blueprint = (await catalog.BlueprintsAsync(token, cancellationToken)).FirstOrDefault(item => item.Id == blueprintId);
            provider = (await catalog.ProvidersAsync(token, blueprintId, cancellationToken)).FirstOrDefault(item => item.Id == providerId);
            variants = provider is null ? [] : await catalog.VariantsAsync(token, blueprintId, providerId, cancellationToken);
        }
        catch (PrintifyApiException exception)
        {
            return Result.Failure<PrintifyTemplateJobDto>(PrintifyAdminCatalog.Failure(exception));
        }
        if (blueprint is null || provider is null || variants.Count == 0)
            return Result.Failure<PrintifyTemplateJobDto>(Error.Validation("This provider does not make this product. Choose another provider."));

        var positions = variants.SelectMany(variant => variant.Placeholders).Select(area => area.Position).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (views.FirstOrDefault(view => PositionIn(view, positions) is null) is { } notPrinted)
            return Result.Failure<PrintifyTemplateJobDto>(PrintifyTemplateErrors.ViewNotPrinted(notPrinted, provider.Title));
        var made = variants.Select(variant => variant.Color).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // White when the provider makes it; a product made in no White (a canvas tote bag) is photographed in the light
        // color the admin chooses.
        var baseName = made.FirstOrDefault(IsWhite) ?? (curved && made.Count == 0 ? string.Empty : null);
        if (baseName is null)
        {
            if (string.IsNullOrWhiteSpace(baseColor))
                return Result.Failure<PrintifyTemplateJobDto>(PrintifyTemplateErrors.NoWhite());
            baseName = made.FirstOrDefault(color => color.Equals(baseColor.Trim(), StringComparison.OrdinalIgnoreCase));
            if (baseName is null)
                return Result.Failure<PrintifyTemplateJobDto>(PrintifyTemplateErrors.ColorNotMade(baseColor.Trim()));
        }
        var named = baseName.Length == 0 ? new List<string>() : [baseName];
        foreach (var color in wanted)
        {
            var match = made.FirstOrDefault(item => item.Equals(color, StringComparison.OrdinalIgnoreCase));
            if (match is null)
                return Result.Failure<PrintifyTemplateJobDto>(PrintifyTemplateErrors.ColorNotMade(color));
            if (!named.Contains(match))
                named.Add(match);
        }

        var (canPrint, canEmbroider) = FrontDecorations(variants);
        var job = new PrintifyTemplateJobDto(Guid.NewGuid(), Queued, "Waiting to start", null, blueprintId, blueprint.Title, blueprint.ImageUrl,
            providerId, provider.Title, templateId, views, named, [], [], [],
            variants.Select(variant => variant.Size).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            timeProvider.GetUtcNow(), baseName, curved, canPrint, canEmbroider);
        await cache.SetAsync(JobKey(job.JobId), job, JobLifetime, cancellationToken);
        await UpdateJobsAsync(ids => ids.Prepend(job.JobId), cancellationToken);
        queue.Enqueue(job.JobId);
        return Result.Success(job);
    }

    private static bool IsWhite(string color) => color.Equals(White, StringComparison.OrdinalIgnoreCase);

    private static List<string> Normalize(IReadOnlyList<string>? views) =>
        (views ?? []).Select(view => view.Trim().ToLowerInvariant()).Where(view => view.Length > 0).Distinct().ToList();

    public async Task<Result<PrintifyTemplateJobDto>> GetAsync(Guid jobId, CancellationToken cancellationToken = default) =>
        await cache.GetAsync<PrintifyTemplateJobDto>(JobKey(jobId), cancellationToken) is { } job
            ? Result.Success(job)
            : Result.Failure<PrintifyTemplateJobDto>(PrintifyTemplateErrors.JobNotFound());

    public async Task<Result<IReadOnlyList<PrintifyTemplateJobDto>>> ListAsync(CancellationToken cancellationToken = default)
    {
        var jobs = new List<PrintifyTemplateJobDto>();
        foreach (var id in await cache.GetAsync<Guid[]>(JobsKey, cancellationToken) ?? [])
        {
            if (await cache.GetAsync<PrintifyTemplateJobDto>(JobKey(id), cancellationToken) is { } job)
                jobs.Add(job);
        }
        return Result.Success<IReadOnlyList<PrintifyTemplateJobDto>>(jobs);
    }

    public async Task<Result> DismissAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        if (await cache.GetAsync<PrintifyTemplateJobDto>(JobKey(jobId), cancellationToken) is not { } job)
            return Result.Success();
        // A job at work goes on and would write itself back.
        if (job.Status is not (Done or Failed) && timeProvider.GetUtcNow() - job.CreatedAt < StuckAfter)
            return Result.Failure(PrintifyTemplateErrors.JobStillRunning());
        await ForgetAsync(job);
        return Result.Success();
    }

    // The job, its place in the list and the photos kept for it.
    private async Task ForgetAsync(PrintifyTemplateJobDto job)
    {
        await cache.RemoveAsync(JobKey(job.JobId), CancellationToken.None);
        await UpdateJobsAsync(ids => ids.Where(id => id != job.JobId), CancellationToken.None);
        await Task.WhenAll(job.Sides.SelectMany(side => side.Candidates.Select(item => ForgetPhotoAsync(job.JobId, side.View, item.Camera))));
    }

    private async Task ForgetPhotoAsync(Guid jobId, string view, string camera)
    {
        try
        {
            await images.DeleteImageAsync(ProbePhotoKey(jobId, view, camera), CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogInformation(exception, "A measured Printify photo of job {JobId} could not be removed.", jobId);
        }
    }

    private async Task UpdateJobsAsync(Func<IEnumerable<Guid>, IEnumerable<Guid>> change, CancellationToken cancellationToken)
    {
        await JobsLock.WaitAsync(cancellationToken);
        try
        {
            var ids = await cache.GetAsync<Guid[]>(JobsKey, cancellationToken) ?? [];
            await cache.SetAsync(JobsKey, change(ids).Take(MaximumJobsListed).ToArray(), JobLifetime, cancellationToken);
        }
        finally
        {
            JobsLock.Release();
        }
    }

    public async Task RunAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        var job = await cache.GetAsync<PrintifyTemplateJobDto>(JobKey(jobId), cancellationToken);
        if (job is null || job.Status != Queued)
            return;

        var started = timeProvider.GetTimestamp();
        JobRun? run = null;
        try
        {
            try
            {
                if (adminToken.Token is not { } token)
                    throw new JobFailure(PrintifyTemplateErrors.NoToken().Message);
                job = await StepAsync(job, "Finding the Printify store", cancellationToken);
                var shopId = await StoreAsync(token, cancellationToken);
                job = await StepAsync(job, "Uploading the calibration sheets", cancellationToken);
                var sheets = await SheetsAsync(token, refresh: false, cancellationToken);
                // Products made side by side share one renewal of the sheets.
                run = new JobRun(jobId, token, shopId, sheets, new Lazy<Task<ProbeSheets>>(() => SheetsAsync(token, refresh: true, cancellationToken)));
                var variants = await catalog.VariantsAsync(token, job.BlueprintId, job.PrintProviderId, cancellationToken);
                job = job.Curved
                    ? await MeasureCurvedAsync(job, run, variants, cancellationToken)
                    : await MeasureFlatAsync(job, run, variants, cancellationToken);
            }
            catch (JobFailure failure)
            {
                job = (atWork ?? job) with { Status = Failed, Step = null, Error = failure.Message };
            }
            catch (PrintifyApiException exception)
            {
                job = (atWork ?? job) with { Status = Failed, Step = null, Error = PrintifyAdminCatalog.Failure(exception).Message };
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                job = atWork ?? job;
                logger.LogError(exception, "Printify template job {JobId} failed at \"{Step}\".", jobId, job.Step);
                job = job with { Status = Failed, Step = null, Error = FailureMessage(job.Step, exception) };
            }
            // The admin goes on from here, without waiting for the products to be deleted.
            await cache.SetAsync(JobKey(jobId), job, JobLifetime, CancellationToken.None);
            logger.LogInformation("Printify template job {JobId} is {Status} after {Seconds:0.0} s.", jobId, job.Status, SecondsSince(started));
        }
        finally
        {
            // Never left in the store, whatever happened above.
            if (run is not null)
                await Task.WhenAll(run.Probes.Select(productId => DeleteProbeAsync(run, productId)));
        }
        if (run is not null)
            await run.Ahead;
    }

    // The photos a template is likely made of are prepared for saving while the job goes on and while the admin looks at
    // them, one after another: the model that finds the product takes seconds of every core per photo.
    private void PrepareAhead(JobRun run, IEnumerable<string> sources, bool round, CancellationToken cancellationToken)
    {
        if (!mapService.IsAvailable)
            return;
        foreach (var src in sources.Where(run.AheadOf.Add))
            run.Ahead = PrepareNextAsync(run.Ahead, run, src, round, cancellationToken);
    }

    // Never fails: a photo that could not be prepared now is prepared when it is saved.
    private async Task PrepareNextAsync(Task previous, JobRun run, string src, bool round, CancellationToken cancellationToken)
    {
        await previous;
        try
        {
            // Saved, dismissed or failed meanwhile.
            if (await cache.GetAsync<PrintifyTemplateJobDto>(JobKey(run.JobId), cancellationToken) is not { Status: not Failed })
                return;
            var started = timeProvider.GetTimestamp();
            await mapService.PrepareAheadAsync(await PhotoAsync(run, src, cancellationToken), round, cancellationToken);
            logger.LogInformation("Printify template job {JobId}: prepared a photo ahead of saving in {Seconds:0.0} s.", run.JobId, SecondsSince(started));
        }
        catch (Exception exception)
        {
            logger.LogInformation(exception, "A photo of Printify template job {JobId} could not be prepared ahead of saving.", run.JobId);
        }
    }

    /// <summary>The cameras the dialog has chosen when it opens: the first of each place, the template's own place first.</summary>
    internal static IEnumerable<string> SuggestedCameras(IEnumerable<(string Camera, string Place)> candidates) =>
        candidates.GroupBy(item => item.Place).OrderBy(group => group.Key == WrapPlaces.Center ? 0 : 1).Select(group => group.First().Camera);

    private async Task<PrintifyTemplateJobDto> MeasureFlatAsync(PrintifyTemplateJobDto job, JobRun run,
        IReadOnlyList<PrintifyCatalogVariant> variants, CancellationToken cancellationToken)
    {
        var chosen = job.Colors.Select(color => PickVariant(variants, color)).OfType<PrintifyCatalogVariant>().ToList();
        var bareVariant = chosen.FirstOrDefault(variant => string.Equals(variant.Color, job.BaseColor, StringComparison.OrdinalIgnoreCase))
            ?? throw new JobFailure(PrintifyTemplateErrors.ColorNotMade(job.BaseColor).Message);
        var printed = variants.SelectMany(variant => variant.Placeholders).ToList();
        string PositionOfView(string view) => MeasuredPositionIn(view, printed) ?? PositionOf(view);
        bool Embroidered(string position) => printed.Any(area => area.IsEmbroidery && string.Equals(area.Position, position, StringComparison.OrdinalIgnoreCase));
        var positions = job.Views.Select(PositionOfView).ToList();

        job = await StepAsync(job, positions.Count > 0 ? "Printing the calibration sheet on a temporary product" : "Printing a bare garment on a temporary product", cancellationToken);
        var printing = positions.Count > 0
            ? ProbeImagesAsync(run, job, [bareVariant.Id], uploaded => uploaded.CalibrationId, positions, cancellationToken)
            : Task.FromResult<IReadOnlyList<PrintifyProductImage>>([]);
        var baring = ProbeImagesAsync(run, job, chosen.Select(variant => variant.Id).ToList(), uploaded => uploaded.BlankId,
            positions.Count > 0 ? positions : [PositionOfView(MockupRules.ViewFront)], cancellationToken);
        await Task.WhenAll(printing, baring);
        var (sheetImages, bareImages) = (await printing, await baring);
        var colorOf = await ColorsOfImagesAsync(run.Token, job.BlueprintId, bareImages, chosen, cancellationToken);

        job = await StepAsync(job, "Reading the mock-ups", cancellationToken);
        var reading = timeProvider.GetTimestamp();
        PrintifyProductImage? BareOf(string camera, string color) =>
            bareImages.FirstOrDefault(image => CameraOf(image.Src) == camera && colorOf.TryGetValue(image.Src, out var own)
                && string.Equals(own, color, StringComparison.OrdinalIgnoreCase));

        var shots = job.Views
            .SelectMany(view => sheetImages
                .Select(image => (Camera: CameraOf(image.Src), Image: image))
                .Where(item => ViewOfCamera(item.Camera, item.Image.Position) == view)
                .DistinctBy(item => item.Camera)
                .OrderBy(item => item.Camera == view ? 0 : 1)
                .Take(MaximumCameras)
                .Select(item => (View: view, item.Camera, item.Image.Src, Bare: BareOf(item.Camera, bareVariant.Color!)?.Src)))
            .Where(shot => shot.Bare is not null)
            .ToList();
        var read = await SideBySideAsync(shots, MaximumReads, async (shot, token) =>
        {
            var (sheet, bare) = await BothAsync(PhotoAsync(run, shot.Src, cancellationToken), PhotoAsync(run, shot.Bare!, cancellationToken));
            var detection = calibrator.DetectPrintArea(sheet, bare);
            return (shot.View, shot.Camera, Bare: shot.Bare!, Detection: detection,
                Stored: detection.Found ? await StorePhotoAsync(run, shot.View, shot.Camera, shot.Bare!, detection.Width, detection.Height, token) : null);
        }, cancellationToken);
        PrepareAhead(run, read.Where(shot => shot.Detection.Found).DistinctBy(shot => shot.View).Select(shot => shot.Bare), round: false, cancellationToken);

        var warnings = new List<string>();
        var sides = new List<PrintifySideResultDto>();
        foreach (var view in job.Views)
        {
            var position = PositionOfView(view);
            var placeholder = bareVariant.Placeholders.FirstOrDefault(area => string.Equals(area.Position, position, StringComparison.OrdinalIgnoreCase));
            var ofView = read.Where(shot => shot.View == view).ToList();
            var candidates = new List<PrintifyCameraCandidateDto>();
            foreach (var (_, camera, _, detection, stored) in ofView.Where(shot => shot.Detection.Found))
            {
                var area = detection.Area!;
                if (placeholder is { Width: > 0, Height: > 0 }
                    && AspectWarning(view, camera, area, placeholder) is { } warning)
                    warnings.Add(warning);
                candidates.Add(new PrintifyCameraCandidateDto(camera, stored!, detection.Width, detection.Height, area.X, area.Y, area.Width, area.Height));
            }
            var problem = ofView.Where(shot => !shot.Detection.Found).Select(shot => shot.Detection.Problem).FirstOrDefault();
            sides.Add(new PrintifySideResultDto(view, position, candidates,
                candidates.Count > 0 ? null : Embroidered(position) ? EmbroideredOnlyProblem : problem ?? "Printify shows no photo of this side."));
        }
        logger.LogInformation("Printify template job {JobId}: read and stored {Count} mock-ups in {Seconds:0.0} s.", run.JobId, shots.Count, SecondsSince(reading));

        job = await StepAsync(job with { Sides = sides }, "Measuring colors", cancellationToken);
        var measuring = timeProvider.GetTimestamp();
        var measured = new List<PrintifyMeasuredColorDto>();
        if (await ColorReferenceAsync(job, sides, cancellationToken) is { } reference
            && BareOf(reference.Camera, bareVariant.Color!) is { } baseBare)
        {
            var basePhoto = await PhotoAsync(run, baseBare.Src, cancellationToken);
            var fabrics = await SideBySideAsync(chosen, MaximumReads, async (variant, _) =>
                BareOf(reference.Camera, variant.Color!) is not { } colorImage
                    ? (Shown: false, Fabric: null)
                    : (Shown: true, Fabric: calibrator.MeasureFabric(await PhotoAsync(run, colorImage.Src, cancellationToken), basePhoto, reference.Area)), cancellationToken);
            foreach (var (variant, (shown, fabric)) in chosen.Zip(fabrics))
            {
                var color = variant.Color!;
                if (!shown)
                    warnings.Add($"Printify shows no photo of {color}, so it was not measured.");
                else if (fabric is null)
                    warnings.Add($"{color} could not be measured on Printify's photo.");
                else
                    measured.Add(new PrintifyMeasuredColorDto(color, fabric.PhotoHex, RecolorHex(job.BaseColor, color, fabric)));
            }
        }
        else if (chosen.Count > 1)
        {
            warnings.Add("The colors were not measured: no photo of the front was found.");
        }
        warnings.AddRange(SameHexWarnings(measured, job.BaseColor));
        logger.LogInformation("Printify template job {JobId}: measured {Count} colors in {Seconds:0.0} s.", run.JobId, measured.Count, SecondsSince(measuring));

        return job with { Status = Done, Step = null, Sides = sides, MeasuredColors = measured, Warnings = warnings };
    }

    /// <summary>
    /// What went wrong, for the admin who started the job: the step it was on and the error's own words, cut short.
    /// Only admins see a job, so the error is shown rather than hidden behind "try again".
    /// </summary>
    internal static string FailureMessage(string? step, Exception exception)
    {
        var reason = $"{exception.GetType().Name}: {exception.Message}";
        if (reason.Length > 300)
            reason = reason[..300];
        return step is null
            ? $"Measuring the Printify product failed ({reason})."
            : $"Measuring the Printify product failed while {char.ToLowerInvariant(step[0])}{step[1..]} ({reason}).";
    }

    // The job as of its last step: what it was doing, and the photos it had kept, when it fails.
    private PrintifyTemplateJobDto? atWork;

    private async Task<PrintifyTemplateJobDto> StepAsync(PrintifyTemplateJobDto job, string step, CancellationToken cancellationToken)
    {
        var next = job with { Status = Running, Step = step };
        atWork = next;
        await cache.SetAsync(JobKey(job.JobId), next, JobLifetime, cancellationToken);
        return next;
    }

    private double SecondsSince(long started) => timeProvider.GetElapsedTime(started).TotalSeconds;

    private async Task DeleteProbeAsync(JobRun run, string productId)
    {
        try
        {
            await printify.DeleteProductAsync(run.Token, run.ShopId, productId, CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The temporary Printify product {ProductId} could not be deleted; delete \"{Title}\" in the store by hand.",
                productId, ProbeTitle);
        }
    }

    private sealed class JobFailure(string message) : Exception(message);

    internal sealed record ProbeSheets(string CalibrationId, string BlankId);

    /// <summary>What the steps of one running job share; they work side by side.</summary>
    private sealed record JobRun(Guid JobId, string Token, long ShopId, ProbeSheets Sheets, Lazy<Task<ProbeSheets>> RenewedSheets)
    {
        /// <summary>The products made so far, all deleted in the end.</summary>
        public ConcurrentBag<string> Probes { get; } = [];

        /// <summary>The mock-up photos by address, each downloaded once.</summary>
        public ConcurrentDictionary<string, Lazy<Task<byte[]>>> Photos { get; } = new();

        /// <summary>The photos being prepared for saving, one after another. Never faulted.</summary>
        public Task Ahead { get; set; } = Task.CompletedTask;

        public HashSet<string> AheadOf { get; } = [];
    }

    /// <summary>Mock-up photos downloaded and read at once: each takes some tens of megabytes while it is read.</summary>
    internal const int MaximumReads = 4;

    /// <summary>Times a mock-up photo is asked for before the job fails: one miss among many is no reason to start over.</summary>
    internal const int MaximumDownloadAttempts = 3;

    // Does the work for every item, a few at a time, and gives the results in the order of the items.
    private static async Task<TResult[]> SideBySideAsync<TItem, TResult>(IReadOnlyList<TItem> items, int atOnce,
        Func<TItem, CancellationToken, Task<TResult>> work, CancellationToken cancellationToken)
    {
        var results = new TResult[items.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, items.Count),
            new ParallelOptions { MaxDegreeOfParallelism = atOnce, CancellationToken = cancellationToken },
            async (index, token) => results[index] = await work(items[index], token));
        return results;
    }

    private static async Task<(T First, T Second)> BothAsync<T>(Task<T> first, Task<T> second)
    {
        await Task.WhenAll(first, second);
        return (await first, await second);
    }

    // Takes the job's own token, as a photo is shared by the reads that need it.
    private Task<byte[]> PhotoAsync(JobRun run, string src, CancellationToken cancellationToken) =>
        run.Photos.GetOrAdd(src, _ => new Lazy<Task<byte[]>>(() => DownloadAsync(src, cancellationToken))).Value;

    private async Task<byte[]> DownloadAsync(string src, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await calibrator.DownloadMockupAsync(src, cancellationToken);
            }
            catch (HttpRequestException exception) when (attempt < MaximumDownloadAttempts)
            {
                logger.LogInformation(exception, "A Printify mock-up photo could not be downloaded (attempt {Attempt}).", attempt);
                await Task.Delay(TimeSpan.FromSeconds(attempt), timeProvider, cancellationToken);
            }
        }
    }

    private static string TokenKey(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)))[..16];

    // The first store of the account: the products made there are deleted again within minutes.
    private async Task<long> StoreAsync(string token, CancellationToken cancellationToken)
    {
        var key = $"printify:admin:store:{TokenKey(token)}";
        if (await cache.GetAsync<PrintifyShop>(key, cancellationToken) is { } cached)
            return cached.Id;
        var store = (await printify.GetShopsAsync(token, cancellationToken)).OrderBy(shop => shop.Id).FirstOrDefault()
            ?? throw new JobFailure(PrintifyTemplateErrors.NoStore().Message);
        await cache.SetAsync(key, store, StoreLifetime, cancellationToken);
        return store.Id;
    }

    // The two sheets are uploaded to the account once and reused.
    private async Task<ProbeSheets> SheetsAsync(string token, bool refresh, CancellationToken cancellationToken)
    {
        var key = $"printify:admin:sheets:{TokenKey(token)}";
        if (!refresh && await cache.GetAsync<ProbeSheets>(key, cancellationToken) is { } cached)
            return cached;
        var (calibration, blank) = calibrator.Sheets();
        var sheets = new ProbeSheets(
            (await printify.UploadImageContentsAsync(token, "apcs-printify-calibration.png", calibration, cancellationToken)).Id,
            (await printify.UploadImageContentsAsync(token, "apcs-printify-blank.png", blank, cancellationToken)).Id);
        await cache.SetAsync(key, sheets, SheetLifetime, cancellationToken);
        return sheets;
    }

    // A product made to be photographed, and its mock-ups. Several are made at once, so a job never waits for one to start the next.
    private async Task<IReadOnlyList<PrintifyProductImage>> ProbeImagesAsync(JobRun run, PrintifyTemplateJobDto job, IReadOnlyList<long> variantIds,
        Func<ProbeSheets, string> image, IReadOnlyList<string> positions, CancellationToken cancellationToken, double x = 0.5, double scale = 1)
    {
        var started = timeProvider.GetTimestamp();
        var product = await ProbeAsync(run, job, variantIds, image, positions, x, scale, cancellationToken);
        run.Probes.Add(product.Id);
        var made = SecondsSince(started);
        var found = await ImagesAsync(run, product, cancellationToken);
        logger.LogInformation("Printify template job {JobId}: a temporary product was made in {Made:0.0} s and its {Count} mock-ups were ready {Waited:0.0} s later.",
            run.JobId, made, found.Count, SecondsSince(started) - made);
        return found;
    }

    // A sheet removed from the account since it was uploaded is uploaded again once; a product refused for too many requests
    // was not made, and is asked for again once.
    private async Task<PrintifyProduct> ProbeAsync(JobRun run, PrintifyTemplateJobDto job, IReadOnlyList<long> variantIds,
        Func<ProbeSheets, string> image, IReadOnlyList<string> positions, double x, double scale, CancellationToken cancellationToken)
    {
        Task<PrintifyProduct> MakeAsync(ProbeSheets sheets) => printify.CreateProbeProductAsync(run.Token, run.ShopId,
            new PrintifyProbeProduct(ProbeTitle, job.BlueprintId, job.PrintProviderId, variantIds, image(sheets), positions, x, scale), cancellationToken);
        try
        {
            return await MakeAsync(run.Sheets);
        }
        catch (PrintifyApiException exception) when (exception.Kind == PrintifyFailureKind.Rejected)
        {
            return await MakeAsync(await run.RenewedSheets.Value);
        }
        catch (PrintifyApiException exception) when (exception.Kind == PrintifyFailureKind.RateLimited)
        {
            await Task.Delay(RateLimitPause, timeProvider, cancellationToken);
            return await MakeAsync(run.Sheets);
        }
    }

    private static readonly TimeSpan RateLimitPause = TimeSpan.FromSeconds(5);

    // ---- A round product: its print wraps around it, and a photo shows one side of that ----

    /// <summary>
    /// How much of a round product one side of the print covers: less than the quarter turn between its sides, so the
    /// design can be on several of them without touching itself.
    /// </summary>
    internal const double SideAngle = 88;

    /// <summary>A strip narrower than this is too little of the product to place a design on.</summary>
    internal const double MinimumSideAngle = 40;

    /// <summary>Print pixels per radian around a mug: its radius, about 1.6 inches, at Printify's 300 DPI.</summary>
    internal const double PixelsPerRadian = 480;

    /// <summary>Cameras tried per side of a round product.</summary>
    internal const int MaximumCurvedCameras = 8;

    /// <summary>A side of the print of a round product: the strip of the print area it is, and the degrees it covers.</summary>
    internal sealed record WrapSide(string Name, MockupPrintBox Box, double Angle);

    /// <summary>
    /// The sides of a print that wraps around a product, opposite the handle (the middle of the print) and a quarter turn
    /// to its left and right, as far as the print reaches. Each is as high as the print.
    /// </summary>
    internal static IReadOnlyList<WrapSide> WrapSides(PrintifyPlaceholder area)
    {
        var quarter = Math.PI / 2 * PixelsPerRadian;
        return new[] { ("center", 0.0), ("left", -quarter), ("right", quarter) }
            .Select(side => SideAt(side.Item1, area.Width / 2.0 + side.Item2, area))
            .OfType<WrapSide>()
            .ToList();
    }

    /// <summary>
    /// The strip around this place of the print, narrower where the print ends sooner, so that it stays in the middle of
    /// what faces the camera; null when hardly any of it is printed.
    /// </summary>
    private static WrapSide? SideAt(string name, double center, PrintifyPlaceholder area)
    {
        var half = Math.Min(SideAngle / 2 * Math.PI / 180 * PixelsPerRadian, Math.Min(center, area.Width - center));
        var angle = 2 * half / PixelsPerRadian * 180 / Math.PI;
        return angle < MinimumSideAngle ? null
            : new WrapSide(name, new MockupPrintBox((center - half) / area.Width, 0, 2 * half / area.Width, 1), angle);
    }

    private async Task<PrintifyTemplateJobDto> MeasureCurvedAsync(PrintifyTemplateJobDto job, JobRun run,
        IReadOnlyList<PrintifyCatalogVariant> variants, CancellationToken cancellationToken)
    {
        var position = MeasuredPositionIn(MockupRules.ViewFront, variants.SelectMany(variant => variant.Placeholders)) ?? MockupRules.ViewFront;
        // One with the base color, or any when the product has no color to choose: the first size made.
        var variant = variants.FirstOrDefault(item => (job.BaseColor.Length == 0 || string.Equals(item.Color, job.BaseColor, StringComparison.OrdinalIgnoreCase))
            && item.Placeholders.Any(area => area.Position.Equals(position, StringComparison.OrdinalIgnoreCase) && area is { Width: > 0, Height: > 0 }))
            ?? throw new JobFailure(PrintifyTemplateErrors.ViewNotPrinted(MockupRules.ViewFront, job.PrintProviderTitle).Message);
        var placeholder = variant.Placeholders.First(area => area.Position.Equals(position, StringComparison.OrdinalIgnoreCase));
        Task<IReadOnlyList<PrintifyProductImage>> SheetOnAsync(WrapSide side) => ProbeImagesAsync(run, job, [variant.Id],
            uploaded => uploaded.CalibrationId, [position], cancellationToken, side.Box.X + side.Box.Width / 2, side.Box.Width);

        job = await StepAsync(job, "Printing the calibration sheet on a temporary product", cancellationToken);
        var baring = ProbeImagesAsync(run, job, [variant.Id], uploaded => uploaded.BlankId, [position], cancellationToken);
        var sides = WrapSides(placeholder);
        var printing = sides.Select(SheetOnAsync).ToArray();
        var made = await Task.WhenAll([baring, .. printing]);
        var bareImages = made[0].DistinctBy(image => CameraOf(image.Src)).ToDictionary(image => CameraOf(image.Src), image => image.Src);

        // What each camera shows best: the strip printed nearest to where it looks.
        var seen = new Dictionary<string, CurvedView>();
        async Task LookAsync(IReadOnlyList<(WrapSide Side, IReadOnlySet<string>? Only, IReadOnlyList<PrintifyProductImage> Images)> printedSides)
        {
            job = await StepAsync(job, "Reading the mock-ups", cancellationToken);
            var started = timeProvider.GetTimestamp();
            var shots = printedSides
                .SelectMany(item => item.Images
                    .Select(image => (item.Side, Camera: CameraOf(image.Src), image.Src))
                    .Where(shot => bareImages.ContainsKey(shot.Camera) && (item.Only is null || item.Only.Contains(shot.Camera)))
                    .DistinctBy(shot => shot.Camera)
                    .OrderBy(shot => CameraRank(shot.Camera))
                    .Take(MaximumCurvedCameras))
                .ToList();
            var views = await SideBySideAsync(shots, MaximumReads, async (shot, _) =>
            {
                var (sheet, bare) = await BothAsync(PhotoAsync(run, shot.Src, cancellationToken), PhotoAsync(run, bareImages[shot.Camera], cancellationToken));
                return new CurvedView(shot.Side, calibrator.DetectCurvedArea(sheet, bare, shot.Side.Angle));
            }, cancellationToken);
            // Compared in the order they were printed, so the same photos always give the same choice.
            foreach (var (shot, view) in shots.Zip(views))
            {
                if (!seen.TryGetValue(shot.Camera, out var known) || view.IsBetterThan(known))
                    seen[shot.Camera] = view;
            }
            logger.LogInformation("Printify template job {JobId}: read {Count} mock-ups in {Seconds:0.0} s.", run.JobId, shots.Count, SecondsSince(started));
        }

        await LookAsync(sides.Zip(made.Skip(1), (side, images) => (side, (IReadOnlySet<string>?)null, images)).ToList());
        // A mug is seldom photographed with its handle exactly to the side: the strip is printed again where each camera looks.
        var again = SidesFacing(seen, placeholder);
        // Those seen well by now, or about to be. Their photos stay the same whatever is printed again.
        var reprinted = again.SelectMany(item => item.Cameras).ToHashSet();
        PrepareAhead(run, SuggestedCameras(InOrder(seen).Where(entry => entry.Value.Detection.Found || reprinted.Contains(entry.Key))
            .Select(entry => (entry.Key, entry.Value.Side.Name))).Select(camera => bareImages[camera]), round: true, cancellationToken);
        if (again.Count > 0)
        {
            job = await StepAsync(job, "Printing the calibration sheet on a temporary product", cancellationToken);
            var more = await Task.WhenAll(again.Select(item => SheetOnAsync(item.Side)));
            await LookAsync(again.Zip(more, (item, images) => (item.Side, (IReadOnlySet<string>?)item.Cameras, images)).ToList());
        }

        var usable = new List<(string Camera, CurvedView View, MockupCurve Curve)>();
        var rejected = new List<PrintifyRejectedCameraDto>();
        foreach (var (camera, view) in InOrder(seen))
        {
            var detection = view.Detection;
            var curve = detection.Area is not { } area ? null : new MockupCurve(area.X, area.Y, area.Width, area.Height, Math.Round(view.Side.Angle, 2),
                Math.Round(detection.TopBow, 2), Math.Round(detection.BottomBow, 2),
                Math.Round(view.Side.Box.Width * placeholder.Width / placeholder.Height, 4));
            var problem = curve is null || !detection.Found ? detection.Problem ?? "The print does not show on this photo."
                : !curve.IsValid || !curve.Fits(new MockupPosition(curve.X, curve.Y, curve.Width, curve.Height), detection.Width, detection.Height)
                    ? MockupErrors.CurveNotOnPhoto().Message
                : null;
            if (problem is null)
                usable.Add((camera, view, curve!));
            else
                rejected.Add(new PrintifyRejectedCameraDto(camera, problem));
        }
        PrepareAhead(run, SuggestedCameras(usable.Select(item => (item.Camera, item.View.Side.Name))).Select(camera => bareImages[camera]), round: true, cancellationToken);
        var storing = timeProvider.GetTimestamp();
        var candidates = await SideBySideAsync(usable, MaximumReads, async (item, token) =>
        {
            var (camera, view, curve) = item;
            var label = $"{camera} ({view.Side.Name})";
            var (width, height) = (view.Detection.Width, view.Detection.Height);
            var stored = await StorePhotoAsync(run, MockupRules.ViewFront, label, bareImages[camera], width, height, token);
            return new PrintifyCameraCandidateDto(label, stored, width, height, curve.X, curve.Y, curve.Width, curve.Height, curve, view.Side.Box, view.Side.Name);
        }, cancellationToken);
        logger.LogInformation("Printify template job {JobId}: stored {Count} photos in {Seconds:0.0} s.", run.JobId, candidates.Length, SecondsSince(storing));
        return job with
        {
            Status = Done,
            Step = null,
            Sides = [new PrintifySideResultDto(MockupRules.ViewFront, position, candidates,
                candidates.Length > 0 ? null : rejected.FirstOrDefault()?.Problem ?? "Printify shows no photo that faces the print.", rejected)],
        };
    }

    private static IEnumerable<KeyValuePair<string, CurvedView>> InOrder(IReadOnlyDictionary<string, CurvedView> seen) =>
        seen.OrderBy(entry => CameraRank(entry.Key)).ThenByDescending(entry => entry.Value.Detection.Area?.Width ?? 0);

    /// <summary>What a camera shows of the strip printed on one side.</summary>
    internal sealed record CurvedView(WrapSide Side, CurvedAreaDetection Detection)
    {
        /// <summary>Usable before not, then the one whose strip faces the camera most, then the one that shows most of it.</summary>
        public bool IsBetterThan(CurvedView other) =>
            Detection.Found != other.Detection.Found
                ? Detection.Found
                : (Math.Abs(Detection.Turn ?? 180), -Detection.Printed).CompareTo((Math.Abs(other.Detection.Turn ?? 180), -other.Detection.Printed)) < 0;
    }

    /// <summary>Product photos of the mug alone come before scenes (context-1, person-2): they suit every design.</summary>
    internal static int CameraRank(string camera) =>
        camera.StartsWith(MockupRules.ViewFront, StringComparison.Ordinal) ? 0
        : camera.StartsWith(MockupRules.ViewLeft, StringComparison.Ordinal) || camera.StartsWith(MockupRules.ViewRight, StringComparison.Ordinal) ? 1
        : 2;

    /// <summary>A strip turned less than this, in degrees, is as good as facing the camera.</summary>
    internal const double FacingWell = 2;

    /// <summary>A strip turned more than this is seen too steeply to tell where the camera looks.</summary>
    internal const double FacingAtAll = 60;

    /// <summary>How many more strips are printed where cameras look.</summary>
    internal const int MaximumSidesFacing = 4;

    /// <summary>
    /// The strips to print again, each where some cameras look, with those cameras: cameras that look at nearly the same
    /// place share one. A camera that looks past the end of the print gets none.
    /// </summary>
    internal static IReadOnlyList<(WrapSide Side, IReadOnlySet<string> Cameras)> SidesFacing(IReadOnlyDictionary<string, CurvedView> seen, PrintifyPlaceholder area)
    {
        var groups = new List<(double Center, WrapSide Side, HashSet<string> Cameras)>();
        foreach (var (camera, view) in seen.OrderBy(entry => CameraRank(entry.Key)))
        {
            if (view.Detection.Turn is not { } turn || Math.Abs(turn) <= FacingWell || Math.Abs(turn) > FacingAtAll)
                continue;
            var box = view.Side.Box;
            var center = (box.X + box.Width / 2) * area.Width - turn * Math.PI / 180 * PixelsPerRadian;
            if (SideAt(view.Side.Name, center, area) is not { } side)
                continue;
            var near = groups.FindIndex(group => Math.Abs(group.Center - center) < FacingWell * Math.PI / 180 * PixelsPerRadian);
            if (near >= 0)
                groups[near].Cameras.Add(camera);
            else if (groups.Count < MaximumSidesFacing)
                groups.Add((center, side, [camera]));
        }
        return groups.Select(group => (group.Side, (IReadOnlySet<string>)group.Cameras)).ToList();
    }

    // Printify may take a moment to make a new product's mock-ups: asked often at first, then every few seconds.
    private static readonly double[] MockupPauses = [1, 1.5, 2, 2.5, 3, 4, 4, 4, 4, 4, 4];

    private async Task<IReadOnlyList<PrintifyProductImage>> ImagesAsync(JobRun run, PrintifyProduct product, CancellationToken cancellationToken)
    {
        if (product.Images is { Count: > 0 } ready)
            return ready;
        foreach (var seconds in MockupPauses)
        {
            await Task.Delay(TimeSpan.FromSeconds(seconds), timeProvider, cancellationToken);
            var current = await printify.GetProductAsync(run.Token, run.ShopId, product.Id, cancellationToken);
            if (current.Images is { Count: > 0 } images)
                return images;
        }
        throw new JobFailure("Printify made no mock-ups of the temporary product. Try again in a minute.");
    }

    /// <summary>
    /// The color that recolors the base photo to a measured one. A mock-up paints the garment that color and multiplies
    /// back the photo's shading, which is gray: against White the measured share is right, while dividing by a tinted
    /// base (Natural) would take its tint out of every color, so there the color is used as it was photographed.
    /// </summary>
    internal static string RecolorHex(string baseColor, string color, FabricMeasurement fabric)
    {
        if (!IsWhite(baseColor))
            return fabric.PhotoHex;
        return IsWhite(color) ? "#FFFFFF" : fabric.RecolorHex;
    }

    internal static PrintifyCatalogVariant? PickVariant(IReadOnlyList<PrintifyCatalogVariant> variants, string color)
    {
        var ofColor = variants.Where(variant => string.Equals(variant.Color, color, StringComparison.OrdinalIgnoreCase)).ToList();
        return PreferredSizes.Select(size => ofColor.FirstOrDefault(variant => string.Equals(variant.Size, size, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(variant => variant is not null) ?? ofColor.FirstOrDefault();
    }

    /// <summary>
    /// The garment color each mock-up photo shows. Printify lists the product's variants a photo is of; failing that,
    /// its URL names a variant, which may be another provider's of the same color, or else is nearest a variant made.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> ColorsOfImagesAsync(string token, long blueprintId,
        IReadOnlyList<PrintifyProductImage> productImages, IReadOnlyList<PrintifyCatalogVariant> made, CancellationToken cancellationToken)
    {
        var own = made.Where(variant => variant.Color is not null).ToDictionary(variant => variant.Id, variant => variant.Color!);
        var colors = new Dictionary<string, string>();
        var unknown = new List<(string Src, long Id)>();
        foreach (var image in productImages)
        {
            if (image.VariantIds.Select(id => own.GetValueOrDefault(id)).FirstOrDefault(color => color is not null) is { } listed)
                colors[image.Src] = listed;
            else if (VariantIdOf(image.Src) is long id)
            {
                if (own.TryGetValue(id, out var named))
                    colors[image.Src] = named;
                else
                    unknown.Add((image.Src, id));
            }
        }
        if (unknown.Count == 0 || own.Count == 0)
            return colors;

        var everyProvider = await catalog.ColorsOfAllProvidersAsync(token, blueprintId, cancellationToken);
        foreach (var (src, id) in unknown)
            colors[src] = everyProvider.TryGetValue(id, out var color) ? color : own.MinBy(pair => Math.Abs(pair.Key - id)).Value;
        return colors;
    }

    // https://images-api.printify.com/mockup/{product}/{variant}/{camera}/{file}?camera_label=front
    internal static long? VariantIdOf(string src) =>
        Uri.TryCreate(src, UriKind.Absolute, out var uri) && uri.Segments.Length > 3
        && long.TryParse(uri.Segments[3].Trim('/'), out var id) ? id : null;

    /// <summary>The camera a mock-up photo is taken from: its <c>camera_label</c>, else the camera id in its URL.</summary>
    internal static string CameraOf(string src)
    {
        if (!Uri.TryCreate(src, UriKind.Absolute, out var uri))
            return string.Empty;
        foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            if (pair[0] == "camera_label" && pair.Length == 2 && pair[1].Length > 0)
                return Uri.UnescapeDataString(pair[1]).ToLowerInvariant();
        }
        return uri.Segments.Length > 4 ? uri.Segments[4].Trim('/') : string.Empty;
    }

    /// <summary>The side of the garment a camera faces, from its label, else the print area Printify says it shows.</summary>
    internal static string? ViewOfCamera(string camera, string? position)
    {
        if (camera.StartsWith(MockupRules.ViewFront, StringComparison.Ordinal)) return MockupRules.ViewFront;
        if (camera.StartsWith(MockupRules.ViewBack, StringComparison.Ordinal)) return MockupRules.ViewBack;
        if (camera.Contains(MockupRules.ViewLeft, StringComparison.Ordinal)) return MockupRules.ViewLeft;
        if (camera.Contains(MockupRules.ViewRight, StringComparison.Ordinal)) return MockupRules.ViewRight;
        return position is null ? null : JobViews.FirstOrDefault(view => PositionIn(view, [position]) is not null);
    }

    /// <summary>A warning when the print area found is not the shape Printify prints: most likely another provider's photo.</summary>
    internal static string? AspectWarning(string view, string camera, PrintAreaOnPhoto area, PrintifyPlaceholder placeholder)
    {
        var measured = (double)area.Width / area.Height;
        var printed = (double)placeholder.Width / placeholder.Height;
        return Math.Abs(measured / printed - 1) <= AspectTolerance
            ? null
            : $"The {view} print area on the \"{camera}\" photo is {measured:0.00}:1, but Printify prints {printed:0.00}:1. Check the provider before using it.";
    }

    // Colors are measured where the front print area is: on the job's front photo, or the linked template's own.
    private async Task<(string Camera, PrintAreaOnPhoto Area)?> ColorReferenceAsync(PrintifyTemplateJobDto job,
        IReadOnlyList<PrintifySideResultDto> sides, CancellationToken cancellationToken)
    {
        if (sides.FirstOrDefault(side => side.View == MockupRules.ViewFront)?.Candidates.FirstOrDefault() is { } front)
            return (front.Camera, new PrintAreaOnPhoto(front.X, front.Y, front.Width, front.Height));
        if (job.TemplateId is not Guid templateId
            || await templates.GetByIdAsync(templateId, cancellationToken) is not { } template
            || MockupRules.ParsePrintLayout(template.PrintAreaConfig)?.Main is not { } main)
            return null;
        return (MockupRules.ViewFront, new PrintAreaOnPhoto(main.X, main.Y, main.Width, main.Height));
    }

    private static string ProbePhotoKey(Guid jobId, string view, string camera) =>
        $"mockup-templates/printify-probes/{jobId:N}/{view}-{new string(camera.Where(char.IsLetterOrDigit).ToArray())}";

    // The bare photo is kept beyond the throwaway product, to show the admin and to become the template's photo. The store
    // reads it from Printify itself; when it can't, or gets one of another size than was measured, it is sent from here.
    private async Task<string> StorePhotoAsync(JobRun run, string view, string camera, string src, int width, int height, CancellationToken cancellationToken)
    {
        var url = await StoredUrlAsync(run, view, camera, src, width, height, cancellationToken);
        // Saved from these very bytes, as it is prepared from them.
        mapService.KeepPhoto(url, await PhotoAsync(run, src, cancellationToken));
        return url;
    }

    private async Task<string> StoredUrlAsync(JobRun run, string view, string camera, string src, int width, int height, CancellationToken cancellationToken)
    {
        var key = ProbePhotoKey(run.JobId, view, camera);
        if (calibrator.PhotoUrl(src) is { } link)
        {
            try
            {
                var linked = await images.UploadImageFromUrlAsync(link, key, cancellationToken);
                if (linked.WidthPx == width && linked.HeightPx == height)
                    return linked.Url;
                logger.LogInformation("The photo of {Camera} stored from Printify's link is {Width}x{Height} px instead of the measured size; it is uploaded instead.",
                    camera, linked.WidthPx, linked.HeightPx);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogInformation(exception, "The photo of {Camera} could not be stored from Printify's link; it is uploaded instead.", camera);
            }
        }

        var photo = await PhotoAsync(run, src, cancellationToken);
        using var stream = new MemoryStream(photo);
        var stored = await images.UploadImageWithMetadataAsync(
            new UploadFileDto($"{view}-{camera}.jpg", "image/jpeg", stream.Length, stream), key, cancellationToken);
        return stored.Url;
    }

    public async Task<Result<MockupTemplateResponseDto>> CreateAsync(Guid jobId, CreatePrintifyTemplateRequestDto request, CancellationToken cancellationToken = default)
    {
        if (currentUser.TryGetUserId() is not Guid adminId)
            return Result.Failure<MockupTemplateResponseDto>(MockupErrors.Unauthenticated("create"));
        if (await cache.GetAsync<PrintifyTemplateJobDto>(JobKey(jobId), cancellationToken) is not { } job)
            return Result.Failure<MockupTemplateResponseDto>(PrintifyTemplateErrors.JobNotFound());
        if (job.Status != Done)
            return Result.Failure<MockupTemplateResponseDto>(PrintifyTemplateErrors.JobNotDone());

        var chosen = new Dictionary<string, PrintifyCameraCandidateDto>();
        var cameras = request.Cameras ?? new Dictionary<string, string>();
        // Of a round product, a photo is chosen for each of its places: one is the template, the others its other sides.
        var chosenPlaces = job.Curved ? cameras.Keys.Where(WrapPlaces.All.Contains).ToList() : [];
        if (job.Curved && chosenPlaces.Count == 0)
            return Result.Failure<MockupTemplateResponseDto>(PrintifyTemplateErrors.PlaceRequired());
        var placeOfView = new Dictionary<string, string>();
        foreach (var place in chosenPlaces)
        {
            if (job.Sides.SelectMany(side => side.Candidates).FirstOrDefault(item => item.Camera == cameras[place] && item.Place == place) is not { } photo)
                return Result.Failure<MockupTemplateResponseDto>(PrintifyTemplateErrors.CameraNotMeasured(place));
            var view = place == WrapPlaces.MainOf(chosenPlaces) ? MockupRules.ViewFront : WrapPlaces.ViewOf(place);
            chosen[view] = photo;
            placeOfView[view] = place;
        }
        foreach (var (rawView, camera) in cameras.Where(_ => !job.Curved))
        {
            var view = rawView.Trim().ToLowerInvariant();
            var candidate = job.Sides.FirstOrDefault(side => side.View == view)?.Candidates.FirstOrDefault(item => item.Camera == camera);
            if (candidate is null)
                return Result.Failure<MockupTemplateResponseDto>(PrintifyTemplateErrors.CameraNotMeasured(view));
            chosen[view] = candidate;
        }
        var keptColors = new List<PrintifyMeasuredColorDto>();
        foreach (var colorName in request.Colors ?? [])
        {
            var color = job.MeasuredColors.FirstOrDefault(item => string.Equals(item.Name, colorName, StringComparison.OrdinalIgnoreCase));
            if (color is null)
                return Result.Failure<MockupTemplateResponseDto>(PrintifyTemplateErrors.ColorNotMade(colorName));
            keptColors.Add(color);
        }

        MockupTemplate? existing = null;
        if (job.TemplateId is Guid templateId)
        {
            if (await LinkedSystemTemplateAsync(templateId, cancellationToken) is null)
                return Result.Failure<MockupTemplateResponseDto>(PrintifyTemplateErrors.TemplateNotLinked());
            existing = await templates.GetByIdAsync(templateId, cancellationToken);
            if (existing is null)
                return Result.Failure<MockupTemplateResponseDto>(PrintifyTemplateErrors.TemplateNotLinked());
        }
        else
        {
            if (!chosen.ContainsKey(MockupRules.ViewFront))
                return Result.Failure<MockupTemplateResponseDto>(PrintifyTemplateErrors.CameraNotMeasured(MockupRules.ViewFront));
            if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.ProductType))
                return Result.Failure<MockupTemplateResponseDto>(PrintifyTemplateErrors.NameRequired());
        }

        // The photos of a product made in no White are in its base color: that is the template's own color, so mock-ups
        // nobody recolors show it, and it is kept in the blueprint's colors, or Printify could not be told to make it. A
        // template that has its color keeps it: measured again, its hex would no longer name the color of the template.
        string? ownColor = null;
        if (!job.Curved && !IsWhite(job.BaseColor))
        {
            var measuredBase = job.MeasuredColors.FirstOrDefault(item => string.Equals(item.Name, job.BaseColor, StringComparison.OrdinalIgnoreCase));
            ownColor = existing?.GarmentColor ?? measuredBase?.RecolorHex;
            if (ownColor is null)
                return Result.Failure<MockupTemplateResponseDto>(PrintifyTemplateErrors.BaseColorNotMeasured(job.BaseColor));
            keptColors.RemoveAll(color => color == measuredBase);
            if (existing?.GarmentColor is null)
                keptColors.Insert(0, measuredBase!);
        }

        var existingLink = existing is null ? null : await LinkedSystemTemplateAsync(existing.Id, cancellationToken);
        var embroidered = EmbroideredOf(job, request.Embroidered, existingLink?.Embroidered);
        if (embroidered.IsFailure)
            return Result.Failure<MockupTemplateResponseDto>(embroidered.Error);

        var name = existing?.Name ?? request.Name!.Trim();
        var productType = existing?.ProductType ?? request.ProductType!.Trim();
        var started = timeProvider.GetTimestamp();
        // Read back together, before anything is saved.
        var photos = await ReadBackAsync(chosen, cancellationToken);
        if (photos is null)
            return Result.Failure<MockupTemplateResponseDto>(PrintifyTemplateErrors.JobNotFound());
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        Guid mainId;
        if (existing is null)
        {
            var front = await SaveSideAsync(name, productType, MockupRules.ViewFront, chosen[MockupRules.ViewFront], photos[MockupRules.ViewFront], null, ownColor, cancellationToken);
            if (front.IsFailure)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return front;
            }
            mainId = front.Value.Id;
        }
        else
        {
            mainId = existing.Id;
        }

        foreach (var view in MockupRules.OtherViews.Where(chosen.ContainsKey))
        {
            var sideName = placeOfView.GetValueOrDefault(view, view);
            var side = await SaveSideAsync($"{name} - {char.ToUpperInvariant(sideName[0])}{sideName[1..]}", productType, view, chosen[view], photos[view], mainId, ownColor, cancellationToken);
            if (side.IsFailure)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return side;
            }
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (existing is null)
        {
            var sizes = (request.DefaultSizes is { Count: > 0 } asked ? asked : DefaultSizes)
                .Where(size => job.Sizes.Contains(size, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            await links.AddAsync(new MockupTemplatePrintifyLink
            {
                MockupTemplateId = mainId,
                BlueprintId = job.BlueprintId,
                BlueprintTitle = job.BlueprintTitle,
                BlueprintImageUrl = job.BlueprintImageUrl,
                PrintProviderId = job.PrintProviderId,
                PrintProviderTitle = job.PrintProviderTitle,
                DefaultSizes = sizes.Count > 0 ? sizes : job.Sizes.Take(1).ToList(),
                Embroidered = embroidered.Value,
                UpdatedBy = adminId,
                CreatedAt = now,
                UpdatedAt = now,
            }, saveChange: false, cancellationToken);
        }
        else if (existingLink is not null && existingLink.Embroidered != embroidered.Value)
        {
            existingLink.Embroidered = embroidered.Value;
            existingLink.UpdatedBy = adminId;
            existingLink.UpdatedAt = now;
            await links.UpdateAsync(existingLink, saveChange: false, cancellationToken);
        }
        // Saved together, so two of the same hex would only be refused by the database.
        foreach (var color in OnePerHex(keptColors, job.BaseColor))
        {
            var saved = await colorMap.UpsertAsync(job.BlueprintId, color.Name, color.RecolorHex, cancellationToken);
            if (saved.IsFailure)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return Result.Failure<MockupTemplateResponseDto>(saved.Error);
            }
        }
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // The kept photos are deleted while the saved template is read, so the admin does not wait for both.
        var forgetting = ForgetAsync(job);
        var saving = SystemTemplateAsync(mainId, cancellationToken);
        await Task.WhenAll(forgetting, saving);
        logger.LogInformation("Printify template job {JobId}: saved {Count} photos as a template in {Seconds:0.0} s.", job.JobId, chosen.Count, SecondsSince(started));
        return await saving;
    }

    // The photos chosen, by side, or null when one is gone.
    private async Task<IReadOnlyDictionary<string, byte[]>?> ReadBackAsync(IReadOnlyDictionary<string, PrintifyCameraCandidateDto> chosen, CancellationToken cancellationToken)
    {
        var photos = await Task.WhenAll(chosen.Select(async side =>
        {
            try
            {
                return (View: side.Key, Bytes: (byte[]?)await mapService.DownloadAsync(side.Value.PhotoUrl, cancellationToken));
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "The measured Printify photo {Url} could not be read back.", side.Value.PhotoUrl);
                return (View: side.Key, Bytes: (byte[]?)null);
            }
        }));
        return photos.Any(photo => photo.Bytes is null) ? null : photos.ToDictionary(photo => photo.View, photo => photo.Bytes!);
    }

    // One side saved as the template service saves any photo (helper images, recolor check), as a shared template.
    private async Task<Result<MockupTemplateResponseDto>> SaveSideAsync(string name, string productType, string view,
        PrintifyCameraCandidateDto candidate, byte[] photo, Guid? mainId, string? ownColor, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(photo);
        return await templateService.CreateAsync(new CreateMockupTemplateRequestDto(
            name, productType, candidate.X, candidate.Y, candidate.Width, candidate.Height,
            new UploadFileDto($"{view}.jpg", "image/jpeg", stream.Length, stream),
            AllowRecolor: candidate.Curve is null, GarmentColor: ownColor, View: view, MainTemplateId: mainId, FromPrintify: true,
            Curve: candidate.Curve, PrintifyBox: candidate.PrintBox, Place: candidate.Place), system: true, cancellationToken);
    }

    // The Printify link of an active shared template, or null.
    private async Task<MockupTemplatePrintifyLink?> LinkedSystemTemplateAsync(Guid templateId, CancellationToken cancellationToken) =>
        await links.Query()
            .Where(link => link.MockupTemplateId == templateId && link.MockupTemplate.UserId == null && link.MockupTemplate.IsActive == true)
            .SingleOrDefaultAsync(cancellationToken);

    private async Task<Result<MockupTemplateResponseDto>> SystemTemplateAsync(Guid templateId, CancellationToken cancellationToken)
    {
        var listed = await templateService.ListSystemAsync(cancellationToken);
        if (listed.IsFailure)
            return Result.Failure<MockupTemplateResponseDto>(listed.Error);
        return listed.Value.FirstOrDefault(template => template.Id == templateId) is { } found
            ? Result.Success(found)
            : Result.Failure<MockupTemplateResponseDto>(MockupErrors.TemplateNotFoundSingle());
    }
}
