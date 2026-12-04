using APCS.Application.Abstractions.BackgroundJobs;
using APCS.Application.Features.Workflows;
using APCS.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace APCS.Infrastructure.BackgroundServices;

/// <summary>
/// Processes the publish steps of workflow runs, up to <see cref="MaxParallel"/> at once and never one step twice at
/// once, each in a fresh scope that acts as the run's owner, so the Printify and Etsy use cases see the seller they
/// serve. Steps of one seller run side by side too; <see cref="APCS.Application.Features.Shops.ListingPaceReservations"/>
/// keeps them within the shop's listing pace together. Steps left running by a restart are found again
/// at start, then every few minutes while any is unfinished; with none, the recovery waits for
/// <see cref="WorkflowActivitySignal.Publish"/> instead of querying an idle database.
/// </summary>
public sealed class WorkflowPublishWorker(
    WorkflowPublishQueueChannel queue,
    IServiceProvider services,
    ILogger<WorkflowPublishWorker> logger,
    WorkflowActivitySignal? activity = null) : BackgroundService
{
    private const int MaxConcurrentPublishes = 3;
    private static readonly TimeSpan RecoverEvery = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How many steps are worked on at once. Each mostly waits on Printify (uploading the design, making the product),
    /// so a batch no longer queues behind one product; three stay well within Printify's request limits.
    /// </summary>
    internal const int MaxParallel = 3;

    private readonly SemaphoreSlim slots = new(MaxParallel, MaxParallel);

    // The steps being worked on, each with whether it was queued again meanwhile (retried, or found by recovery).
    private readonly Dictionary<Guid, bool> working = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _ = RecoverAsync(stoppingToken);
        var consumers = Enumerable.Range(0, MaxConcurrentPublishes).Select(_ => ConsumeAsync(stoppingToken));
        await Task.WhenAll(consumers);
    }

    private async Task ConsumeAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            Guid nodeRunId;
            try
            {
                await slots.WaitAsync(stoppingToken);
                nodeRunId = await queue.DequeueAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            lock (working)
            {
                // Already being worked on: it is taken again once that pass ends, so two passes never make two products.
                if (!working.TryAdd(nodeRunId, false))
                {
                    working[nodeRunId] = true;
                    slots.Release();
                    continue;
                }
            }
            _ = Task.Run(() => WorkOnAsync(nodeRunId, stoppingToken), CancellationToken.None);
        }
    }

    private async Task WorkOnAsync(Guid nodeRunId, CancellationToken stoppingToken)
    {
        try
        {
            using var scope = services.CreateScope();
            var publish = scope.ServiceProvider.GetRequiredService<IWorkflowPublishService>();
            if (await publish.OwnerOfAsync(nodeRunId, stoppingToken) is not { } ownerId)
                return;
            scope.ServiceProvider.GetRequiredService<ActingUserContext>().ActAs(ownerId);
            if (await publish.ProcessAsync(nodeRunId, stoppingToken) is { } wait)
                queue.Enqueue(nodeRunId, wait);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping: the step stays running and is found again at the next start.
        }
        catch (Exception exception)
        {
            // The step stays running and the next recovery pass tries it again.
            logger.LogError(exception, "Publish step {NodeRunId} could not be processed.", nodeRunId);
        }
        finally
        {
            bool again;
            lock (working)
            {
                again = working[nodeRunId];
                working.Remove(nodeRunId);
            }
            if (again && !stoppingToken.IsCancellationRequested) queue.Enqueue(nodeRunId);
            slots.Release();
        }
    }

    private async Task RecoverAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                var seen = activity?.Publish.Version ?? 0;
                var unfinished = true;
                try
                {
                    using var scope = services.CreateScope();
                    var steps = await scope.ServiceProvider.GetRequiredService<IWorkflowPublishService>().UnfinishedAsync(stoppingToken);
                    foreach (var nodeRunId in steps)
                        queue.Enqueue(nodeRunId);
                    unfinished = steps.Count > 0;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogWarning(exception, "Looking for unfinished publish steps failed.");
                }
                // Nothing to recover: a newly queued step wakes this; it is looked at once it has had time to fail.
                if (activity is not null && !unfinished)
                    await activity.Publish.WaitAsync(seen, WorkflowActivitySignal.IdleSafetyCheck, stoppingToken);
                await Task.Delay(RecoverEvery, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
    }
}
