using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.BatchMockups.Dtos.Request;
using APCS.Application.Features.BatchMockups.Dtos.Response;
using APCS.Common.Models;

namespace APCS.Application.Features.BatchMockups;

/// <summary>Lists mock-up templates and manages per-batch mock-up selection.</summary>
public interface IMockupTemplateService
{
    /// <summary>Lists active templates, optionally filtered by product type.</summary>
    Task<Result<IReadOnlyList<MockupTemplateResponseDto>>> ListAsync(string? productType, CancellationToken cancellationToken = default);

    /// <summary>Reads the mock-up selection stored on a batch.</summary>
    Task<Result<BatchMockupSelectionResponseDto>> GetSelectionAsync(Guid batchJobId, CancellationToken cancellationToken = default);

    /// <summary>Stores the mock-up selection on a draft batch.</summary>
    Task<Result<BatchMockupSelectionResponseDto>> ApplyAsync(Guid batchJobId, ApplyMockupTemplatesRequestDto request, CancellationToken cancellationToken = default);

    /// <summary>The shared templates (no owner), with their sides and Printify link, as an admin manages them.</summary>
    Task<Result<IReadOnlyList<MockupTemplateResponseDto>>> ListSystemAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a mock-up template with a real uploaded base photo: the Seller's own, or a shared one when
    /// <paramref name="system"/> (an admin, with no plan check).
    /// </summary>
    Task<Result<MockupTemplateResponseDto>> CreateAsync(CreateMockupTemplateRequestDto request, bool system = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates a template the current Seller owns, or a shared one when <paramref name="system"/>. A Printify template
    /// keeps its photo and print area.
    /// </summary>
    Task<Result<MockupTemplateResponseDto>> UpdateAsync(Guid id, UpdateMockupTemplateRequestDto request, bool system = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deactivates a template the current Seller owns, or a shared one when <paramref name="system"/> (soft — no hard
    /// delete column exists).
    /// </summary>
    Task<Result> DeleteAsync(Guid id, bool system = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gives a template the photo of another of its sides (back, left or right sleeve): a template of the same owner
    /// (shared ones when <paramref name="system"/>), which is then shown with it only. Null takes the side off; the
    /// side it replaces or takes off is removed. A Printify template only gets new sides from Printify.
    /// </summary>
    Task<Result<MockupTemplateResponseDto>> SetViewAsync(Guid id, string view, Guid? viewTemplateId, bool system = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Previews a base photo before it is saved: its garment mask and whether it can be recolored.
    /// </summary>
    Task<Result<GarmentMaskPreviewResponseDto>> PreviewGarmentMaskAsync(UploadFileDto? photo, bool system = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Composites a design image onto a mock-up template's base photo (SRS 3.5.9 execution). Uses the
    /// template's stored print area unless the request overrides it (the "advanced" positioning path).
    /// </summary>
    Task<Result<MockupImageResponseDto>> GenerateCompositeAsync(Guid designImageId, GenerateMockupImageRequestDto request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Composites mock-ups for every product in the batch job at once, using each product's selected,
    /// compatible template(s) and its earliest design image. Idempotent — already-generated pairs are
    /// skipped, so it is safe to call again as more products finish.
    /// </summary>
    Task<Result<GenerateAllMockupsResultDto>> GenerateAllAsync(Guid batchJobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The mock-ups the job already has for its current template selection, in the shape
    /// <see cref="GenerateAllAsync"/> returns them, without making any. Lets a page show a job's
    /// mock-ups again after a reload. A job with no template selected, or not started yet, has none.
    /// </summary>
    Task<Result<GenerateAllMockupsResultDto>> GetJobMockupsAsync(Guid batchJobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The same as <see cref="GenerateAllAsync"/> for a job that has just finished generating images, run by
    /// the background worker as the job's owner (there is no signed-in user), so the mock-ups do not wait for
    /// a browser. Fails without changing anything when the job is not finished or has no template selected.
    /// </summary>
    Task<Result<GenerateAllMockupsResultDto>> GenerateAllForJobAsync(Guid batchJobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether the mock-ups of a job still generating can be made product by product, as each design is done: its
    /// designs are approved automatically, it has at most <paramref name="maximumProducts"/> products, and the plan
    /// allows every mock-up the whole job could make (otherwise some would be made before the plan refuses the rest).
    /// </summary>
    Task<bool> CanMakeAsDesignsFinishAsync(Guid batchJobId, int maximumProducts, CancellationToken cancellationToken = default);

    /// <summary>
    /// The same as <see cref="GenerateAllForJobAsync"/> for the products whose design is approved so far, while the job
    /// goes on generating the others (see <see cref="CanMakeAsDesignsFinishAsync"/>).
    /// </summary>
    Task<Result<GenerateAllMockupsResultDto>> GenerateForFinishedDesignsAsync(Guid batchJobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes one of the job's mock-ups its own way (another template, garment color, background or print area, or
    /// none at all) and returns the job's mock-ups made again. The change is kept with the job, so it applies every
    /// time the job's mock-ups are made, whatever its shared settings become.
    /// </summary>
    Task<Result<GenerateAllMockupsResultDto>> SaveOverrideAsync(Guid batchJobId, SaveMockupOverrideRequestDto request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes several of the job's mock-ups their own way in one go, as <see cref="SaveOverrideAsync"/> does for one,
    /// and returns the job's mock-ups made once. Nothing is kept unless every change can be.
    /// </summary>
    Task<Result<GenerateAllMockupsResultDto>> SaveOverridesAsync(Guid batchJobId, SaveMockupOverridesRequestDto request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Arranges one design of a job on the print of a round product, apart from the job's arrangement, and returns the
    /// job's mock-ups made again. The arrangement is kept with the job.
    /// </summary>
    Task<Result<GenerateAllMockupsResultDto>> SaveDesignWrapAsync(Guid batchJobId, SaveDesignWrapRequestDto request, CancellationToken cancellationToken = default);

    /// <summary>Puts one of the job's mock-ups back on the job's shared settings and returns the job's mock-ups made again.</summary>
    Task<Result<GenerateAllMockupsResultDto>> ResetOverrideAsync(Guid batchJobId, string slotKey, Guid? replacedMockupImageId, CancellationToken cancellationToken = default);
}
