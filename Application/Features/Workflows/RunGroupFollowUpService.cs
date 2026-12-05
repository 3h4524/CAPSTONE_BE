using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.BackgroundJobs;
using APCS.Application.Abstractions.Persistence;
using APCS.Common.Models;
using APCS.Domain.Entities;

namespace APCS.Application.Features.Workflows;

public interface IRunGroupFollowUpService
{
    /// <summary>What a follow-up of the finished run group would run: the steps added to the saved workflow since, and for which designs.</summary>
    Task<Result<RunGroupFollowUpResponse>> PreviewAsync(Guid groupId, CancellationToken ct);

    /// <summary>
    /// Runs the steps added to the saved workflow since the run group was made, for the designs it finished. The new
    /// group's runs keep every step the earlier runs did, as they ended, and only the new steps run.
    /// </summary>
    Task<Result<RunGroupResponse>> StartAsync(Guid groupId, StartRunGroupFollowUpRequest request, CancellationToken ct);
}

/// <summary>
/// A finished run keeps the workflow it was made with: a step the seller adds afterwards (Push to Instagram, Publish to
/// Etsy...) is not part of it. Running the workflow again would make the listing, the video and the exports again and pay
/// for them twice, so the new steps run in a follow-up instead: a new run group with one run per design the finished
/// group completed (<see cref="WorkflowRun.ParentRunId"/> pointing at that design's earlier run). Each run copies the
/// earlier run's steps as they ended and only the steps that are new are pending; the planner then takes the runs as
/// it takes any queued run of a group, and the runtime skips what is done. The earlier runs are left as they were.
/// </summary>
/// <remarks>
/// Only steps that make nothing paid again can be added (<see cref="AddableSteps"/>): a video's cost is confirmed when a
/// run starts, so adding Generate Video is refused. A step the earlier run already had keeps its result even when its
/// settings changed since; it is not run again. A follow-up does not count as another full run (UsageAllowanceService).
/// </remarks>
public sealed class RunGroupFollowUpService(ICurrentUser user, IRepository<Workflow> workflows, IRepository<WorkflowRunGroup> groups,
    IRepository<WorkflowRun> runs, IRepository<WorkflowNodeRun> nodes, IRepository<Product> products, IWorkflowStateRepository state,
    IUnitOfWork uow, WorkflowGraphValidator graph, WorkflowPublishConnections publishConnections, IWorkflowRunGroupService runGroups,
    TimeProvider time, IRunGroupPlannerQueue? planner = null, IWorkflowRunNotifier? notifier = null) : IRunGroupFollowUpService
{
    /// <summary>The steps a follow-up may add: none makes the design, its mock-ups or its video again.</summary>
    public static readonly string[] AddableSteps = ["generate-listing", "export-zip", .. WorkflowCapabilityRegistry.PublishSteps];

    /// <summary>Steps that make a video, which a follow-up cannot add.</summary>
    private static readonly string[] VideoSteps = ["generate-video", "review-video"];

    private static readonly string[] FinishedRun = ["completed", "failed", "cancelled"];

    private const int NoticeLength = 1000;

    /// <summary>A design's finished run and its steps, which the follow-up run copies.</summary>
    private sealed record EarlierRun(WorkflowRun Run, IReadOnlyList<WorkflowNodeRun> Steps)
    {
        public bool Lacks(string type) => Steps.All(step => step.NodeType != type);
    }

    private sealed record Plan(WorkflowRunGroup Group, Workflow Workflow, WorkflowDefinition Definition, IReadOnlyList<WorkflowNode> NewNodes,
        IReadOnlyList<EarlierRun> Earlier, IReadOnlyList<string> LeftOut);

    public async Task<Result<RunGroupFollowUpResponse>> PreviewAsync(Guid groupId, CancellationToken ct)
    {
        var planned = await PlanAsync(groupId, null, ct);
        if (planned.IsFailure) return Result.Failure<RunGroupFollowUpResponse>(planned.Error);
        var plan = planned.Value;
        return Result.Success(new RunGroupFollowUpResponse(plan.NewNodes.Select(node => node.Type).ToArray(),
            plan.NewNodes.Select(Label).ToArray(), plan.Earlier.Count, plan.LeftOut, plan.Workflow.Revision));
    }

    public async Task<Result<RunGroupResponse>> StartAsync(Guid groupId, StartRunGroupFollowUpRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 100)
            return Fail(Error.Validation("Provide an idempotency key of 1–100 characters."));
        var userId = user.UserId!.Value;
        WorkflowRunGroup group;
        await using (var tx = await uow.BeginTransactionAsync(ct))
        {
            // Under the owner's lock, as a Run is: pressed twice, the second finds the runs the first made (AlreadyFollowedUp).
            await state.LockOwnerAsync(userId, ct);
            var requestHash = WorkflowJson.Hash(WorkflowJson.Write(new { followUpOf = groupId, request.ExpectedWorkflowRevision }));
            var existing = (await groups.FindAsync(x => x.UserId == userId && x.IdempotencyKey == request.IdempotencyKey, ct)).SingleOrDefault();
            if (existing is not null)
                return existing.RequestHash == requestHash
                    ? await runGroups.GetAsync(existing.Id, ct)
                    : Fail(Error.Conflict("IdempotencyConflict", "Key was used for another request."));

            var planned = await PlanAsync(groupId, request.ExpectedWorkflowRevision, ct);
            if (planned.IsFailure) return Fail(planned.Error);
            var plan = planned.Value;
            if (plan.NewNodes.Count == 0) return Fail(NothingNew());
            // Publishing comes last: a shop that is not connected stops the follow-up here, as it stops a Run.
            if (await publishConnections.CheckAsync(plan.Definition with { Nodes = plan.NewNodes }, ct) is { } connection)
                return Fail(connection);

            var now = time.GetUtcNow().UtcDateTime;
            group = new WorkflowRunGroup
            {
                Id = Guid.NewGuid(), WorkflowId = plan.Group.WorkflowId, UserId = userId, BatchId = plan.Group.BatchId,
                BatchJobId = plan.Group.BatchJobId, WorkflowRevision = plan.Workflow.Revision,
                DefinitionSnapshot = WorkflowJson.Write(WithEarlierVideo(plan.Definition, plan.Group)),
                TargetOverrides = plan.Group.TargetOverrides, Status = "running", Revision = 1,
                IdempotencyKey = request.IdempotencyKey, RequestHash = requestHash,
                ErrorMessage = plan.LeftOut.Count > 0 ? Clip("Left out of the run: " + string.Join(" ", plan.LeftOut)) : null,
                CreatedAt = now, UpdatedAt = now
            };
            await groups.AddAsync(group, cancellationToken: ct);
            for (var index = 0; index < plan.Earlier.Count; index++)
            {
                var earlier = plan.Earlier[index];
                var (run, definition) = FollowUpRun(group, earlier, plan.Definition, now, index);
                await runs.AddAsync(run, cancellationToken: ct);
                foreach (var node in definition.Nodes)
                    await nodes.AddAsync(FollowUpStep(run, node, earlier, now), cancellationToken: ct);
            }
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        planner?.Signal();
        if (notifier is not null) await notifier.GroupChangedAsync(group.Id, ct);
        return await runGroups.GetAsync(group.Id, ct);
    }

    private async Task<Result<Plan>> PlanAsync(Guid groupId, long? expectedWorkflowRevision, CancellationToken ct)
    {
        var group = await groups.GetByIdAsync(groupId, ct);
        if (group is null || group.UserId != user.UserId)
            return Result.Failure<Plan>(Error.NotFound("RunGroupNotFound", "Run not found."));
        if (group.Status == "cancelled")
            return Result.Failure<Plan>(Error.Conflict("RunStopped", "This run was stopped. Resume it to finish it first."));
        var children = await runs.FindAsync(x => x.RunGroupId == group.Id, ct);
        if (group.Status != "running" || children.Count == 0 || children.Any(x => !FinishedRun.Contains(x.Status)))
            return Result.Failure<Plan>(Error.Conflict("RunNotFinished", "This run is still going. Run the new steps once it has finished."));
        var childIds = children.Select(x => x.Id).ToArray();
        // Followed up once already: a second follow-up would publish the same designs twice.
        if ((await runs.FindAsync(x => x.ParentRunId != null && childIds.Contains(x.ParentRunId.Value), ct)).Count > 0)
            return Result.Failure<Plan>(Error.Conflict("AlreadyFollowedUp",
                "These designs already went on in a later run. Open the latest run of this workflow instead."));

        var workflow = await workflows.GetByIdAsync(group.WorkflowId, ct);
        if (workflow is null || workflow.UserId != group.UserId || workflow.DeletedAt != null)
            return Result.Failure<Plan>(Error.NotFound("WorkflowNotFound", "Workflow not found."));
        if (expectedWorkflowRevision is { } expected && workflow.Revision != expected)
            return Result.Failure<Plan>(Error.Conflict("StaleRevision", "The workflow or run changed. Reload before continuing."));
        var definition = WorkflowJson.Read<WorkflowDefinition>(workflow.Definition);
        if (graph.Validate(definition, requireProduct: false) is { } invalid) return Result.Failure<Plan>(invalid);

        var steps = (await nodes.FindAsync(x => childIds.Contains(x.WorkflowRunId), ct))
            .GroupBy(x => x.WorkflowRunId).ToDictionary(x => x.Key, x => (IReadOnlyList<WorkflowNodeRun>)x.ToArray());
        var completed = children.Where(x => x.Status == "completed").OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => new EarlierRun(x, steps.GetValueOrDefault(x.Id) ?? [])).ToArray();
        // A video's cost is confirmed when a run starts, so a design whose run made none does not get one here.
        if (definition.Nodes.FirstOrDefault(node => VideoSteps.Contains(node.Type) && completed.Any(run => run.Lacks(node.Type))) is { } video)
            return Result.Failure<Plan>(Error.Validation(
                $"{Label(video)} makes a new video, so it can't be added to a run that has finished. Remove it to run the other new steps."));

        var newNodes = definition.Nodes
            .Where(node => AddableSteps.Contains(node.Type) && completed.Any(run => run.Lacks(node.Type)))
            .OrderBy(node => Array.IndexOf(WorkflowCapabilityRegistry.RunOrder, node.Type)).ToArray();
        var earlier = completed.Where(run => newNodes.Any(node => run.Lacks(node.Type))).ToArray();
        IReadOnlyList<string> leftOut = [];
        var unfinished = children.Where(x => x.Status != "completed").ToArray();
        if (newNodes.Length > 0 && unfinished.Length > 0)
        {
            var productIds = unfinished.Select(x => x.ProductId).Distinct().ToArray();
            var names = (await products.FindAsync(x => productIds.Contains(x.Id), ct)).ToDictionary(x => x.Id, x => x.Name);
            leftOut = unfinished.Select(run => $"{names.GetValueOrDefault(run.ProductId) ?? "A design"}: its run "
                + (run.Status == "failed" ? "failed, so retry its failed step first." : "was stopped.")).ToArray();
        }
        return Result.Success(new Plan(group, workflow, definition, newNodes, earlier, leftOut));
    }

    /// <summary>
    /// The design's run in the follow-up: the saved workflow set for the design, with the video settings its earlier run
    /// rendered with (the video is not made again).
    /// </summary>
    private static (WorkflowRun Run, WorkflowDefinition Definition) FollowUpRun(WorkflowRunGroup group, EarlierRun earlier,
        WorkflowDefinition definition, DateTime now, int index)
    {
        var generate = earlier.Steps.FirstOrDefault(x => x.NodeType == "generate-video");
        var video = generate is null ? null : WorkflowJson.Read<GenerateVideoConfig>(generate.InputSnapshot);
        var parent = earlier.Run;
        var child = WorkflowRunGroupService.ForTarget(definition, parent.ProductId, parent.ArtworkGroupKey ?? parent.ProductId.ToString(), video);
        var run = new WorkflowRun
        {
            Id = Guid.NewGuid(), WorkflowId = group.WorkflowId, UserId = group.UserId, ProductId = parent.ProductId,
            RunGroupId = group.Id, ArtworkGroupKey = parent.ArtworkGroupKey, ParentRunId = parent.Id,
            WorkflowRevision = group.WorkflowRevision, DefinitionSnapshot = WorkflowJson.Write(child), Status = "queued", Revision = 1,
            IdempotencyKey = $"follow-up:{group.Id:N}:{index}", RequestHash = group.RequestHash,
            FirstStartedAt = now, CreatedAt = now.AddTicks(index), UpdatedAt = now
        };
        return (run, child);
    }

    /// <summary>
    /// A step of the follow-up run: the earlier run's step of the same type as it ended (with what it made), or, for a step
    /// that is new, pending when it is one to run and done otherwise (a design step placed on the canvas since).
    /// </summary>
    private static WorkflowNodeRun FollowUpStep(WorkflowRun run, WorkflowNode node, EarlierRun earlier, DateTime now)
    {
        if (earlier.Steps.FirstOrDefault(x => x.NodeType == node.Type) is { } done)
            return new()
            {
                Id = Guid.NewGuid(), WorkflowRunId = run.Id, NodeId = node.Id, NodeType = node.Type, Status = done.Status,
                Attempt = done.Attempt, InputSnapshot = done.InputSnapshot, OutputSnapshot = done.OutputSnapshot, Stage = done.Stage,
                Progress = done.Progress, ErrorMessage = done.ErrorMessage, CreatedAt = now, UpdatedAt = now
            };
        var toRun = AddableSteps.Contains(node.Type);
        return new()
        {
            Id = Guid.NewGuid(), WorkflowRunId = run.Id, NodeId = node.Id, NodeType = node.Type, Status = toRun ? "pending" : "succeeded",
            Attempt = 1, Progress = toRun ? 0 : 100, InputSnapshot = node.Config.GetRawText(),
            OutputSnapshot = node.Type == "product-input" ? WorkflowJson.Write(new { productId = run.ProductId }) : "{}",
            CreatedAt = now, UpdatedAt = now
        };
    }

    /// <summary>The saved workflow, with the scene list the earlier group's videos were made with, which the group keeps.</summary>
    private static WorkflowDefinition WithEarlierVideo(WorkflowDefinition definition, WorkflowRunGroup earlier)
    {
        var video = WorkflowJson.Read<WorkflowDefinition>(earlier.DefinitionSnapshot).Nodes.FirstOrDefault(x => x.Type == "generate-video");
        return video is null ? definition : definition with
        {
            Nodes = definition.Nodes.Select(node => node.Type == "generate-video" ? node with { Config = video.Config } : node).ToArray()
        };
    }

    private static string Label(WorkflowNode node) => string.IsNullOrWhiteSpace(node.Label) ? node.Type : node.Label;

    private static string Clip(string notice) => notice.Length <= NoticeLength ? notice : notice[..(NoticeLength - 1)] + "…";

    private static Error NothingNew() =>
        Error.Conflict("NothingNew", "Every step of this workflow has already run for these designs. Add new products to the batch to run again.");

    private static Result<RunGroupResponse> Fail(Error error) => Result.Failure<RunGroupResponse>(error);
}
