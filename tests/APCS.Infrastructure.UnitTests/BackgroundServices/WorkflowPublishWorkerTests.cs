using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using APCS.Application.Features.Workflows;
using APCS.Infrastructure.BackgroundServices;
using APCS.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace APCS.Infrastructure.UnitTests.BackgroundServices;

[TestClass]
public sealed class WorkflowPublishWorkerTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly WorkflowPublishQueueChannel queue = new();
    private readonly Publishing publishing = new();

    public TestContext TestContext { get; set; } = null!;

    private WorkflowPublishWorker Create(WorkflowActivitySignal? activity = null)
    {
        var services = new ServiceCollection();
        services.AddScoped<ActingUserContext>();
        services.AddSingleton(publishing);
        services.AddScoped<IWorkflowPublishService, FakePublishService>();
        return new WorkflowPublishWorker(queue, services.BuildServiceProvider(), NullLogger<WorkflowPublishWorker>.Instance, activity)
        {
            FirstSweepAfter = TimeSpan.FromMilliseconds(20),
            SweepEvery = TimeSpan.FromMilliseconds(100),
        };
    }

    [TestMethod]
    public async Task AStepAnotherServerLeftRunning_IsFoundAtTheNextSweep_WhileARunStillHasOneToStart()
    {
        using var worker = Create(new WorkflowActivitySignal());
        var step = Guid.NewGuid();
        publishing.Ahead = true;
        await worker.StartAsync(TestContext.CancellationToken);
        try
        {
            await Publishing.WaitUntilAsync(() => publishing.Sweeps >= 2);

            // Advanced and left by a server that cannot read the seller's Instagram connection: nothing was queued here.
            publishing.Unfinished.Enqueue(step);
            await Publishing.WaitUntilAsync(() => publishing.Working.ContainsKey(step));
            publishing.Working.Should().ContainKey(step, "the sweep picks up a step another server left running");
        }
        finally
        {
            publishing.Unfinished.Clear();
            publishing.Finish(step);
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [TestMethod]
    public async Task NothingUnfinishedOrAhead_StopsLookingUntilAStepIsQueued()
    {
        using var worker = Create(new WorkflowActivitySignal());
        await worker.StartAsync(TestContext.CancellationToken);
        try
        {
            await Publishing.WaitUntilAsync(() => publishing.Sweeps == 1);
            await Task.Delay(400, TestContext.CancellationToken);
            publishing.Sweeps.Should().Be(1, "an idle database is left alone");
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [TestMethod]
    public async Task Steps_AreWorkedOnUpToThreeAtOnce_AndTheNextWhenOneEnds()
    {
        using var worker = Create();
        var steps = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        await worker.StartAsync(TestContext.CancellationToken);
        try
        {
            foreach (var step in steps) queue.Enqueue(step);

            await Publishing.WaitUntilAsync(() => publishing.Working.Count == WorkflowPublishWorker.MaxParallel);
            await Task.Delay(200, TestContext.CancellationToken);
            publishing.Working.Keys.Should().BeEquivalentTo(steps.Take(3), "a batch no longer waits for one product at a time");

            publishing.Finish(steps[0]);
            await Publishing.WaitUntilAsync(() => publishing.Working.ContainsKey(steps[3]));
            foreach (var step in steps[1..]) publishing.Finish(step);
            await Publishing.WaitUntilAsync(() => publishing.Passes.Count == 4);
            publishing.MostAtOnce.Should().Be(WorkflowPublishWorker.MaxParallel);
        }
        finally
        {
            foreach (var step in steps) publishing.Finish(step);
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [TestMethod]
    public async Task AStepQueuedAgainWhileWorkedOn_IsNotWorkedOnTwiceAtOnce_ButTakenAgainAfterwards()
    {
        using var worker = Create();
        var step = Guid.NewGuid();
        await worker.StartAsync(TestContext.CancellationToken);
        try
        {
            queue.Enqueue(step);
            await Publishing.WaitUntilAsync(() => publishing.Working.ContainsKey(step));

            // Retried by the seller, or found by recovery, while Printify is still making its product.
            queue.Enqueue(step);
            await Task.Delay(300, TestContext.CancellationToken);
            publishing.Passes.Should().ContainSingle("a second pass at once would make the product twice");

            publishing.Finish(step);
            await Publishing.WaitUntilAsync(() => publishing.Passes.Count == 2);
            publishing.MostAtOnce.Should().Be(1);
        }
        finally
        {
            publishing.Finish(step);
            await worker.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>What the fake publish service saw: each pass waits until the test finishes it.</summary>
    private sealed class Publishing
    {
        private readonly ConcurrentDictionary<Guid, TaskCompletionSource> finish = new();
        private int atOnce;

        public ConcurrentDictionary<Guid, byte> Working { get; } = new();
        public ConcurrentQueue<Guid> Passes { get; } = new();
        public int MostAtOnce { get; private set; }
        public ConcurrentQueue<Guid> Unfinished { get; } = new();
        public bool Ahead { get; set; }
        private int sweeps;
        public int Sweeps => Volatile.Read(ref sweeps);
        public void Swept() => Interlocked.Increment(ref sweeps);

        public async Task WorkAsync(Guid step)
        {
            Passes.Enqueue(step);
            Working[step] = 0;
            var now = Interlocked.Increment(ref atOnce);
            lock (this) MostAtOnce = Math.Max(MostAtOnce, now);
            await finish.GetOrAdd(step, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
            finish.TryRemove(step, out _);
            Working.TryRemove(step, out _);
            Interlocked.Decrement(ref atOnce);
        }

        public void Finish(Guid step) => finish.GetOrAdd(step, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();

        public static async Task WaitUntilAsync(Func<bool> condition)
        {
            var until = DateTime.UtcNow + Patience;
            while (!condition())
            {
                if (DateTime.UtcNow > until) throw new TimeoutException("The worker did not get there.");
                await Task.Delay(10);
            }
        }
    }

    private sealed class FakePublishService(Publishing publishing) : IWorkflowPublishService
    {
        public Task<Guid?> OwnerOfAsync(Guid nodeRunId, CancellationToken cancellationToken) => Task.FromResult<Guid?>(Guid.Empty);

        public async Task<TimeSpan?> ProcessAsync(Guid nodeRunId, CancellationToken cancellationToken)
        {
            await publishing.WorkAsync(nodeRunId);
            return null;
        }

        public Task<IReadOnlyList<Guid>> UnfinishedAsync(CancellationToken cancellationToken)
        {
            publishing.Swept();
            return Task.FromResult<IReadOnlyList<Guid>>(publishing.Unfinished.ToList());
        }

        public Task<bool> AnyAheadAsync(TimeSpan window, CancellationToken cancellationToken) => Task.FromResult(publishing.Ahead);
    }
}
