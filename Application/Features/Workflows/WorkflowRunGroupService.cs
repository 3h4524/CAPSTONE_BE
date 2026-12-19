using System.Text.Json;
using System.Text.Json.Nodes;
using APCS.Application.Abstractions.AI;
using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.BackgroundJobs;
using APCS.Application.Abstractions.Moderation;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.Batches;
using APCS.Application.Features.BatchMockups;
using APCS.Application.Features.BatchMockups.Common;
using APCS.Application.Features.Entitlements;
using APCS.Common.Constants;
using APCS.Common.Models;
using APCS.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace APCS.Application.Features.Workflows;

public interface IWorkflowRunGroupService
{
    Task<Result<RunGroupResponse>> StartAsync(Guid workflowId, StartRunGroupRequest request, CancellationToken ct);
    Task<Result<RunGroupResponse>> GetAsync(Guid groupId, CancellationToken ct);
    Task<Result<IReadOnlyList<RunGroupSummaryResponse>>> ListAsync(Guid workflowId, CancellationToken ct);
    Task<Result<RunGroupResponse>> UpdateOverrideAsync(Guid groupId, UpdateTargetOverrideRequest request, CancellationToken ct);
    Task<Result<RunGroupResponse>> UpdateConfigAsync(Guid groupId, UpdateTargetConfigRequest request, CancellationToken ct);

    /// <summary>What the AI clips of every design cost together: shown to the seller, never required to start them.</summary>
    Task<Result<AiShotQuoteResponse>> QuoteAiAsync(Guid groupId, RunGroupRevisionRequest request, CancellationToken ct);
    Task<Result<RunGroupResponse>> ConfirmAsync(Guid groupId, RunGroupRevisionRequest request, CancellationToken ct);
    Task<Result<RunGroupResponse>> CancelAsync(Guid groupId, RunGroupRevisionRequest request, CancellationToken ct);

    /// <summary>
    /// Review Video for the whole batch: once the seller approved or rejected every video, the runs waiting there go on
    /// together. An approved video is exported (and published) with its product; a rejected one is left out and its
    /// product is exported without it.
    /// </summary>
    Task<Result<RunGroupResponse>> ContinueReviewAsync(Guid groupId, RunGroupRevisionRequest request, CancellationToken ct);

    /// <summary>
    /// Goes on with a stopped group: one stopped at Mockup Approval waits there again; the stopped runs of one that had
    /// started are queued again and carry on from the step they stopped at, keeping what they had already made.
    /// </summary>
    Task<Result<RunGroupResponse>> ResumeAsync(Guid groupId, RunGroupRevisionRequest request, CancellationToken ct);

    /// <summary>
    /// What a started group still needs before its videos: its products' mock-ups stored as video sources and, at the
    /// same time, the model photos of its scenes with a person; then, when Mockup Approval is automatic, the start of the
    /// videos. Run in the background as the group's owner.
    /// </summary>
    Task PrepareAsync(Guid groupId, bool autoApprove, CancellationToken ct);

    /// <summary>
    /// The last step of <see cref="PrepareAsync"/>, run in a scope of its own once the mock-ups are stored and the model
    /// photos made: in auto mode approves the mock-ups and starts the videos, otherwise keeps why the group waits.
    /// </summary>
    Task FinishPreparingAsync(Guid groupId, bool autoApprove, IReadOnlyList<string> problems, CancellationToken ct);

    /// <summary>
    /// Part of <see cref="PrepareAsync"/> with Mockup Approval on auto, run in a scope of its own: approves the mock-ups
    /// of one product whose mock-ups are stored and model photos made, and starts the runs of its designs while the other
    /// products are still being made ready. The group waits at Mockup Approval until <see cref="FinishPreparingAsync"/>
    /// has started the rest.
    /// </summary>
    Task StartReadyProductAsync(Guid groupId, Guid productId, CancellationToken ct);

    /// <summary>
    /// Part of <see cref="PrepareAsync"/> for a group started while its designs are being made, run in a scope of its
    /// own each time: which products have their design by now, and whether others are still to come.
    /// </summary>
    /// <param name="checkPlan">Also answers <see cref="RunGroupDesigns.StartsEarly"/>, which is asked once.</param>
    Task<RunGroupDesigns> ReadDesignsAsync(Guid groupId, bool checkPlan, CancellationToken ct);

    /// <summary>The model photos one product's designs still need, planned in a scope of its own (see <see cref="ReadDesignsAsync"/>).</summary>
    Task<ModelPhotoPlan> PlanProductPhotosAsync(Guid groupId, Guid productId, CancellationToken ct);
}

/// <summary>How far the designs of a run group are (<see cref="IWorkflowRunGroupService.ReadDesignsAsync"/>).</summary>
/// <param name="Waiting">The group still waits at Mockup Approval; false once the seller stopped it.</param>
/// <param name="Designing">The design job is still generating.</param>
/// <param name="JobFailed">The design job ended without a design.</param>
/// <param name="StartsEarly">The plan allows the runs of every product now, so each may start when it is ready.</param>
/// <param name="Ready">The products whose design is made and approved.</param>
public sealed record RunGroupDesigns(bool Waiting, bool Designing, bool JobFailed, bool StartsEarly, IReadOnlyList<Guid> Ready);

/// <summary>A model photo to make: the design's mock-up the system's model is dressed in.</summary>
public sealed record PlannedModelPhoto(Guid ProductId, Guid GarmentId, Guid ModelId, string DesignName);

/// <summary>The model photos to make, and why the others cannot be.</summary>
public sealed record ModelPhotoPlan(IReadOnlyList<PlannedModelPhoto> Photos, IReadOnlyList<string> Problems)
{
    public static readonly ModelPhotoPlan None = new([], []);
}

/// <summary>
/// The video part of a batch run: one video per (product, design), from one scene list.
/// </summary>
/// <remarks>
/// A group starts once the designs and their mock-ups exist and waits at Mockup Approval. A design whose mock-ups
/// the seller approves there gets a video. Confirming creates one ordinary workflow run per such design (the child
/// runs), already past Mockup Approval and with the scene list rewritten to the design's own mock-ups; the
/// background planner then plans and queues each one. From there a child run is retried, reviewed and exported on
/// its own, and one that fails does not hold up the others.
/// </remarks>
public sealed class WorkflowRunGroupService(ICurrentUser user, IRepository<Workflow> workflows, IRepository<WorkflowRunGroup> groups,
    IRepository<WorkflowRun> runs, IRepository<WorkflowNodeRun> nodes, IRepository<Product> products, IRepository<MockupImage> assets,
    IRepository<BatchJob> batchJobs, IRepository<BatchJobProduct> jobProducts, IRepository<DesignImage> designs,
    IRepository<MediaJob> mediaJobs, IWorkflowStateRepository state, IUnitOfWork uow, WorkflowGraphValidator graph, IRunTargetConfigResolver targetConfigs,
    IPlanEntitlementService entitlements, IMediaStorage storage, TimeProvider time,
    IRunGroupPlannerQueue? planner = null, IWorkflowRunNotifier? notifier = null,
    Validators.GenerateVideoConfigValidator? videoValidator = null, IAiShotQuoteService? quotes = null,
    ILifestyleMockupService? lifestyle = null, IRepository<MockupTemplate>? mockupTemplates = null,
    IRunGroupStartQueue? startQueue = null, IRepository<PromoVideo>? videos = null,
    IContentModerationService? moderation = null, IGeneratedMockupSourceService? generatedMockups = null,
    IOwnerScopes? ownerScopes = null, ILogger<WorkflowRunGroupService>? logger = null,
    ICurrentMockups? currentMockups = null, ISystemApiKeyPool? systemKeys = null) : IWorkflowRunGroupService
{
    /// <summary>Videos one group makes at most.</summary>
    public const int MaximumTargets = 10;

    /// <summary>Products whose mock-ups are stored at the same time (each stores up to twelve at once itself).</summary>
    public const int StoreConcurrency = 3;

    /// <summary>
    /// Model photos one group makes at the same time on the Seller's own key. On the platform's keys the key page sets it
    /// instead (<see cref="PhotosAtOnceAsync"/>).
    /// </summary>
    public const int ModelPhotoConcurrency = 4;

    /// <summary>The same while the group's designs are being made: those ask Ideogram for eight of the ten one key may have in flight.</summary>
    public const int ModelPhotosWhileDesigning = 2;

    /// <summary>How often a group started with its designs looks for the ones made meanwhile.</summary>
    internal static readonly TimeSpan DesignsCheckEvery = TimeSpan.FromSeconds(1);

    /// <summary>After this long the group goes on with the designs made so far.</summary>
    internal static readonly TimeSpan DesignsTimeout = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Model photos made at the same time by every group together on Sellers' own keys: eight, within the ten one key may
    /// have in flight. Photos on the platform's keys are held by the key pool instead, to the key page's requests at a time.
    /// </summary>
    private static readonly SemaphoreSlim ModelPhotoSlots = new(8, 8);

    /// <summary>How the model photos of one pass are made: how many at a time, and whether on the platform's keys.</summary>
    /// <param name="Pooled">On the platform's keys: the key pool holds each photo to the key page's requests at a time.</param>
    private sealed record PhotoPace(int AtOnce, bool Pooled)
    {
        public static readonly PhotoPace OwnKey = new(ModelPhotoConcurrency, false);
    }

    /// <summary>
    /// How many model photos the group makes at the same time once its designs are made. On the platform's Ideogram keys
    /// the key page sets it: every key usable today with its requests at a time (the pool holds every request to that,
    /// designs included), and all of them at once when the page sets no limit. On the Seller's own key nothing counts its
    /// other requests (a design job, another run), so it stays at <see cref="ModelPhotoConcurrency"/>.
    /// </summary>
    private async Task<PhotoPace> PhotosAtOnceAsync(Guid userId, int photos, CancellationToken ct)
    {
        // As LifestyleMockupService chooses the key a model photo is made with.
        if (systemKeys?.HasKeys(ImageGenerationProviders.Ideogram) != true
            || !(await entitlements.GetAsync(userId, ct)).IsEnabled(PlanFeatures.SystemImageKeys))
            return PhotoPace.OwnKey;
        return await systemKeys.RequestsAtOnceTodayAsync(ImageGenerationProviders.Ideogram, ct) switch
        {
            // Every platform key is used up or refused today: the photos go to the Seller's own key, if they have one.
            0 => PhotoPace.OwnKey,
            null => new(Math.Max(1, photos), true),
            { } places => new(places, true),
        };
    }

    private static readonly string[] FinishedRun = ["completed", "failed", "cancelled"];

    public async Task<Result<RunGroupResponse>> StartAsync(Guid workflowId, StartRunGroupRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 100)
            return Result.Failure<RunGroupResponse>(Error.Validation("Provide an idempotency key of 1–100 characters."));
        var userId = user.UserId!.Value;
        await using var tx = await uow.BeginTransactionAsync(ct);
        await state.LockOwnerAsync(userId, ct);
        var requestHash = WorkflowJson.Hash(WorkflowJson.Write(new { workflowId, request.ExpectedWorkflowRevision, request.BatchJobId }));
        var existing = (await groups.FindAsync(x => x.UserId == userId && x.IdempotencyKey == request.IdempotencyKey, ct)).SingleOrDefault();
        if (existing != null)
            return existing.RequestHash == requestHash
                ? Result.Success(await MapAsync(existing, ct))
                : Result.Failure<RunGroupResponse>(Error.Conflict("IdempotencyConflict", "Key was used for another request."));

        var workflow = await workflows.GetByIdAsync(workflowId, ct);
        if (workflow is null || workflow.UserId != userId || workflow.DeletedAt != null) return Result.Failure<RunGroupResponse>(WorkflowMissing());
        if (workflow.Revision != request.ExpectedWorkflowRevision) return Result.Failure<RunGroupResponse>(Stale());
        var definition = WorkflowJson.Read<WorkflowDefinition>(workflow.Definition);
        var error = graph.Validate(definition, requireProduct: false);
        if (error != null) return Result.Failure<RunGroupResponse>(error);
        // Without a video, each design approved at Mockup Approval goes on to the steps after it (listing, publishing).
        var config = VideoConfigOf(definition);
        if (config is null && !WorkflowGraphValidator.HasApprovalPipeline(definition))
            return Result.Failure<RunGroupResponse>(Error.Validation("Add Apply Mockup and Mockup Approval to run the workflow for each design."));
        if (config is not null && !WorkflowGraphValidator.SupportsBatchVideos(config))
            return Result.Failure<RunGroupResponse>(Error.Validation(
                "These video settings make one product's video only. Set up the scenes of the video, and leave the Product on Model pack to a single product."));

        var batchId = WorkflowGraphValidator.BatchIdOf(definition);
        if (request.BatchJobId is Guid jobId)
        {
            var job = await batchJobs.GetByIdAsync(jobId, ct);
            if (job is null || job.DeletedAt != null || job.UserId != userId)
                return Result.Failure<RunGroupResponse>(Error.NotFound("BatchJobNotFound", "Design job not found."));
            if (job.BatchId != batchId)
                return Result.Failure<RunGroupResponse>(Error.Validation("The design job belongs to another batch than Product Input."));
            // Started with its designs: each product goes on as soon as its own is made (PrepareAsync).
            if (BatchJobStatuses.Active.Contains(job.Status))
            {
                // Run pressed again on a job being made shows the run that already follows it, never a second one.
                var following = (await groups.FindAsync(x => x.UserId == userId && x.WorkflowId == workflowId && x.BatchJobId == jobId
                    && (x.Status == "waiting_for_targets" || x.Status == "running"), ct)).OrderByDescending(x => x.CreatedAt).FirstOrDefault();
                if (following is not null) return Result.Success(await MapAsync(following, ct));
                if (!await FollowsDesignsAsync(definition, jobId, userId, ct))
                    return Result.Failure<RunGroupResponse>(Error.Conflict("DesignsNotReady",
                        "The designs of this run are still being made. Start it once they are ready."));
            }
        }

        var fullRun = await entitlements.RequireAllowanceAsync(userId, UsageAllowances.FullRuns, cancellationToken: ct);
        if (fullRun.IsFailure) return Result.Failure<RunGroupResponse>(fullRun.Error);
        if (config is not null)
        {
            var videoCheck = await VideoPlanChecks.CheckAsync(entitlements, userId, config, 1, ct);
            if (videoCheck.IsFailure) return Result.Failure<RunGroupResponse>(videoCheck.Error);
        }
        var chosenPhotos = MockupModelPhotoConfig.From(definition);
        if (chosenPhotos.HasChoices)
        {
            // Checked before anything is paid for, rather than design by design once the mock-ups exist.
            var photoCheck = await CheckChosenModelPhotosAsync(userId, chosenPhotos, ct);
            if (photoCheck is not null) return Result.Failure<RunGroupResponse>(photoCheck);
        }

        var now = time.GetUtcNow().UtcDateTime;
        var group = new WorkflowRunGroup
        {
            Id = Guid.NewGuid(), WorkflowId = workflowId, UserId = userId, BatchId = batchId, BatchJobId = request.BatchJobId,
            WorkflowRevision = workflow.Revision, DefinitionSnapshot = workflow.Definition, TargetOverrides = "{}",
            Status = "waiting_for_targets", Revision = 1, IdempotencyKey = request.IdempotencyKey, RequestHash = requestHash,
            CreatedAt = now, UpdatedAt = now
        };
        await groups.AddAsync(group, cancellationToken: ct);
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (notifier != null) await notifier.GroupChangedAsync(group.Id, ct);
        var auto = MockupAutoApproval.IsAuto(definition);
        // The seller saw what the Run costs, model photos and AI clips included, before pressing Run: nothing paid after
        // it waits for a second confirmation. Storing the mock-ups takes Cloudinary seconds for each, a model photo takes
        // seconds at Ideogram and starting the videos plans each design's storyboard, so all of it is done in the
        // background and Run answers at once; the mock-ups appear at Mockup Approval as they are stored.
        var needsPhotos = chosenPhotos.HasChoices || (config is not null && NeedsModelPhotos(config));
        if (startQueue is not null)
        {
            startQueue.Enqueue(new(group.Id, userId, auto));
            return Result.Success(await MapAsync(group, ct));
        }
        await StoreMockupsAsync(group, ct);
        var photoProblems = needsPhotos ? (await MakeModelPhotosAsync(group, ct)).Problems : [];
        if (auto) return Result.Success(await AutoConfirmAsync(group, photoProblems, ct));
        if (photoProblems.Count > 0) await SaveNoticeAsync(group, string.Join(" ", photoProblems), ct);
        return Result.Success(await MapAsync(group, ct));
    }

    /// <summary>Whether a group can start while its design job is still generating: nothing in it waits for the seller, and the plan allows it all.</summary>
    private async Task<bool> FollowsDesignsAsync(WorkflowDefinition definition, Guid jobId, Guid userId, CancellationToken ct) =>
        startQueue is not null && ownerScopes is not null && MockupAutoApproval.IsAuto(definition)
        && await ownerScopes.RunAsync(userId, services => services.GetRequiredService<IMockupTemplateService>()
            .CanMakeAsDesignsFinishAsync(jobId, MaximumTargets, ct));

    private static bool NeedsModelPhotos(GenerateVideoConfig config) =>
        PersonModelPhotos.Needs(config) || config.ProductConfigs?.Values.Any(PersonModelPhotos.Needs) == true;

    /// <summary>
    /// Why the model photos chosen on Apply mock-up cannot be made, or null when they can: the plan has to include AI
    /// lifestyle images, and each photo has to be a model photo the seller can still use (the shared library's or their own).
    /// </summary>
    private async Task<Error?> CheckChosenModelPhotosAsync(Guid userId, MockupModelPhotoConfig chosen, CancellationToken ct)
    {
        var planCheck = await entitlements.RequireFeatureAsync(userId, PlanFeatures.LifestyleMockup, ct);
        if (planCheck.IsFailure) return planCheck.Error;
        if (mockupTemplates is null) return null;
        var ids = chosen.ModelPhotos!.Values.Distinct().ToArray();
        var usable = (await mockupTemplates.FindAsync(x => ids.Contains(x.Id) && x.Kind == MockupRules.ModelKind && x.IsActive == true
            && (x.UserId == null || x.UserId == userId), ct)).Select(x => x.Id).ToHashSet();
        return ids.All(usable.Contains) ? null
            : Error.Validation("A model photo chosen in Apply mock-up is no longer available. Choose another one there.");
    }

    /// <summary>The Generate Video settings of a definition, or null for a workflow without a video.</summary>
    private static GenerateVideoConfig? VideoConfigOf(WorkflowDefinition definition) =>
        definition.Nodes.SingleOrDefault(x => x.Type == "generate-video") is { } node ? WorkflowJson.Config<GenerateVideoConfig>(node) : null;

    private static bool HasVideo(WorkflowRunGroup group) =>
        WorkflowJson.Read<WorkflowDefinition>(group.DefinitionSnapshot).Nodes.Any(x => x.Type == "generate-video");

    private static Error NoVideo() => Error.Validation("This run makes no video, so its designs have no video settings.");

    public async Task PrepareAsync(Guid groupId, bool autoApprove, CancellationToken ct)
    {
        var group = await groups.GetByIdAsync(groupId, ct);
        if (group is null || group.Status != "waiting_for_targets") return;
        try
        {
            if (ownerScopes is null)
            {
                await StoreMockupsAsync(group, ct);
                await FinishPreparingAsync(group, autoApprove, (await MakeModelPhotosAsync(group, ct)).Problems, ct);
            }
            else
            {
                var early = autoApprove && group.BatchJobId is Guid jobId
                    ? await PrepareAsDesignsFinishAsync(group, jobId, ownerScopes, ct) : DesignPass.None;
                if (early.Stopped) return;
                if (early.NothingMade)
                {
                    await SaveNoticeAsync(group, "None of the designs could be made, so the run did not go on. Stop it, then Run again.", ct);
                    return;
                }
                // What is left: every product of a group started after its designs, else only those not made ready above.
                var problems = early.Problems.Concat(await PrepareSideBySideAsync(group, ownerScopes, autoApprove, early.Products, ct)).Distinct().ToArray();
                // Finished in a fresh scope: this one still holds the mock-ups as they were before they were stored.
                await ownerScopes.RunAsync(group.UserId, async services =>
                {
                    await services.GetRequiredService<IWorkflowRunGroupService>().FinishPreparingAsync(groupId, autoApprove, problems, ct);
                    return true;
                });
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            await SaveNoticeAsync(group, "The videos could not be made ready by themselves. Choose Continue to start them.", ct);
            throw;
        }
        finally
        {
            // Told last: the seller's screen reads the group again and must find it no longer being prepared.
            startQueue?.Done(groupId);
            if (notifier != null) await notifier.GroupChangedAsync(groupId, ct);
        }
    }

    public async Task FinishPreparingAsync(Guid groupId, bool autoApprove, IReadOnlyList<string> problems, CancellationToken ct)
    {
        var group = await groups.GetByIdAsync(groupId, ct);
        if (group is null || group.UserId != user.UserId) return;
        await FinishPreparingAsync(group, autoApprove, problems, ct);
    }

    private async Task FinishPreparingAsync(WorkflowRunGroup group, bool autoApprove, IReadOnlyList<string> problems, CancellationToken ct)
    {
        // A run the seller cancelled meanwhile has nothing left to start.
        if (group.Status != "waiting_for_targets") return;
        if (autoApprove) await AutoConfirmAsync(group, problems, ct);
        else if (problems.Count > 0) await SaveNoticeAsync(group, string.Join(" ", problems), ct);
    }

    /// <param name="Products">The products made ready, their model photos tried once: they are left alone afterwards.</param>
    /// <param name="NothingMade">The design job ended without a design.</param>
    /// <param name="Stopped">The seller stopped the run: nothing more is made, or paid for.</param>
    private sealed record DesignPass(IReadOnlySet<Guid> Products, IReadOnlyList<string> Problems, bool NothingMade = false, bool Stopped = false)
    {
        public static readonly DesignPass None = new(new HashSet<Guid>(), []);
    }

    /// <summary>
    /// For a group started while its designs are being made: follows the design job and, as soon as a product has its
    /// design, makes its mock-ups, stores them, makes its model photos and starts its runs, while the other designs are
    /// still being made. Ends with the job. What could not be done here is left to the steps that follow, which make
    /// ready every product not returned. Does nothing for a job already done.
    /// </summary>
    private async Task<DesignPass> PrepareAsDesignsFinishAsync(WorkflowRunGroup group, Guid jobId, IOwnerScopes scopes, CancellationToken ct)
    {
        // Every read and every piece of work has a scope of its own: one kept would go on seeing the rows as it first read them.
        Task<T> Own<T>(Func<IWorkflowRunGroupService, Task<T>> work) =>
            scopes.RunAsync(group.UserId, services => work(services.GetRequiredService<IWorkflowRunGroupService>()));

        var designs = await Own(service => service.ReadDesignsAsync(group.Id, checkPlan: true, ct));
        if (!designs.Waiting || !designs.Designing) return DesignPass.None with { Stopped = !designs.Waiting };

        var early = designs.StartsEarly;
        var seen = new HashSet<Guid>();
        var ready = new HashSet<Guid>();
        var problems = new List<string>();
        var work = new List<Task>();
        using var storing = new SemaphoreSlim(StoreConcurrency);
        // Few photos while the designs are being made, as those ask the same key; the rest once they are made.
        var pace = await PhotosAtOnceAsync(group.UserId, MaximumTargets, ct);
        var whileDesigning = Math.Min(ModelPhotosWhileDesigning, pace.AtOnce);
        using var dressing = new SemaphoreSlim(whileDesigning);
        using var starting = new SemaphoreSlim(1, 1);

        async Task StoreAsync(Guid productId)
        {
            await storing.WaitAsync(ct);
            try { await scopes.RunAsync(group.UserId, services => services.GetRequiredService<IGeneratedMockupSourceService>().ImportAsync(productId, ct)); }
            finally { storing.Release(); }
            if (notifier != null) await notifier.GroupChangedAsync(group.Id, ct);
        }

        async Task DressAsync(PlannedModelPhoto photo)
        {
            await dressing.WaitAsync(ct);
            try
            {
                // Stopped meanwhile: no photo is paid for a run that does not go on.
                if (!(await Own(service => service.ReadDesignsAsync(group.Id, checkPlan: false, ct))).Waiting) return;
                if (await MakePhotoAsync(group, photo, scopes, pace.Pooled, ct) is { } problem) lock (problems) problems.Add(problem);
            }
            finally { dressing.Release(); }
        }

        async Task MakeReadyAsync(Guid productId)
        {
            try
            {
                var plan = await Own(service => service.PlanProductPhotosAsync(group.Id, productId, ct));
                await Task.WhenAll(plan.Photos.Select(DressAsync).Append(StoreAsync(productId)));
                lock (problems)
                {
                    problems.AddRange(plan.Problems);
                    ready.Add(productId);
                }
                if (!early) return;
                await starting.WaitAsync(ct);
                try { await Own(async service => { await service.StartReadyProductAsync(group.Id, productId, ct); return true; }); }
                finally { starting.Release(); }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Not lost: it is made ready, or its runs started, with the others at the end.
                logger?.LogWarning(exception, "Run group {GroupId} could not make product {ProductId} ready while the designs were being made.", group.Id, productId);
            }
        }

        var until = time.GetUtcNow() + DesignsTimeout;
        try
        {
            while (designs.Waiting)
            {
                var made = designs.Ready.Where(id => !seen.Contains(id)).ToArray();
                if (made.Length > 0)
                {
                    var mockups = await scopes.RunAsync(group.UserId, services =>
                        services.GetRequiredService<IMockupTemplateService>().GenerateForFinishedDesignsAsync(jobId, ct));
                    seen.UnionWith(made);
                    if (mockups.IsSuccess) work.AddRange(made.Select(MakeReadyAsync));
                    else logger?.LogWarning("Run group {GroupId} could not make mock-ups while the designs were being made: {Code}.", group.Id, mockups.Error.Code);
                }
                if (!designs.Designing || time.GetUtcNow() >= until) break;
                await Task.Delay(DesignsCheckEvery, time, ct);
                designs = await Own(service => service.ReadDesignsAsync(group.Id, checkPlan: false, ct));
            }
            // The designs no longer ask Ideogram for anything.
            if (pace.AtOnce > whileDesigning) dressing.Release(pace.AtOnce - whileDesigning);
        }
        finally
        {
            await Task.WhenAll(work);
        }
        // The mock-ups of a product left out above are made by the last pass, whoever makes them first.
        if (designs.Waiting)
            await scopes.RunAsync(group.UserId, services => services.GetRequiredService<IMockupTemplateService>().GenerateForFinishedDesignsAsync(jobId, ct));
        return new(ready, problems, designs is { Waiting: true, JobFailed: true }, Stopped: !designs.Waiting);
    }

    public async Task<RunGroupDesigns> ReadDesignsAsync(Guid groupId, bool checkPlan, CancellationToken ct)
    {
        var group = await groups.GetByIdAsync(groupId, ct);
        if (group is null || group.UserId != user.UserId || group.Status != "waiting_for_targets" || group.BatchJobId is not Guid jobId)
            return new(false, false, false, false, []);
        // The job first: a design saved between the two reads is then in the rows of a job that had ended.
        var job = await batchJobs.GetByIdAsync(jobId, ct);
        var rows = await jobProducts.FindAsync(x => x.BatchJobId == jobId && x.ProductId != null, ct);
        // A product is ready once all its rows are done and one of them has an approved design.
        var ready = rows.GroupBy(x => x.ProductId!.Value)
            .Where(x => x.Any(row => row.Status == BatchJobProductStatuses.Approved)
                && x.All(row => row.Status is BatchJobProductStatuses.Approved or BatchJobProductStatuses.Failed or BatchJobProductStatuses.ImageReviewRequired))
            .Select(x => x.Key).ToArray();
        var designing = job is not null && BatchJobStatuses.Active.Contains(job.Status);
        return new(true, designing, job?.Status == BatchJobStatuses.Failed, checkPlan && await StartsWithDesignsAsync(group, rows.Count, ct), ready);
    }

    /// <summary>
    /// <see cref="StartsProductByProductAsync"/> for designs still being made: each product of the job gets one, beside
    /// the photos its products already have that come from no design.
    /// </summary>
    private async Task<bool> StartsWithDesignsAsync(WorkflowRunGroup group, int products, CancellationToken ct)
    {
        var others = (await TargetsAsync(group, includeUnstored: true, ct))
            .Count(x => !x.DesignLabel.StartsWith("Design ", StringComparison.Ordinal));
        return await PlanAllowsRunsAsync(group, products + others, ct);
    }

    public async Task<ModelPhotoPlan> PlanProductPhotosAsync(Guid groupId, Guid productId, CancellationToken ct)
    {
        var group = await groups.GetByIdAsync(groupId, ct);
        return group is null || group.UserId != user.UserId || group.Status != "waiting_for_targets"
            ? ModelPhotoPlan.None : await PlanModelPhotosAsync(group, includeUnstored: true, ct, productId);
    }

    /// <summary>Makes one model photo in a scope of its own and tells the seller's screen; returns why it could not be made.</summary>
    /// <param name="pooled">On the platform's keys: the key pool holds the photo to the key page's limit, not <see cref="ModelPhotoSlots"/>.</param>
    private async Task<string?> MakePhotoAsync(WorkflowRunGroup group, PlannedModelPhoto photo, IOwnerScopes scopes, bool pooled, CancellationToken ct)
    {
        if (!pooled) await ModelPhotoSlots.WaitAsync(ct);
        try
        {
            var generated = await scopes.RunAsync(group.UserId, services => services.GetRequiredService<ILifestyleMockupService>()
                .GenerateForVideoAsync(photo.ProductId, photo.GarmentId, photo.ModelId, ct));
            if (generated.IsFailure) return PhotoProblem(photo, generated.Error);
        }
        finally
        {
            if (!pooled) ModelPhotoSlots.Release();
        }
        if (notifier != null) await notifier.GroupChangedAsync(group.Id, ct);
        return null;
    }

    /// <summary>
    /// Stores the mock-ups and makes the model photos at the same time: both wait on other services (Cloudinary,
    /// Ideogram), so each product's mock-ups and each design's photo get a scope of their own and run side by side. A
    /// photo is made from its design's composite link, so it does not wait for the mock-ups to be stored. The seller's
    /// screen is told as each product's mock-ups are stored and as each photo is made. Returns why photos could not be made.
    /// </summary>
    /// <remarks>
    /// With Mockup Approval on auto, a product whose mock-ups are stored and whose model photos are made starts the runs
    /// of its designs at once (<see cref="StartReadyProductAsync"/>), so its video, listing and publishing do not wait for
    /// the slowest product. The group stays at Mockup Approval meanwhile, and <see cref="FinishPreparingAsync"/> starts
    /// what is left and lets it go on.
    /// </remarks>
    private async Task<IReadOnlyList<string>> PrepareSideBySideAsync(WorkflowRunGroup group, IOwnerScopes scopes, bool autoApprove,
        IReadOnlySet<Guid> done, CancellationToken ct)
    {
        var all = await PlanModelPhotosAsync(group, includeUnstored: true, ct);
        // A product made ready already had its one paid attempt at each photo.
        var plan = new ModelPhotoPlan(all.Photos.Where(photo => !done.Contains(photo.ProductId)).ToArray(), all.Problems);
        var pace = await PhotosAtOnceAsync(group.UserId, plan.Photos.Count, ct);
        var productIds = (await ScopeAsync(group, ct)).Where(id => !done.Contains(id)).ToArray();
        var early = autoApprove && await StartsProductByProductAsync(group, ct);

        // What each product still waits for: its mock-ups being stored and each of its model photos.
        var pending = productIds.ToDictionary(id => id, _ => 1);
        foreach (var photo in plan.Photos)
            if (pending.TryGetValue(photo.ProductId, out var waiting)) pending[photo.ProductId] = waiting + 1;
        // One product starts at a time: each locks the group to add its runs.
        using var starting = new SemaphoreSlim(1, 1);
        async Task ReadyAsync(Guid productId, CancellationToken token)
        {
            if (!early) return;
            lock (pending)
            {
                if (!pending.TryGetValue(productId, out var left)) return;
                pending[productId] = --left;
                if (left > 0) return;
            }
            await starting.WaitAsync(token);
            try
            {
                await scopes.RunAsync(group.UserId, async services =>
                {
                    await services.GetRequiredService<IWorkflowRunGroupService>().StartReadyProductAsync(group.Id, productId, token);
                    return true;
                });
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Not lost: the runs left out here are started with the others at the end.
                logger?.LogWarning(exception, "Run group {GroupId} could not start the runs of product {ProductId} early.", group.Id, productId);
            }
            finally
            {
                starting.Release();
            }
        }

        var storing = Parallel.ForEachAsync(productIds, new ParallelOptions { MaxDegreeOfParallelism = StoreConcurrency, CancellationToken = ct },
            async (productId, token) =>
            {
                await scopes.RunAsync(group.UserId, services => services.GetRequiredService<IGeneratedMockupSourceService>().ImportAsync(productId, token));
                if (notifier != null) await notifier.GroupChangedAsync(group.Id, token);
                await ReadyAsync(productId, token);
            });
        var failed = new string?[plan.Photos.Count];
        var dressing = Parallel.ForEachAsync(Enumerable.Range(0, plan.Photos.Count),
            new ParallelOptions { MaxDegreeOfParallelism = pace.AtOnce, CancellationToken = ct },
            async (index, token) =>
            {
                var photo = plan.Photos[index];
                failed[index] = await MakePhotoAsync(group, photo, scopes, pace.Pooled, token);
                // A photo that could not be made does not hold the product up: its design is left out with the reason.
                await ReadyAsync(photo.ProductId, token);
            });
        await Task.WhenAll(storing, dressing);
        return [.. plan.Problems, .. failed.OfType<string>()];
    }

    /// <summary>
    /// Whether the runs of an automatic group can start product by product: it has designs to make, no more than one run
    /// makes, and the plan allows them all now. Otherwise they start together once every product is ready, as in manual
    /// mode, and a reason not to start is told once, for the whole group.
    /// </summary>
    private async Task<bool> StartsProductByProductAsync(WorkflowRunGroup group, CancellationToken ct)
    {
        // Every design with mock-ups, stored or not: no design gets a run that is not counted here.
        return await PlanAllowsRunsAsync(group, (await TargetsAsync(group, includeUnstored: true, ct)).Count, ct);
    }

    private async Task<bool> PlanAllowsRunsAsync(WorkflowRunGroup group, int designs, CancellationToken ct)
    {
        if (designs is 0 or > MaximumTargets) return false;
        if ((await entitlements.RequireAllowanceAsync(group.UserId, UsageAllowances.FullRuns, cancellationToken: ct)).IsFailure) return false;
        var (_, config) = await SharedConfigAsync(group, ct);
        return config is null || (await VideoPlanChecks.CheckAsync(entitlements, group.UserId, config, designs, ct)).IsSuccess;
    }

    public async Task StartReadyProductAsync(Guid groupId, Guid productId, CancellationToken ct)
    {
        var group = await groups.GetByIdAsync(groupId, ct);
        // A run the seller cancelled meanwhile has nothing left to start.
        if (group is null || group.UserId != user.UserId || group.Status != "waiting_for_targets") return;
        await ApproveWaitingAsync(group, ct, productId);
        // A design that cannot start now is tried again, and its reason kept, when the rest start.
        await ConfirmGroupAsync(groupId, request: null, leaveOutProblems: true, ct, onlyProduct: productId);
    }

    /// <summary>Stores the composited mock-ups of the group's products as video sources, one product after another.</summary>
    private async Task StoreMockupsAsync(WorkflowRunGroup group, CancellationToken ct)
    {
        if (generatedMockups is null) return;
        foreach (var productId in await ScopeAsync(group, ct))
            await generatedMockups.ImportAsync(productId, ct);
    }

    /// <summary>
    /// Mockup Approval in auto mode: approves every design's mock-ups waiting for review (the model photos just made
    /// among them) and starts the videos at once, AI clips included: their cost was shown when the seller pressed Run.
    /// When they cannot start (too many designs, no video left on the plan...), the group waits at Mockup Approval as in
    /// manual mode, with the mock-ups already approved, and says why (<see cref="RunGroupResponse.Notice"/>), starting
    /// with the model photos that could not be made. A design that cannot be made (no model photo for its scene with a
    /// person...) is left out, with the reason, instead of holding up the others.
    /// </summary>
    private async Task<RunGroupResponse> AutoConfirmAsync(WorkflowRunGroup group, IReadOnlyList<string> photoProblems, CancellationToken ct)
    {
        await ApproveWaitingAsync(group, ct);
        // A model photo that could not be made does not hold the run up, but the seller is told why that design has none.
        var confirmed = await ConfirmGroupAsync(group.Id, new(group.Revision), leaveOutProblems: true, ct, notes: photoProblems);
        if (confirmed.IsSuccess) return confirmed.Value;
        return await MapAsync(await SaveNoticeAsync(group, string.Join(" ", photoProblems.Append(confirmed.Error.Message)), ct), ct);
    }

    private const int NoticeLength = 1000;

    private static string Clip(string notice) => notice.Length <= NoticeLength ? notice : notice[..(NoticeLength - 1)] + "…";

    /// <summary>Keeps why the group waits, for the seller to read: the group's message column.</summary>
    private async Task<WorkflowRunGroup> SaveNoticeAsync(WorkflowRunGroup group, string notice, CancellationToken ct)
    {
        var current = await groups.GetByIdAsync(group.Id, ct) ?? group;
        // A run the seller cancelled meanwhile has nothing left to wait for.
        if (current.Status != "waiting_for_targets") return current;
        current.ErrorMessage = Clip(notice);
        current.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await uow.SaveChangesAsync(ct);
        if (notifier != null) await notifier.GroupChangedAsync(current.Id, ct);
        return current;
    }

    /// <summary>Approves, as the owner, every stored mock-up of the group's products (or of one of them) still waiting for review.</summary>
    private async Task ApproveWaitingAsync(WorkflowRunGroup group, CancellationToken ct, Guid? onlyProduct = null)
    {
        var scope = (await ScopeAsync(group, ct)).Where(id => onlyProduct is null || id == onlyProduct).ToArray();
        var stored = await assets.FindAsync(x => scope.Contains(x.ProductId) && x.DeletedAt == null && x.ContentHash != null, ct);
        var replaced = await currentMockups.ReplacedAsync(stored.ToArray(), ct);
        if (MockupAutoApproval.Approve(stored, group.UserId, time.GetUtcNow().UtcDateTime, replaced) > 0) await uow.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Makes the model photo of every design given one on Apply mock-up (<see cref="MockupModelPhotoConfig"/>) or whose
    /// scenes show a person (<see cref="PersonModelPhotos"/>), and that has none: Ideogram dresses the chosen model photo
    /// (else the system's one for the product type) in the design's main mock-up, as an AI lifestyle image is made at
    /// Apply mock-up. Any other design, or one that has a model photo already, is left alone. Returns how many were made
    /// (they wait for review) and, for each design whose photo could not be made (no system model, no mock-up, Ideogram
    /// failing), why: the next Continue tries those again.
    /// </summary>
    private async Task<(int Made, IReadOnlyList<string> Problems)> MakeModelPhotosAsync(WorkflowRunGroup group, CancellationToken ct)
    {
        var plan = await PlanModelPhotosAsync(group, includeUnstored: false, ct);
        var made = 0;
        var problems = plan.Problems.ToList();
        foreach (var photo in plan.Photos)
        {
            var generated = await lifestyle!.GenerateForVideoAsync(photo.ProductId, photo.GarmentId, photo.ModelId, ct);
            if (generated.IsSuccess)
            {
                made++;
                // Told as each photo is made, not once at the end: the design's card swaps its placeholder for the photo
                // and the seller can review it while the next design's photo is still being made.
                if (notifier != null) await notifier.GroupChangedAsync(group.Id, ct);
            }
            else problems.Add(PhotoProblem(photo, generated.Error));
        }
        return (made, problems);
    }

    private static string PhotoProblem(PlannedModelPhoto photo, Error error) => $"{photo.DesignName}: its model photo could not be made. {error.Message}";

    /// <summary>
    /// The model photos the group's designs still need, and why the others cannot have one. A design needs one when Apply
    /// mock-up chose a model photo for its product type (that photo is dressed) or when its scenes show a person (the
    /// system's model photo is dressed, unless one was chosen); a design that has one already needs none.
    /// <paramref name="includeUnstored"/> also takes a design whose mock-ups are composited but not stored yet: its photo is
    /// made from the composite link, while the mock-ups are being stored.
    /// </summary>
    private async Task<ModelPhotoPlan> PlanModelPhotosAsync(WorkflowRunGroup group, bool includeUnstored, CancellationToken ct, Guid? onlyProduct = null)
    {
        if (lifestyle is null || mockupTemplates is null) return ModelPhotoPlan.None;
        var (definition, shared) = await SharedConfigAsync(group, ct);
        var chosen = MockupModelPhotoConfig.From(definition);
        if (shared is null && !chosen.HasChoices) return ModelPhotoPlan.None;
        var overrides = RunTargetConfigResolver.ReadOverrides(group.TargetOverrides);
        bool ShowsPerson(Target target) =>
            shared is not null && PersonModelPhotos.Needs(ConfigFor(shared, overrides.GetValueOrDefault(target.Key), target.Product.Id));
        var targets = (await TargetsAsync(group, includeUnstored, ct))
            .Where(target => onlyProduct is null || target.Product.Id == onlyProduct)
            .ToArray();
        // A scene with a person cannot be filmed for a product nobody wears or carries: said, as nothing else would.
        var problems = targets
            .Where(target => !ProductTraits.GoesOnAPerson(target.Product.ProductType) && ShowsPerson(target) && !PersonModelPhotos.Has(target.Mockups))
            .Select(target => $"{Label(target)}: {ProductTraits.NotOnAPersonMessage(target.Product.ProductType)}")
            .ToList();
        var needing = targets
            .Where(target => PersonModelPhotos.Wanted(target.Product.ProductType, chosen, ShowsPerson(target)) && !PersonModelPhotos.Has(target.Mockups))
            .ToArray();
        if (needing.Length == 0) return problems.Count == 0 ? ModelPhotoPlan.None : new([], problems);

        // The shared library and the seller's own: a photo chosen on Apply mock-up may be either.
        var models = await mockupTemplates.FindAsync(x => (x.UserId == null || x.UserId == group.UserId) && x.Kind == MockupRules.ModelKind
            && x.IsActive == true, ct);
        var photos = new List<PlannedModelPhoto>();
        foreach (var target in needing)
        {
            var model = chosen.For(target.Product.ProductType) is Guid chosenId ? models.FirstOrDefault(x => x.Id == chosenId) : null;
            if (model is null && chosen.For(target.Product.ProductType) is not null)
            {
                problems.Add($"{Label(target)}: the model photo chosen in Apply mock-up is no longer available.");
                if (!ShowsPerson(target)) continue;
            }
            model ??= PersonModelPhotos.DefaultModel(models, target.Product.ProductType);
            if (model is null)
            {
                problems.Add($"{Label(target)}: there is no system model photo for {MockupRules.ModelCategoryOf(target.Product.ProductType)} to put the design on.");
                continue;
            }
            // A stored mock-up when the design has one: storing drops a composite that is already stored, so its link is
            // only used while nothing of the design is stored yet.
            var wearable = target.Mockups.Any(x => x.ContentHash != null) ? target.Mockups.Where(x => x.ContentHash != null) : target.Mockups;
            // One paid attempt per start, from the main mock-up: a failure is tried again on the next Continue, not here.
            var garments = PersonModelPhotos.Garments(wearable);
            if (garments.Count == 0)
            {
                problems.Add($"{Label(target)}: it has no mock-up to put on a model photo.");
                continue;
            }
            photos.Add(new(target.Product.Id, garments[0].Id, model.Id, Label(target)));
        }
        return new(photos, problems);
    }

    public async Task<Result<RunGroupResponse>> GetAsync(Guid groupId, CancellationToken ct)
    {
        var group = await groups.GetByIdAsync(groupId, ct);
        if (group is null || group.UserId != user.UserId) return Result.Failure<RunGroupResponse>(Missing());
        return Result.Success(await MapAsync(group, ct));
    }

    public async Task<Result<IReadOnlyList<RunGroupSummaryResponse>>> ListAsync(Guid workflowId, CancellationToken ct)
    {
        var owned = (await groups.FindAsync(x => x.WorkflowId == workflowId && x.UserId == user.UserId, ct))
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(20).ToArray();
        if (owned.Length == 0) return Result.Success<IReadOnlyList<RunGroupSummaryResponse>>([]);
        var ids = owned.Select(x => x.Id).ToArray();
        var children = (await runs.FindAsync(x => x.RunGroupId.HasValue && ids.Contains(x.RunGroupId.Value), ct))
            .GroupBy(x => x.RunGroupId!.Value).ToDictionary(x => x.Key, x => x.ToArray());
        return Result.Success<IReadOnlyList<RunGroupSummaryResponse>>(owned.Select(group =>
        {
            var own = children.GetValueOrDefault(group.Id) ?? [];
            return new RunGroupSummaryResponse(group.Id, StatusOf(group, own), group.CreatedAt, own.Length, own.Count(x => x.Status == "completed"), group.BatchJobId);
        }).ToArray());
    }

    public async Task<Result<RunGroupResponse>> UpdateOverrideAsync(Guid groupId, UpdateTargetOverrideRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ArtworkGroupKey) || request.ArtworkGroupKey.Length > 100)
            return Result.Failure<RunGroupResponse>(Error.Validation("Choose a design."));
        await using var tx = await uow.BeginTransactionAsync(ct);
        var group = await state.LockRunGroupAsync(groupId, ct);
        if (group is null || group.UserId != user.UserId) return Result.Failure<RunGroupResponse>(Missing());
        if (group.Revision != request.ExpectedRevision) return Result.Failure<RunGroupResponse>(Stale());
        if (group.Status != "waiting_for_targets")
            return Result.Failure<RunGroupResponse>(Error.Conflict("TargetsConfirmed", "The videos have started: change a design's scenes from its own run."));
        if (!HasVideo(group)) return Result.Failure<RunGroupResponse>(NoVideo());
        if (!(await ScopeAsync(group, ct)).Contains(request.ProductId))
            return Result.Failure<RunGroupResponse>(Error.NotFound("ProductNotFound", "Product not found in this run."));

        var scenes = (request.Scenes ?? []).GroupBy(x => x.SceneIndex).Select(x => x.Last()).OrderBy(x => x.SceneIndex).ToArray();
        if (scenes.Any(x => x.SceneIndex is < 0 or > 3))
            return Result.Failure<RunGroupResponse>(Error.Validation("A video has at most four scenes."));
        if (scenes.Length > 0)
        {
            var approved = (await targetConfigs.ApprovedAsync(request.ProductId, request.ArtworkGroupKey, ct)).Select(x => x.Id).ToHashSet();
            if (scenes.Any(x => !approved.Contains(x.MockupId)))
                return Result.Failure<RunGroupResponse>(Error.Validation("Pick an approved mock-up of this design for each scene."));
        }
        var overrides = RunTargetConfigResolver.ReadOverrides(group.TargetOverrides).ToDictionary(x => x.Key, x => x.Value);
        var key = RunTargetConfigResolver.TargetKey(request.ProductId, request.ArtworkGroupKey);
        // The design's own settings, if it has them, stay: only its scene picks change here.
        Store(overrides, key, new TargetOverride(scenes, overrides.GetValueOrDefault(key)?.Config));
        return await SaveOverridesAsync(group, overrides, tx, ct);
    }

    /// <summary>
    /// Gives one design Generate Video settings of its own (scene list, duration, format...), or puts it back on the
    /// workflow's shared ones. Its images are named as the design's own mock-ups; the scene picks it has stay.
    /// </summary>
    public async Task<Result<RunGroupResponse>> UpdateConfigAsync(Guid groupId, UpdateTargetConfigRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ArtworkGroupKey) || request.ArtworkGroupKey.Length > 100)
            return Result.Failure<RunGroupResponse>(Error.Validation("Choose a design."));
        if (request.Config is { } config)
        {
            // Every design of a batch run renders from its own scene list, so settings that fit one product only are refused.
            if (!WorkflowGraphValidator.SupportsBatchVideos(config))
                return Result.Failure<RunGroupResponse>(Error.Validation("A design's own settings have to be a scene list, without the Product on Model pack."));
            if (videoValidator != null && await videoValidator.ValidateForBatchAsync(config, ct) is { IsValid: false } invalid)
                return Result.Failure<RunGroupResponse>(Error.Validation(string.Join(" ", invalid.Errors.Select(x => x.ErrorMessage))));
            // Checked once here, before the group is locked (the check may wait on Gemini): its runs plan from it unchecked.
            if (await moderation.CheckSellerTextsAsync(config, user.UserId!.Value, ModerationSubjects.AiShot, groupId, ct) is { } blocked)
                return Result.Failure<RunGroupResponse>(blocked);
        }
        await using var tx = await uow.BeginTransactionAsync(ct);
        var group = await state.LockRunGroupAsync(groupId, ct);
        if (group is null || group.UserId != user.UserId) return Result.Failure<RunGroupResponse>(Missing());
        if (group.Revision != request.ExpectedRevision) return Result.Failure<RunGroupResponse>(Stale());
        if (group.Status != "waiting_for_targets" && !StoppedAtMockupApproval(group))
            return Result.Failure<RunGroupResponse>(Error.Conflict("TargetsConfirmed", "The videos have started: change a design's video from its own run."));
        if (!HasVideo(group)) return Result.Failure<RunGroupResponse>(NoVideo());
        if (!(await ScopeAsync(group, ct)).Contains(request.ProductId))
            return Result.Failure<RunGroupResponse>(Error.NotFound("ProductNotFound", "Product not found in this run."));

        if ((await runs.FindAsync(x => x.RunGroupId == groupId && x.ProductId == request.ProductId &&
                x.ArtworkGroupKey == request.ArtworkGroupKey, ct)).Count > 0)
            return Result.Failure<RunGroupResponse>(Error.Conflict("TargetsConfirmed", "This design's video has started: save its settings from its own run."));

        var overrides = RunTargetConfigResolver.ReadOverrides(group.TargetOverrides).ToDictionary(x => x.Key, x => x.Value);
        var key = RunTargetConfigResolver.TargetKey(request.ProductId, request.ArtworkGroupKey);
        Store(overrides, key, new TargetOverride(overrides.GetValueOrDefault(key)?.Scenes ?? [], request.Config));
        return await SaveOverridesAsync(group, overrides, tx, ct);
    }

    /// <summary>An override with neither scene picks nor settings of its own is the shared configuration: it is dropped.</summary>
    private static void Store(Dictionary<string, TargetOverride> overrides, string key, TargetOverride next)
    {
        if (next.Scenes.Count == 0 && next.Config is null) overrides.Remove(key);
        else overrides[key] = next;
    }

    private async Task<Result<RunGroupResponse>> SaveOverridesAsync(WorkflowRunGroup group, Dictionary<string, TargetOverride> overrides,
        IUnitOfWorkTransaction tx, CancellationToken ct)
    {
        group.TargetOverrides = WorkflowJson.Write(overrides);
        group.Revision++; group.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (notifier != null) await notifier.GroupChangedAsync(group.Id, ct);
        return Result.Success(await MapAsync(group, ct));
    }

    /// <summary>The settings a design's run renders with: its Generate Video step's input, which a re-render replaces.</summary>
    private static GenerateVideoConfig? RunConfig(IReadOnlyCollection<WorkflowNodeRun>? steps)
    {
        if (steps?.FirstOrDefault(step => step.NodeType == "generate-video") is not { InputSnapshot: { Length: > 2 } input }) return null;
        try { return WorkflowJson.Read<GenerateVideoConfig>(input); }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// The settings one design renders with: its own (set at Mockup Approval), else its product's (set before the run),
    /// else the workflow's shared ones.
    /// </summary>
    private static GenerateVideoConfig ConfigFor(GenerateVideoConfig shared, TargetOverride? picked, Guid productId) =>
        picked?.Config ?? shared.ForProduct(productId);

    /// <summary>The settings the product was given before the run, if any: what its designs show until given their own.</summary>
    private static GenerateVideoConfig? ProductOwn(GenerateVideoConfig? shared, Guid productId) =>
        shared?.ProductConfigs?.ContainsKey(productId) == true ? shared.ForProduct(productId) : null;

    /// <summary>
    /// One design that gets a run: its mock-ups, the video settings resolved for it (null without a video), and the
    /// run it will get.
    /// </summary>
    private sealed record TargetPlan(Target Target, GenerateVideoConfig? Config, WorkflowDefinition Child, WorkflowRun Run);

    /// <summary>
    /// The videos a run group would make now. The AI quote plans these runs before they exist and Confirm stores
    /// them, so the cost the seller confirms belongs to exactly the designs and settings that then render.
    /// </summary>
    /// <param name="leftOut">
    /// When given, a design that cannot be made is left out and its reason added here, so the others still get their
    /// video; it only fails when none can be made. When null, one such design fails the whole run.
    /// </param>
    /// <param name="started">
    /// The runs the group already has (started product by product): their designs are not planned again, and count
    /// towards the most one run makes.
    /// </param>
    /// <param name="onlyProduct">Plans the designs of this product only, and nothing when it has none to start.</param>
    private async Task<Result<IReadOnlyList<TargetPlan>>> PlanTargetsAsync(WorkflowRunGroup group, WorkflowDefinition definition,
        GenerateVideoConfig? shared, DateTime now, CancellationToken ct, List<string>? leftOut = null,
        IReadOnlyCollection<WorkflowRun>? started = null, Guid? onlyProduct = null)
    {
        started ??= [];
        var targets = (await TargetsAsync(group, ct)).Where(x => x.Approved.Count > 0
            && (onlyProduct is null || x.Product.Id == onlyProduct)
            && !started.Any(run => run.ProductId == x.Product.Id && run.ArtworkGroupKey == x.ArtworkGroupKey)).ToArray();
        if (targets.Length == 0 && (started.Count > 0 || onlyProduct is not null))
            return Result.Success<IReadOnlyList<TargetPlan>>([]);
        if (targets.Length == 0)
            return Result.Failure<IReadOnlyList<TargetPlan>>(Error.Conflict("WaitingForInput", shared is null
                ? "Approve at least one mock-up of the designs to continue with."
                : "Approve at least one mock-up of the designs that should get a video."));
        var total = started.Count + targets.Length;
        if (total > MaximumTargets)
            return Result.Failure<IReadOnlyList<TargetPlan>>(Error.Validation(shared is null
                ? $"{total} designs have approved mock-ups; one run continues with at most {MaximumTargets}. Reject the mock-ups of the designs to leave out."
                : $"{total} designs have approved mock-ups; one run makes at most {MaximumTargets} videos. Reject the mock-ups of the designs to leave out."));

        var overrides = RunTargetConfigResolver.ReadOverrides(group.TargetOverrides);
        var plans = new List<TargetPlan>(targets.Length);
        var problems = new List<string>();
        foreach (var target in targets)
        {
            if (shared is null)
            {
                var plain = ForTarget(definition, target.Product.Id, target.ArtworkGroupKey, null);
                plans.Add(new(target, null, plain, ChildRun(group, plain, target, now, started.Count + plans.Count)));
                continue;
            }
            overrides.TryGetValue(target.Key, out var picked);
            var resolved = await targetConfigs.ResolveAsync(group.UserId, target.Product.Id, target.ArtworkGroupKey, ConfigFor(shared, picked, target.Product.Id), picked, ct);
            if (resolved.Error != null) { problems.Add($"{Label(target)}: {resolved.Error}"); continue; }
            var child = ForTarget(definition, target.Product.Id, target.ArtworkGroupKey, resolved.Config);
            plans.Add(new(target, resolved.Config, child, ChildRun(group, child, target, now, started.Count + plans.Count)));
        }
        if (leftOut is not null)
        {
            leftOut.AddRange(problems);
            // A group with runs started already goes on with them when nothing else can start.
            return plans.Count > 0 || started.Count > 0 || onlyProduct is not null
                ? Result.Success<IReadOnlyList<TargetPlan>>(plans)
                : Result.Failure<IReadOnlyList<TargetPlan>>(Error.Validation(string.Join(" ", problems)));
        }
        if (problems.Count > 0)
            return Result.Failure<IReadOnlyList<TargetPlan>>(Error.Validation(string.Join(" ", problems) + " Reject that design's mock-ups to leave it out."));
        return Result.Success<IReadOnlyList<TargetPlan>>(plans);
    }

    private static string Label(Target target) => $"{target.Product.Name} · {target.DesignLabel}";

    private static WorkflowRun ChildRun(WorkflowRunGroup group, WorkflowDefinition child, Target target, DateTime now, int index) => new()
    {
        Id = Guid.NewGuid(), WorkflowId = group.WorkflowId, UserId = group.UserId, ProductId = target.Product.Id,
        RunGroupId = group.Id, ArtworkGroupKey = target.ArtworkGroupKey, WorkflowRevision = group.WorkflowRevision,
        DefinitionSnapshot = WorkflowJson.Write(child), Status = "queued", Revision = 1,
        IdempotencyKey = $"group:{group.Id:N}:{index}", RequestHash = group.RequestHash,
        FirstStartedAt = now, CreatedAt = now.AddTicks(index), UpdatedAt = now
    };

    /// <summary>The videos of a group that makes them; every plan of such a group has its video settings.</summary>
    private static IReadOnlyList<PlannedVideo> ForQuote(IReadOnlyList<TargetPlan> plans) => plans
        .Select(plan => new PlannedVideo(plan.Run, plan.Config!, Label(plan.Target), SourceFingerprint(plan.Target))).ToArray();

    /// <summary>The design's images with their revisions, so a re-made or newly approved image voids a confirmed cost.</summary>
    private static string SourceFingerprint(Target target) => WorkflowJson.Hash(WorkflowJson.Write(target.Approved
        .Concat(target.Frames).OrderBy(asset => asset.Id)
        .Select(asset => new { asset.Id, asset.MetadataRevision, asset.ContentHash }).ToArray()));

    public async Task<Result<AiShotQuoteResponse>> QuoteAiAsync(Guid groupId, RunGroupRevisionRequest request, CancellationToken ct)
    {
        if (quotes is null) return Result.Failure<AiShotQuoteResponse>(Error.Validation("AI video is not available."));
        var group = await groups.GetByIdAsync(groupId, ct);
        if (group is null || group.UserId != user.UserId) return Result.Failure<AiShotQuoteResponse>(Missing());
        if (group.Revision != request.ExpectedRevision) return Result.Failure<AiShotQuoteResponse>(Stale());
        if (group.Status != "waiting_for_targets")
            return Result.Failure<AiShotQuoteResponse>(Error.Conflict("TargetsConfirmed", "The videos of this run have already started."));
        return await QuoteGroupAsync(group, null, ct);
    }

    private async Task<Result<AiShotQuoteResponse>> QuoteGroupAsync(WorkflowRunGroup group, List<string>? leftOut, CancellationToken ct)
    {
        var (definition, config) = await SharedConfigAsync(group, ct);
        if (config is null) return Result.Failure<AiShotQuoteResponse>(NoVideo());
        var started = await runs.FindAsync(x => x.RunGroupId == group.Id, ct);
        var plans = await PlanTargetsAsync(group, definition, config, time.GetUtcNow().UtcDateTime, ct, leftOut, started);
        return plans.IsFailure
            ? Result.Failure<AiShotQuoteResponse>(plans.Error)
            : await quotes!.QuoteBatchAsync(group.Id, ForQuote(plans.Value), ct);
    }

    public async Task<Result<RunGroupResponse>> ConfirmAsync(Guid groupId, RunGroupRevisionRequest request, CancellationToken ct)
    {
        // Started with its designs: going on now would leave out the products whose design is still being made.
        if (await groups.GetByIdAsync(groupId, ct) is { Status: "waiting_for_targets", BatchJobId: Guid jobId } early && early.UserId == user.UserId
            && await batchJobs.GetByIdAsync(jobId, ct) is { } job && BatchJobStatuses.Active.Contains(job.Status))
            return Result.Failure<RunGroupResponse>(Error.Conflict("DesignsNotReady", "The designs of this run are still being made. Continue once they are ready."));
        // A model photo that could not be made when the run started is tried again here. With Mockup Approval on auto it
        // is approved at once, so Continue goes on; in manual mode it waits for the seller's review like the others.
        // Not while the background worker is still making them: Continue is open to the designs whose photos are done,
        // and a second attempt at the others would pay the image provider twice for the same photo.
        if (await groups.GetByIdAsync(groupId, ct) is { Status: "waiting_for_targets" } waiting && waiting.UserId == user.UserId
            && waiting.Revision == request.ExpectedRevision && startQueue?.IsPending(groupId) != true)
        {
            var (made, _) = await MakeModelPhotosAsync(waiting, ct);
            if (made > 0 && MockupAutoApproval.IsAuto(WorkflowJson.Read<WorkflowDefinition>(waiting.DefinitionSnapshot)))
                await ApproveWaitingAsync(waiting, ct);
        }
        return await ConfirmGroupAsync(groupId, request, leaveOutProblems: false, ct);
    }

    /// <param name="request">The revision the seller saw; null when the background starts one product's runs (<paramref name="onlyProduct"/>).</param>
    /// <param name="leaveOutProblems">Makes the videos that can be made and leaves the other designs out (auto mode).</param>
    /// <param name="onlyProduct">
    /// Starts the runs of this product's designs only, and the group keeps waiting at Mockup Approval for the others. The
    /// plan was checked for every design of the group before (StartsProductByProductAsync), so only the features each
    /// design's settings need are checked here.
    /// </param>
    /// <param name="notes">What else the seller is told once the group runs: the model photos that could not be made (auto mode).</param>
    private async Task<Result<RunGroupResponse>> ConfirmGroupAsync(Guid groupId, RunGroupRevisionRequest? request, bool leaveOutProblems,
        CancellationToken ct, Guid? onlyProduct = null, IReadOnlyList<string>? notes = null)
    {
        await using var tx = await uow.BeginTransactionAsync(ct);
        var group = await state.LockRunGroupAsync(groupId, ct);
        if (group is null || group.UserId != user.UserId) return Result.Failure<RunGroupResponse>(Missing());
        if (request is not null && group.Revision != request.ExpectedRevision) return Result.Failure<RunGroupResponse>(Stale());
        if (group.Status != "waiting_for_targets")
            return Result.Failure<RunGroupResponse>(Error.Conflict("TargetsConfirmed", "The videos of this run have already started."));

        var (definition, config) = await SharedConfigAsync(group, ct);
        var now = time.GetUtcNow().UtcDateTime;
        var leftOut = leaveOutProblems ? new List<string>() : null;
        // Runs started product by product while the group was made ready, or before the API restarted.
        var started = await runs.FindAsync(x => x.RunGroupId == group.Id, ct);
        var planned = await PlanTargetsAsync(group, definition, config, now, ct, leftOut, started, onlyProduct);
        if (planned.IsFailure) return Result.Failure<RunGroupResponse>(planned.Error);
        var plans = planned.Value;
        if (onlyProduct is not null && plans.Count == 0) return Result.Success(await MapAsync(group, ct));

        var refused = await CheckPlanAsync(group, config, plans, started, onlyProduct is null, request?.AiShotQuoteToken, ct);
        if (refused is not null)
        {
            // Runs started already go on: only the designs that would start now are left out.
            if (onlyProduct is not null || leftOut is null || !started.Any(Counted)) return Result.Failure<RunGroupResponse>(refused);
            leftOut.Add(refused.Message);
            plans = [];
        }

        foreach (var plan in plans)
        {
            await runs.AddAsync(plan.Run, cancellationToken: ct);
            foreach (var node in plan.Child.Nodes)
                await nodes.AddAsync(ChildNode(plan.Run, node, plan.Target, now), cancellationToken: ct);
        }
        // The group keeps the scene list its videos were made with.
        if (config is not null)
            group.DefinitionSnapshot = WorkflowJson.Write(definition with
            {
                Nodes = definition.Nodes.Select(node => node.Type == "generate-video"
                    ? node with { Config = JsonSerializer.SerializeToElement(config, WorkflowJson.Options) } : node).ToArray()
            });
        group.Revision++; group.UpdatedAt = now;
        // Started one product at a time, the group waits at Mockup Approval until the last one: its exports wait with it.
        if (onlyProduct is null)
        {
            group.Status = "running";
            // What the seller should know about the run that started: designs left out, model photos not made.
            var told = new List<string>();
            if (leftOut is { Count: > 0 }) told.Add("Left out of the run: " + string.Join(" ", leftOut));
            // Also for a design left out for want of its model photo: this says why the photo is missing.
            if (notes is not null) told.AddRange(notes.Distinct());
            group.ErrorMessage = told.Count > 0 ? Clip(string.Join(" ", told)) : null;
        }
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        planner?.Signal();
        if (notifier != null) await notifier.GroupChangedAsync(group.Id, ct);
        return Result.Success(await MapAsync(group, ct));
    }

    /// <summary>
    /// A group stopped while it was at Mockup Approval, possibly with some designs' runs started product by product:
    /// stopping it there keeps no completion time (see <see cref="CancelAsync"/>).
    /// </summary>
    internal static bool StoppedAtMockupApproval(WorkflowRunGroup group) => group is { Status: "cancelled", CompletedAt: null };

    /// <summary>A run that counts against the plan: a stopped or failed one does not (see UsageAllowanceService).</summary>
    private static bool Counted(WorkflowRun run) => run.Status is not ("cancelled" or "failed");

    /// <summary>
    /// Why the seller's plan refuses the runs about to start, or null. The group is one full run however many of its runs
    /// start, so it is not counted again once one of them counts.
    /// </summary>
    /// <param name="countVideos">False when the videos of every design of the group were counted before they started.</param>
    private async Task<Error?> CheckPlanAsync(WorkflowRunGroup group, GenerateVideoConfig? config, IReadOnlyList<TargetPlan> plans,
        IReadOnlyCollection<WorkflowRun> started, bool countVideos, string? quoteToken, CancellationToken ct)
    {
        if (plans.Count == 0) return null;
        if (!started.Any(Counted))
        {
            var fullRun = await entitlements.RequireAllowanceAsync(group.UserId, UsageAllowances.FullRuns, cancellationToken: ct);
            if (fullRun.IsFailure) return fullRun.Error;
        }
        if (config is null) return null;
        if (countVideos)
        {
            var videoCheck = await VideoPlanChecks.CheckAsync(entitlements, group.UserId, config, plans.Count, ct);
            if (videoCheck.IsFailure) return videoCheck.Error;
        }
        // A design or product with settings of its own may need a feature the shared ones do not (landscape output).
        var overrides = RunTargetConfigResolver.ReadOverrides(group.TargetOverrides);
        foreach (var own in plans.Select(plan => ConfigFor(config, overrides.GetValueOrDefault(plan.Target.Key), plan.Target.Product.Id)).Distinct())
        {
            var ownCheck = await VideoPlanChecks.CheckFeaturesAsync(entitlements, group.UserId, own, ct);
            if (ownCheck.IsFailure) return ownCheck.Error;
        }
        // AI clips are billed per second, so the seller confirms what the whole run costs before any of it is rendered.
        if (quotes is not null)
        {
            var consent = await quotes.VerifyBatchAsync(group.Id, ForQuote(plans), quoteToken, ct);
            if (consent.IsFailure) return consent.Error;
        }
        return null;
    }

    public async Task<Result<RunGroupResponse>> CancelAsync(Guid groupId, RunGroupRevisionRequest request, CancellationToken ct)
    {
        await using var tx = await uow.BeginTransactionAsync(ct);
        var group = await state.LockRunGroupAsync(groupId, ct);
        if (group is null || group.UserId != user.UserId) return Result.Failure<RunGroupResponse>(Missing());
        if (group.Revision != request.ExpectedRevision) return Result.Failure<RunGroupResponse>(Stale());
        if (group.Status is "completed" or "cancelled")
            return Result.Failure<RunGroupResponse>(Error.Conflict("RunFinished", "This run is already finished."));
        var now = time.GetUtcNow().UtcDateTime;
        var changed = new List<WorkflowRun>();
        foreach (var child in await runs.FindAsync(x => x.RunGroupId == group.Id, ct))
        {
            if (FinishedRun.Contains(child.Status)) continue;
            // Locked one by one, as an action on the run would: the planner or a worker may hold it.
            var run = await state.LockRunAsync(child.Id, ct);
            if (run is null || FinishedRun.Contains(run.Status)) continue;
            run.Status = "cancelled"; run.CompletedAt = now; run.Revision++; run.UpdatedAt = now;
            foreach (var step in await nodes.FindAsync(x => x.WorkflowRunId == run.Id && x.Status != "succeeded", ct))
            { step.Status = "cancelled"; step.UpdatedAt = now; }
            changed.Add(run);
        }
        // A job of a cancelled run is no longer leased or claimed: the worker's next heartbeat finds the run cancelled.
        foreach (var run in changed)
        {
            foreach (var job in await mediaJobs.FindAsync(x => x.WorkflowRunId == run.Id && (x.Status == "queued" || x.Status == "leased" || x.Status == AiClipPhase.JobStatus || x.Status == DeferredRender.JobStatus), ct))
            { job.Status = "cancelled"; job.LeaseToken = null; }
            if (videos is not null)
                await WorkflowRunStops.EndUnfinishedVideosAsync(videos, run.Id, ct,
                    (await nodes.FindAsync(x => x.WorkflowRunId == run.Id && x.NodeType == "generate-video" && x.Status == "succeeded", ct)).Any());
        }
        // Stopped at Mockup Approval, even with some designs' runs started already, the group has not finished anything:
        // it keeps no completion time, so Resume brings it back there to start the others (StoppedAtMockupApproval).
        var atMockupApproval = group.Status == "waiting_for_targets";
        group.Status = "cancelled"; group.CompletedAt = atMockupApproval ? null : now; group.Revision++; group.UpdatedAt = now;
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (notifier != null)
        {
            foreach (var run in changed) await notifier.RunChangedAsync(run, ct);
            await notifier.GroupChangedAsync(group.Id, ct);
        }
        return Result.Success(await MapAsync(group, ct));
    }

    public async Task<Result<RunGroupResponse>> ContinueReviewAsync(Guid groupId, RunGroupRevisionRequest request, CancellationToken ct)
    {
        if (videos is null) return Result.Failure<RunGroupResponse>(Error.Validation("Video review is not available."));
        await using var tx = await uow.BeginTransactionAsync(ct);
        var group = await state.LockRunGroupAsync(groupId, ct);
        if (group is null || group.UserId != user.UserId) return Result.Failure<RunGroupResponse>(Missing());
        if (group.Revision != request.ExpectedRevision) return Result.Failure<RunGroupResponse>(Stale());
        if (group.Status != "running") return Result.Failure<RunGroupResponse>(NothingToReview());

        var children = (await runs.FindAsync(x => x.RunGroupId == group.Id, ct)).OrderBy(x => x.Id).ToArray();
        var childIds = children.Select(x => x.Id).ToArray();
        // Every video is decided on together: one still being made would otherwise be exported alone later.
        var rendered = (await nodes.FindAsync(x => childIds.Contains(x.WorkflowRunId) && x.NodeType == "generate-video" && x.Status == "succeeded", ct))
            .Select(x => x.WorkflowRunId).ToHashSet();
        if (children.Any(x => !FinishedRun.Contains(x.Status) && !rendered.Contains(x.Id)))
            return Result.Failure<RunGroupResponse>(Error.Conflict("VideosNotReady", "Wait until every video has been made, then continue."));

        var decided = new List<(WorkflowRun Run, WorkflowNodeRun Review)>();
        var undecided = 0;
        // Locked in a fixed order, as each run is locked when it is approved or rejected.
        foreach (var child in children.Where(x => x.Status == "waiting_for_review"))
        {
            var run = await state.LockRunAsync(child.Id, ct);
            if (run is not { Status: "waiting_for_review" }) return Result.Failure<RunGroupResponse>(Stale());
            var review = (await nodes.FindAsync(x => x.WorkflowRunId == run.Id && x.NodeType == "review-video", ct)).Single();
            var video = await videos.GetByIdAsync(WorkflowJson.Read<VideoPointer>(review.OutputSnapshot).VideoId, ct);
            if (video is { ApprovalStatus: "approved" or "rejected" } && DeferredRender.CanBeReviewed(video)) decided.Add((run, review));
            else undecided++;
        }
        if (decided.Count == 0 && undecided == 0) return Result.Failure<RunGroupResponse>(NothingToReview());
        if (undecided > 0)
            return Result.Failure<RunGroupResponse>(Error.Conflict("WaitingForReview",
                $"Approve or reject every video first: {undecided} still {(undecided == 1 ? "waits" : "wait")} for your decision."));

        // Queued again, the planner carries each run on from Review Video: its export waits until every video of the
        // batch has passed review, then packages the product with its video when approved and without it when rejected.
        var now = time.GetUtcNow().UtcDateTime;
        foreach (var (run, review) in decided)
        {
            review.Status = "succeeded"; review.UpdatedAt = now;
            run.Status = "queued"; run.Revision++; run.UpdatedAt = now;
        }
        group.Revision++; group.UpdatedAt = now;
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        planner?.Signal();
        if (notifier != null)
        {
            foreach (var (run, _) in decided) await notifier.RunChangedAsync(run, ct);
            await notifier.GroupChangedAsync(group.Id, ct);
        }
        return Result.Success(await MapAsync(group, ct));
    }

    private static Error NothingToReview() => Error.Conflict("InvalidCheckpoint", "No video of this run is waiting for review.");

    public async Task<Result<RunGroupResponse>> ResumeAsync(Guid groupId, RunGroupRevisionRequest request, CancellationToken ct)
    {
        await using var tx = await uow.BeginTransactionAsync(ct);
        var group = await state.LockRunGroupAsync(groupId, ct);
        if (group is null || group.UserId != user.UserId) return Result.Failure<RunGroupResponse>(Missing());
        if (group.Revision != request.ExpectedRevision) return Result.Failure<RunGroupResponse>(Stale());
        if (group.Status != "cancelled")
            return Result.Failure<RunGroupResponse>(Error.Conflict("InvalidCheckpoint", "Only a stopped run can be resumed."));
        var now = time.GetUtcNow().UtcDateTime;
        var children = await runs.FindAsync(x => x.RunGroupId == group.Id, ct);
        var stopped = children.Where(x => x.Status == "cancelled").ToArray();
        // A stopped run is not counted against the plan (see UsageAllowanceService), so going on with it counts again:
        // as one full run unless a run of the group still counts, and one video per design that has not finished its own.
        var counted = children.Any(x => x.Status is not ("cancelled" or "failed"));
        if (!counted)
        {
            var fullRun = await entitlements.RequireAllowanceAsync(group.UserId, UsageAllowances.FullRuns, cancellationToken: ct);
            if (fullRun.IsFailure) return Result.Failure<RunGroupResponse>(fullRun.Error);
        }
        // Save updates a design's Generate Video input, not the group's original definition. Lock the runs before
        // reading those inputs so the plan check and the planner resume with the same saved settings.
        var stoppedRuns = new List<(WorkflowRun Run, IReadOnlyList<WorkflowNodeRun> Steps)>();
        foreach (var child in stopped)
        {
            var run = await state.LockRunAsync(child.Id, ct);
            if (run is { Status: "cancelled" })
                stoppedRuns.Add((run, await nodes.FindAsync(x => x.WorkflowRunId == run.Id, ct)));
        }
        var toRender = stoppedRuns.Where(x => x.Steps.Any(step => step.NodeType == "generate-video" && step.Status != "succeeded"))
            .Select(x => RunConfig(x.Steps)).OfType<GenerateVideoConfig>().ToArray();
        foreach (var config in toRender)
        {
            var features = await VideoPlanChecks.CheckFeaturesAsync(entitlements, group.UserId, config, ct);
            if (features.IsFailure) return Result.Failure<RunGroupResponse>(features.Error);
        }
        // AI clips have their own billing; only Photo motion videos consume the standard-video allowance.
        var standardCount = toRender.Count(config => config.Mode != "ai_shot");
        if (standardCount > 0)
        {
            var allowance = await entitlements.RequireAllowanceAsync(group.UserId, UsageAllowances.Videos, standardCount, ct);
            if (allowance.IsFailure) return Result.Failure<RunGroupResponse>(allowance.Error);
            var daily = await entitlements.RequireDailyCapacityAsync(group.UserId, PlanFeatures.DailyVideoCap, standardCount, ct);
            if (daily.IsFailure) return Result.Failure<RunGroupResponse>(daily.Error);
        }

        var resumed = new List<WorkflowRun>();
        foreach (var (run, steps) in stoppedRuns)
        {
            // Queued again, the planner carries the run on from the step it stopped at; what it made stays.
            WorkflowRunStops.Reopen(run, steps, now);
            run.Status = "queued"; run.Revision++;
            resumed.Add(run);
        }
        // Stopped at Mockup Approval, the group waits there again, also when some designs' runs had started: the others
        // are started from there, and the exports wait until they are.
        var atMockupApproval = children.Count == 0 || StoppedAtMockupApproval(group);
        group.Status = atMockupApproval ? "waiting_for_targets" : "running";
        group.CompletedAt = null; group.ErrorMessage = null; group.Revision++; group.UpdatedAt = now;
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        // With Mockup Approval on auto it goes on getting ready by itself, as after Run: what was stored or made stays,
        // and the designs without a run start as they are ready. One still being made ready is left to finish.
        if (atMockupApproval && startQueue is not null && MockupAutoApproval.IsAuto(WorkflowJson.Read<WorkflowDefinition>(group.DefinitionSnapshot)))
            startQueue.Enqueue(new(group.Id, group.UserId, AutoApprove: true));
        if (resumed.Count > 0) planner?.Signal();
        if (notifier != null)
        {
            foreach (var run in resumed) await notifier.RunChangedAsync(run, ct);
            await notifier.GroupChangedAsync(group.Id, ct);
        }
        return Result.Success(await MapAsync(group, ct));
    }

    /// <summary>The run's definition with Product Input, Apply mock-up and Generate Video (if any) set for one design.</summary>
    public static WorkflowDefinition ForTarget(WorkflowDefinition definition, Guid productId, string artworkGroupKey, GenerateVideoConfig? config) =>
        definition with
        {
            Nodes = definition.Nodes.Select(node => node.Type switch
            {
                "product-input" => node with { Config = With(node.Config, ("productId", JsonValue.Create(productId.ToString("D")))) },
                "apply-mockup" => node with { Config = With(node.Config, ("mockupIds", new JsonArray()), ("artworkGroupKey", JsonValue.Create(artworkGroupKey))) },
                "generate-video" when config is not null => node with { Config = JsonSerializer.SerializeToElement(config, WorkflowJson.Options) },
                _ => node
            }).ToArray()
        };

    private static JsonElement With(JsonElement config, params (string Name, JsonNode? Value)[] values)
    {
        var node = config.ValueKind == JsonValueKind.Object ? JsonNode.Parse(config.GetRawText())!.AsObject() : new JsonObject();
        foreach (var (name, value) in values) node[name] = value;
        return JsonSerializer.SerializeToElement(node);
    }

    // The steps before the video are done: the design and its mock-ups exist, and the seller approved them.
    private static WorkflowNodeRun ChildNode(WorkflowRun run, WorkflowNode node, Target target, DateTime now)
    {
        var done = node.Type is "product-input" or "apply-mockup" or "approval-gate" || WorkflowCapabilityRegistry.BatchSteps.Contains(node.Type);
        var output = node.Type switch
        {
            "product-input" => WorkflowJson.Write(new { productId = target.Product.Id }),
            "approval-gate" => WorkflowJson.Write(new { mockupIds = target.Approved.Select(x => x.Id), revisions = target.Approved.Select(x => x.MetadataRevision) }),
            _ => "{}"
        };
        return new()
        {
            Id = Guid.NewGuid(), WorkflowRunId = run.Id, NodeId = node.Id, NodeType = node.Type, Status = done ? "succeeded" : "pending",
            Attempt = 1, Progress = done ? 100 : 0, InputSnapshot = node.Config.GetRawText(), OutputSnapshot = output, CreatedAt = now, UpdatedAt = now
        };
    }

    private sealed record Target(string Key, Product Product, string ArtworkGroupKey, string DesignLabel,
        IReadOnlyList<MockupImage> Mockups, IReadOnlyList<MockupImage> Approved, IReadOnlyList<MockupImage> Frames);

    /// <summary>The products whose designs this group makes videos of.</summary>
    private async Task<IReadOnlyCollection<Guid>> ScopeAsync(WorkflowRunGroup group, CancellationToken ct)
    {
        if (group.BatchJobId is Guid jobId)
            return (await jobProducts.FindAsync(x => x.BatchJobId == jobId && x.ProductId != null, ct)).Select(x => x.ProductId!.Value).ToHashSet();
        return (await products.FindAsync(x => x.BatchId == group.BatchId && x.UserId == group.UserId && x.DeletedAt == null, ct)).Select(x => x.Id).ToHashSet();
    }

    /// <summary>Every design of the group's products with at least one mock-up stored as a video source.</summary>
    private Task<IReadOnlyList<Target>> TargetsAsync(WorkflowRunGroup group, CancellationToken ct) => TargetsAsync(group, includeUnstored: false, ct);

    /// <param name="includeUnstored">Also counts the composited mock-ups not stored yet (only their link exists).</param>
    private async Task<IReadOnlyList<Target>> TargetsAsync(WorkflowRunGroup group, bool includeUnstored, CancellationToken ct)
    {
        var scope = (await ScopeAsync(group, ct)).ToArray();
        if (scope.Length == 0) return [];
        var owned = (await products.FindAsync(x => scope.Contains(x.Id) && x.UserId == group.UserId && x.DeletedAt == null, ct)).ToDictionary(x => x.Id);
        // A composite made again after its template changed, or on another template, is listed instead of the one it replaces.
        var stored = await currentMockups.CurrentAsync((await assets.FindAsync(x => scope.Contains(x.ProductId) && x.DeletedAt == null
            && (x.ContentHash != null || (includeUnstored && x.SourceType == MockupSources.Generated && x.MockupImageUrl != null)), ct)).ToArray(), ct);
        var groupedAssets = stored.Where(x => owned.ContainsKey(x.ProductId))
            .GroupBy(x => (x.ProductId, Key: x.ArtworkGroupKey ?? x.ProductId.ToString())).ToArray();
        var designIds = groupedAssets.Select(x => Guid.TryParse(x.Key.Key, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).Distinct().ToArray();
        var designRows = designIds.Length == 0 ? new Dictionary<Guid, DesignImage>()
            : (await designs.FindAsync(x => designIds.Contains(x.Id), ct)).ToDictionary(x => x.Id);
        var designIndexes = designRows.ToDictionary(x => x.Key, x => x.Value.VariationIndex);
        // A product keeps one approved design (Design approval), so only its mock-ups are reviewed here: the ones made
        // from a design chosen earlier stay out. A product without an approved design shows every design not rejected.
        var withApprovedDesign = designRows.Values.Where(x => x.ApprovalStatus == "approved").Select(x => x.ProductId).ToHashSet();
        bool Hidden(Guid productId, string key) =>
            Guid.TryParse(key, out var id) && designRows.TryGetValue(id, out var design)
            && (withApprovedDesign.Contains(productId) ? design.ApprovalStatus != "approved" : design.ApprovalStatus == "rejected");

        var result = new List<Target>();
        foreach (var bucket in groupedAssets)
        {
            if (Hidden(bucket.Key.ProductId, bucket.Key.Key)) continue;
            var frames = bucket.Where(x => AiStudioFrameIdentity.Read(x.Regions) is not null).ToArray();
            var mockups = bucket.Except(frames).ToArray();
            if (mockups.Length == 0) continue;
            var approved = bucket.Where(x => x.ApprovalStatus == "approved" && x.ApprovedRevision == x.MetadataRevision).ToArray();
            var product = owned[bucket.Key.ProductId];
            var label = Guid.TryParse(bucket.Key.Key, out var designId) && designIndexes.TryGetValue(designId, out var variation)
                // Design generation numbers variations from 1 (DesignGenerationService); a row from before that is 0.
                ? $"Design {Math.Max(1, variation)}"
                : bucket.Key.Key == product.Id.ToString() ? "Uploaded photos" : "Other images";
            result.Add(new(RunTargetConfigResolver.TargetKey(product.Id, bucket.Key.Key), product, bucket.Key.Key, label, mockups,
                approved.Where(x => !frames.Contains(x)).ToArray(), frames));
        }
        return result.OrderBy(x => x.Product.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Product.Id)
            .ThenBy(x => x.DesignLabel, StringComparer.Ordinal).ToArray();
    }

    private async Task<RunGroupResponse> MapAsync(WorkflowRunGroup group, CancellationToken ct)
    {
        var children = await runs.FindAsync(x => x.RunGroupId == group.Id, ct);
        var runIds = children.Select(x => x.Id).ToArray();
        var steps = runIds.Length == 0 ? [] : await nodes.FindAsync(x => runIds.Contains(x.WorkflowRunId), ct);
        var stepsByRun = steps.GroupBy(x => x.WorkflowRunId).ToDictionary(x => x.Key, x => x.ToArray());
        var targets = await TargetsAsync(group, ct);
        var waiting = group.Status == "waiting_for_targets" || StoppedAtMockupApproval(group);
        var config = waiting
            ? (await SharedConfigAsync(group, ct)).Config
            : VideoConfigOf(WorkflowJson.Read<WorkflowDefinition>(group.DefinitionSnapshot));
        var overrides = RunTargetConfigResolver.ReadOverrides(group.TargetOverrides);
        var preparing = group.Status == "waiting_for_targets" && group.ErrorMessage is null && startQueue?.IsPending(group.Id) == true;
        var chosenPhotos = waiting ? MockupModelPhotoConfig.From(WorkflowJson.Read<WorkflowDefinition>(group.DefinitionSnapshot)) : MockupModelPhotoConfig.None;

        var rows = new List<RunGroupTargetResponse>(targets.Count);
        foreach (var target in targets)
        {
            var child = children.FirstOrDefault(x => x.ProductId == target.Product.Id && x.ArtworkGroupKey == target.ArtworkGroupKey);
            if (!waiting && child is null) continue;
            overrides.TryGetValue(target.Key, out var picked);
            var hasOverride = picked is { Scenes.Count: > 0 };
            IReadOnlyList<RunGroupScenePreview> scenes = [];
            IReadOnlyList<string> warnings = [];
            string? resolveError = null;
            if (waiting && target.Approved.Count > 0 && config is not null)
            {
                var resolved = await targetConfigs.ResolveAsync(group.UserId, target.Product.Id, target.ArtworkGroupKey, ConfigFor(config, picked, target.Product.Id), picked, ct);
                var byId = target.Approved.Concat(target.Frames).ToDictionary(x => x.Id);
                scenes = resolved.Scenes.Select(scene => new RunGroupScenePreview(scene.SceneIndex, scene.MockupId,
                    scene.MockupId is Guid id && byId.TryGetValue(id, out var asset) ? Preview(asset) : null, scene.Warning, scene.Overridden)).ToArray();
                warnings = resolved.Warnings;
                resolveError = resolved.Error;
            }
            var cover = SceneSourceResolver.Hero(target.Approved) ?? SceneSourceResolver.Hero(target.Mockups);
            var childSteps = child is null ? [] : stepsByRun.GetValueOrDefault(child.Id) ?? [];
            var current = child is null ? null : CurrentStep(childSteps);
            var printifyStep = childSteps.FirstOrDefault(x => x.NodeType == WorkflowCapabilityRegistry.PrintifyStep);
            // Only a design given a model photo on Apply mock-up, or whose scenes show a person, has one to wait for; the
            // others never show a placeholder.
            var modelPhoto = waiting && PersonModelPhotos.Wanted(target.Product.ProductType, chosenPhotos,
                    config is not null && PersonModelPhotos.Needs(ConfigFor(config, picked, target.Product.Id)))
                ? PersonModelPhotos.Has(target.Mockups) ? ModelPhotoStates.Ready : preparing ? ModelPhotoStates.Pending : ModelPhotoStates.Missing
                : null;
            rows.Add(new(target.Key, target.Product.Id, target.Product.Name, target.Product.ProductType, target.ArtworkGroupKey,
                target.DesignLabel, cover is null ? null : Preview(cover), target.Mockups.Count, target.Approved.Count,
                target.Mockups.Count(x => x.ApprovalStatus == "pending"), waiting ? target.Approved.Count > 0 : child is not null,
                hasOverride, scenes, warnings, resolveError, child?.Id, child?.Status, current?.NodeType, current?.Stage, current?.Progress ?? 0,
                child?.ErrorMessage, child is null ? picked?.Config ?? ProductOwn(config, target.Product.Id) : RunConfig(stepsByRun.GetValueOrDefault(child.Id)),
                picked?.Config is not null, child is null ? null : VideoStatusOf(child, childSteps),
                printifyStep is null ? null : new RunGroupStepResponse(printifyStep.Status, printifyStep.Stage, printifyStep.Progress, printifyStep.ErrorMessage,
                    PublishNodeState.WarningsIn(printifyStep.OutputSnapshot)),
                StepOf(childSteps, "generate-video"), StepOf(childSteps, "review-video"), StepOf(childSteps, "export-zip"), modelPhoto,
                // Listing Content is written beside the video once the design's run starts: the canvas shows it from here.
                StepOf(childSteps, "generate-listing"),
                // The publish steps after the video (or after Mockup Approval without one), each shown on its node.
                StepOf(childSteps, "publish-etsy"), StepOf(childSteps, "publish-instagram")));
        }
        var progress = new RunGroupProgress(children.Count, children.Count(x => x.Status == "queued"), children.Count(x => x.Status == "running"),
            children.Count(x => x.Status == "waiting_for_review"), children.Count(x => x.Status == "completed"),
            children.Count(x => x.Status == "failed"), children.Count(x => x.Status == "cancelled"), children.Count(x => x.Status == "waiting_for_input"));
        return new(group.Id, group.WorkflowId, group.BatchId, group.BatchJobId, StatusOf(group, children), group.Revision,
            group.WorkflowRevision, group.CreatedAt, MaximumTargets, rows.Count(x => x.Selected), progress, rows, group.ErrorMessage,
            preparing);
    }

    /// <summary>
    /// The scene list of a group still waiting for its designs: the workflow's saved Generate Video settings, so a
    /// change the seller saves while choosing designs is what the videos use, or the snapshot taken at the start when
    /// the saved settings could not make a video for several designs.
    /// </summary>
    /// <remarks>A group without a video has no scene list: its config is null.</remarks>
    private async Task<(WorkflowDefinition Definition, GenerateVideoConfig? Config)> SharedConfigAsync(WorkflowRunGroup group, CancellationToken ct)
    {
        var definition = WorkflowJson.Read<WorkflowDefinition>(group.DefinitionSnapshot);
        if (VideoConfigOf(definition) is not { } config) return (definition, null);
        if (await workflows.GetByIdAsync(group.WorkflowId, ct) is not { DeletedAt: null } workflow || workflow.Revision == group.WorkflowRevision)
            return (definition, config);
        try
        {
            var latest = WorkflowJson.Read<WorkflowDefinition>(workflow.Definition);
            if (graph.Validate(latest, requireProduct: false) is null &&
                latest.Nodes.SingleOrDefault(x => x.Type == "generate-video") is { } node &&
                WorkflowJson.Config<GenerateVideoConfig>(node) is var saved && WorkflowGraphValidator.SupportsBatchVideos(saved))
                return (definition, saved);
        }
        catch (JsonException) { }
        return (definition, config);
    }

    /// <summary>A running group whose runs have all finished reads as completed.</summary>
    private static string StatusOf(WorkflowRunGroup group, IReadOnlyCollection<WorkflowRun> children) =>
        group.Status == "running" && children.Count > 0 && children.All(x => FinishedRun.Contains(x.Status)) ? "completed" : group.Status;

    // The step the run is at: one of its line (the video) first, since Push to Printify goes its own way beside it.
    private static WorkflowNodeRun? CurrentStep(IReadOnlyList<WorkflowNodeRun> steps) =>
        steps.Where(x => x.Status != "succeeded")
            .OrderBy(x => x.NodeType == WorkflowCapabilityRegistry.PrintifyStep ? 1 : 0)
            .ThenBy(x => Array.IndexOf(WorkflowCapabilityRegistry.RunOrder, x.NodeType) is var order && order < 0 ? int.MaxValue : order)
            .FirstOrDefault();

    private static RunGroupStepResponse? StepOf(IReadOnlyList<WorkflowNodeRun> steps, string type) =>
        steps.FirstOrDefault(x => x.NodeType == type) is { } step
            ? new(step.Status, step.Stage, step.Progress, step.ErrorMessage) : null;

    /// <summary>
    /// The status the run would have for its video alone: its line of steps, without Push to Printify (it runs beside
    /// the video and fails on its own) or Listing Content (it never holds the video up). Null for a run without a video.
    /// </summary>
    internal static string? VideoStatusOf(WorkflowRun run, IReadOnlyList<WorkflowNodeRun> steps)
    {
        if (steps.All(x => x.NodeType != "generate-video")) return null;
        var line = steps.Where(x => x.NodeType != WorkflowCapabilityRegistry.PrintifyStep && x.NodeType != "generate-listing").ToArray();
        if (line.Any(x => x.Status == "failed")) return "failed";
        // A video finished before the run was stopped stays made: stopping it then only stops Push to Printify.
        if (line.All(x => x.Status == "succeeded")) return "completed";
        if (run.Status == "cancelled" || line.Any(x => x.Status == "cancelled")) return "cancelled";
        if (line.Any(x => x.Status == "waiting_for_review")) return "waiting_for_review";
        if (line.Any(x => x.Status == "waiting_for_input")) return "waiting_for_input";
        return run.Status == "queued" ? "queued" : "running";
    }

    private string Preview(MockupImage asset) => storage.SignRead(asset.StorageKey, "image", asset.StorageVersion);

    private static Error Missing() => Error.NotFound("RunGroupNotFound", "Run not found.");
    private static Error WorkflowMissing() => Error.NotFound("WorkflowNotFound", "Workflow not found.");
    private static Error Stale() => Error.Conflict("StaleRevision", "The workflow or run changed. Reload before continuing.");
}
