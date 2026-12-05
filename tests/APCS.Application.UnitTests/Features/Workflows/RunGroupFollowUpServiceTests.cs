using System.Text.Json;
using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.BackgroundJobs;
using APCS.Application.Features.Shops.Common;
using APCS.Application.Features.Workflows;
using APCS.Application.UnitTests.TestSupport;
using APCS.Domain.Entities;
using FluentAssertions;
using Moq;

namespace APCS.Application.UnitTests.Features.Workflows;

[TestClass]
public sealed class RunGroupFollowUpServiceTests
{
    [TestMethod]
    public async Task PreviewAsync_StepAddedAfterTheRunFinished_ListsItForEveryFinishedDesign()
    {
        var data = new FollowUpTestData();
        var earlier = data.FinishedGroup();
        data.AddInstagram();

        var result = await data.Service.PreviewAsync(earlier.Id, default);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        result.Value.NewSteps.Should().Equal("publish-instagram");
        result.Value.NewStepLabels.Should().Equal("Push to Instagram");
        result.Value.Runs.Should().Be(2);
        result.Value.LeftOut.Should().BeEmpty();
        result.Value.WorkflowRevision.Should().Be(5);
    }

    [TestMethod]
    public async Task PreviewAsync_NothingAdded_ListsNoStep()
    {
        var data = new FollowUpTestData();
        var earlier = data.FinishedGroup();

        var result = await data.Service.PreviewAsync(earlier.Id, default);

        result.IsSuccess.Should().BeTrue();
        result.Value.NewSteps.Should().BeEmpty();
    }

    [TestMethod]
    public async Task StartAsync_NewStep_RunsOnlyItAndKeepsWhatTheEarlierRunsDid()
    {
        var data = new FollowUpTestData();
        var earlier = data.FinishedGroup();
        data.AddInstagram();
        var earlierRuns = data.Base.RunRows.ToArray();

        var result = await data.Service.StartAsync(earlier.Id, new(5, "follow-up-1"), default);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        var group = data.Base.RunGroupRows.Single(x => x.Id != earlier.Id);
        group.Status.Should().Be("running");
        group.WorkflowRevision.Should().Be(5);
        group.BatchId.Should().Be(earlier.BatchId);
        var followUps = data.Base.RunRows.Where(x => x.RunGroupId == group.Id).ToArray();
        followUps.Should().HaveCount(2).And.OnlyContain(x => x.Status == "queued");
        followUps.Select(x => x.ParentRunId).Should().BeEquivalentTo(earlierRuns.Select(x => (Guid?)x.Id));
        foreach (var run in followUps)
        {
            var parent = earlierRuns.Single(x => x.Id == run.ParentRunId);
            run.ProductId.Should().Be(parent.ProductId);
            run.ArtworkGroupKey.Should().Be(parent.ArtworkGroupKey);
            var steps = data.Base.NodeRows.Where(x => x.WorkflowRunId == run.Id).ToArray();
            var printify = steps.Single(x => x.NodeType == "publish-printify");
            printify.Status.Should().Be("succeeded");
            printify.OutputSnapshot.Should().Be(FollowUpTestData.PrintifyDone);
            var instagram = steps.Single(x => x.NodeType == "publish-instagram");
            instagram.Status.Should().Be("pending");
            WorkflowJson.Read<InstagramPublishConfig>(instagram.InputSnapshot).Caption.Should().Be("New drop");
            steps.Where(x => x.NodeType != "publish-instagram").Should().OnlyContain(x => x.Status == "succeeded");
        }
        // The earlier runs are left as they were.
        data.Base.RunRows.Where(x => x.RunGroupId == earlier.Id).Should().OnlyContain(x => x.Status == "completed" && x.ParentRunId == null);
        data.Planner.Verify(x => x.Signal(), Times.Once);
        data.Notifier.Verify(x => x.GroupChangedAsync(group.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task StartAsync_ThePlannerTakesAFollowUpRun_StartsTheNewStepWithoutPublishingToPrintifyAgain()
    {
        var data = new FollowUpTestData();
        var earlier = data.FinishedGroup();
        data.AddInstagram();
        (await data.Service.StartAsync(earlier.Id, new(5, "follow-up-1"), default)).IsSuccess.Should().BeTrue();

        (await data.GroupPlanner.AdvanceNextAsync(_ => { }, default)).Should().BeTrue();

        var run = data.Base.RunRows.Where(x => x.ParentRunId != null).OrderBy(x => x.CreatedAt).First();
        run.Status.Should().Be("running");
        var steps = data.Base.NodeRows.Where(x => x.WorkflowRunId == run.Id).ToArray();
        steps.Single(x => x.NodeType == "publish-instagram").Status.Should().Be("running");
        steps.Single(x => x.NodeType == "publish-printify").Status.Should().Be("succeeded");
    }

    [TestMethod]
    public async Task StartAsync_SameKeyTwice_ReturnsTheSameGroup()
    {
        var data = new FollowUpTestData();
        var earlier = data.FinishedGroup();
        data.AddInstagram();

        var first = await data.Service.StartAsync(earlier.Id, new(5, "same"), default);
        var second = await data.Service.StartAsync(earlier.Id, new(5, "same"), default);

        second.IsSuccess.Should().BeTrue();
        second.Value.Id.Should().Be(first.Value.Id);
        data.Base.RunGroupRows.Should().HaveCount(2);
    }

    [TestMethod]
    public async Task StartAsync_AlreadyFollowedUp_IsRefusedSoNothingIsPublishedTwice()
    {
        var data = new FollowUpTestData();
        var earlier = data.FinishedGroup();
        data.AddInstagram();
        (await data.Service.StartAsync(earlier.Id, new(5, "first"), default)).IsSuccess.Should().BeTrue();

        var again = await data.Service.StartAsync(earlier.Id, new(5, "second"), default);

        again.IsFailure.Should().BeTrue();
        again.Error.Code.Should().Be("AlreadyFollowedUp");
        data.Base.RunGroupRows.Should().HaveCount(2);
    }

    [TestMethod]
    public async Task StartAsync_NothingAdded_IsRefused()
    {
        var data = new FollowUpTestData();
        var earlier = data.FinishedGroup();

        var result = await data.Service.StartAsync(earlier.Id, new(4, "nothing"), default);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("NothingNew");
        data.Base.RunGroupRows.Should().ContainSingle();
    }

    [TestMethod]
    public async Task StartAsync_WorkflowSavedSince_IsRefusedAsStale()
    {
        var data = new FollowUpTestData();
        var earlier = data.FinishedGroup();
        data.AddInstagram();

        var result = await data.Service.StartAsync(earlier.Id, new(4, "stale"), default);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("StaleRevision");
    }

    [TestMethod]
    public async Task StartAsync_RunStillGoing_IsRefused()
    {
        var data = new FollowUpTestData();
        var earlier = data.FinishedGroup();
        data.AddInstagram();
        data.Base.RunRows[0].Status = "running";

        var result = await data.Service.StartAsync(earlier.Id, new(5, "early"), default);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("RunNotFinished");
    }

    [TestMethod]
    public async Task StartAsync_ADesignWhoseRunFailed_IsLeftOutAndSaidSo()
    {
        var data = new FollowUpTestData();
        var earlier = data.FinishedGroup();
        data.AddInstagram();
        var failed = data.Base.RunRows[1];
        failed.Status = "failed";

        var preview = await data.Service.PreviewAsync(earlier.Id, default);
        var result = await data.Service.StartAsync(earlier.Id, new(5, "one"), default);

        preview.Value.Runs.Should().Be(1);
        preview.Value.LeftOut.Should().ContainSingle().Which.Should().Contain("Second Tee").And.Contain("failed");
        result.IsSuccess.Should().BeTrue();
        var group = data.Base.RunGroupRows.Single(x => x.Id != earlier.Id);
        data.Base.RunRows.Where(x => x.RunGroupId == group.Id).Should().ContainSingle().Which.ParentRunId.Should().Be(data.Base.RunRows[0].Id);
        group.ErrorMessage.Should().Contain("Second Tee");
    }

    [TestMethod]
    public async Task StartAsync_StepThatMakesAVideo_IsRefused()
    {
        var data = new FollowUpTestData();
        var earlier = data.FinishedGroup();
        var workflow = data.Base.WorkflowRows.Single();
        workflow.Definition = WorkflowJson.Write(WorkflowTestData.Definition(data.First));
        workflow.Revision = 5;

        var result = await data.Service.StartAsync(earlier.Id, new(5, "video"), default);

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("makes a new video");
        data.Base.RunGroupRows.Should().ContainSingle();
    }

    [TestMethod]
    public async Task StartAsync_NewEtsyStepWithoutTheShopConnected_IsRefused()
    {
        var data = new FollowUpTestData();
        var earlier = data.FinishedGroup();
        data.AddNode(new WorkflowNode("etsy", "publish-etsy", "Publish to Etsy", new(800, 0), JsonSerializer.SerializeToElement(
            new { listingType = "download", price = 4.99, taxonomyId = 2078 })));
        data.Base.EtsyIs(ShopConnectionStatuses.NotConnected);

        var result = await data.Service.StartAsync(earlier.Id, new(5, "etsy"), default);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("shop.not_connected");
        data.Base.RunGroupRows.Should().ContainSingle();
    }

    [TestMethod]
    public async Task StartAsync_StoppedRun_IsRefused()
    {
        var data = new FollowUpTestData();
        var earlier = data.FinishedGroup();
        data.AddInstagram();
        earlier.Status = "cancelled";

        var result = await data.Service.StartAsync(earlier.Id, new(5, "stopped"), default);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("RunStopped");
    }

    private sealed class FollowUpTestData
    {
        public const string PrintifyDone = """{"stage":"done","printifyProductId":"p-1"}""";

        public WorkflowTestData Base { get; } = new();
        public Mock<IRunGroupPlannerQueue> Planner { get; } = new();
        public Mock<IWorkflowRunNotifier> Notifier { get; } = new();
        public RunGroupFollowUpService Service { get; }
        public RunGroupPlanner GroupPlanner { get; }
        public Product First { get; }
        public Product Second { get; }
        private readonly Guid _batchId = Guid.NewGuid();

        public FollowUpTestData()
        {
            var user = new Mock<ICurrentUser>();
            user.SetupGet(x => x.UserId).Returns(WorkflowTestData.Owner);
            var groups = WorkflowTestData.Repository(Base.RunGroupRows, x => x.Id);
            Base.State.Setup(x => x.LockRunGroupAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid id, CancellationToken _) => Base.RunGroupRows.SingleOrDefault(x => x.Id == id));
            Base.State.Setup(x => x.ClaimQueuedGroupRunAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync((CancellationToken _) => Base.RunRows.Where(x => x.Status == "queued" && x.RunGroupId != null)
                    .OrderBy(x => x.CreatedAt).FirstOrDefault());
            var graph = new WorkflowGraphValidator(Base.Capabilities, new());
            var runGroups = new WorkflowRunGroupService(user.Object, Base.Workflows.Object, groups.Object, Base.Runs.Object, Base.Nodes.Object,
                Base.Products.Object, Base.Assets.Object, WorkflowTestData.Repository(new List<BatchJob>(), x => x.Id).Object,
                WorkflowTestData.Repository(new List<BatchJobProduct>(), x => x.Id).Object, WorkflowTestData.Repository(new List<DesignImage>(), x => x.Id).Object,
                Base.Jobs.Object, Base.State.Object, Base.Unit.Object, graph,
                new RunTargetConfigResolver(Base.Assets.Object, Base.Products.Object, groups.Object), TestEntitlements.AllowAll(),
                Base.Storage.Object, Base.Time);
            Service = new(user.Object, Base.Workflows.Object, groups.Object, Base.Runs.Object, Base.Nodes.Object, Base.Products.Object,
                Base.State.Object, Base.Unit.Object, graph, new(Base.Shops.Object, Base.Printify.Object), runGroups, Base.Time,
                Planner.Object, Notifier.Object);
            GroupPlanner = new(Base.State.Object, Base.Unit.Object, Base.Runtime, Base.Time);
            First = AddProduct("First Tee");
            Second = AddProduct("Second Tee");
        }

        private Product AddProduct(string name)
        {
            var product = new Product { Id = Guid.NewGuid(), UserId = WorkflowTestData.Owner, BatchId = _batchId, Name = name, ProductType = "tshirt" };
            Base.ProductRows.Add(product);
            return product;
        }

        /// <summary>
        /// A group of Product Input -> Apply mock-up -> Mockup Approval -> Push to Printify, without a video, whose runs
        /// for both products finished with everything done.
        /// </summary>
        public WorkflowRunGroup FinishedGroup()
        {
            var workflow = Base.AddPublishWithoutVideoWorkflow(First);
            var group = new WorkflowRunGroup
            {
                Id = Guid.NewGuid(), WorkflowId = workflow.Id, UserId = WorkflowTestData.Owner, BatchId = _batchId, WorkflowRevision = 4,
                DefinitionSnapshot = workflow.Definition, TargetOverrides = "{}", Status = "running", Revision = 3, IdempotencyKey = "run",
                RequestHash = "run", CreatedAt = WorkflowTestData.Now.UtcDateTime, UpdatedAt = WorkflowTestData.Now.UtcDateTime
            };
            Base.RunGroupRows.Add(group);
            var definition = WorkflowJson.Read<WorkflowDefinition>(workflow.Definition);
            foreach (var (product, index) in new[] { First, Second }.Select((product, index) => (product, index)))
            {
                var run = new WorkflowRun
                {
                    Id = Guid.NewGuid(), WorkflowId = workflow.Id, UserId = WorkflowTestData.Owner, ProductId = product.Id, RunGroupId = group.Id,
                    ArtworkGroupKey = $"design-{index}", WorkflowRevision = 4, DefinitionSnapshot = workflow.Definition, Status = "completed",
                    Revision = 5, IdempotencyKey = $"group:{index}", RequestHash = "run",
                    CreatedAt = WorkflowTestData.Now.UtcDateTime.AddTicks(index), UpdatedAt = WorkflowTestData.Now.UtcDateTime
                };
                Base.RunRows.Add(run);
                foreach (var node in definition.Nodes)
                    Base.NodeRows.Add(new()
                    {
                        Id = Guid.NewGuid(), WorkflowRunId = run.Id, NodeId = node.Id, NodeType = node.Type, Status = "succeeded", Attempt = 1,
                        Progress = 100, InputSnapshot = node.Config.GetRawText(),
                        OutputSnapshot = node.Type == "publish-printify" ? PrintifyDone : "{}",
                        CreatedAt = WorkflowTestData.Now.UtcDateTime, UpdatedAt = WorkflowTestData.Now.UtcDateTime
                    });
            }
            return group;
        }

        /// <summary>The seller adds Push to Instagram after Mockup Approval and saves (revision 5).</summary>
        public void AddInstagram() => AddNode(new WorkflowNode("instagram", "publish-instagram", "Push to Instagram", new(800, 0),
            JsonSerializer.SerializeToElement(new { caption = "New drop" })));

        public void AddNode(WorkflowNode added)
        {
            var workflow = Base.WorkflowRows.Single();
            var definition = WorkflowJson.Read<WorkflowDefinition>(workflow.Definition);
            var gate = definition.Nodes.Single(x => x.Type == "approval-gate");
            workflow.Definition = WorkflowJson.Write(definition with
            {
                Nodes = [.. definition.Nodes, added],
                Edges = [.. definition.Edges, new WorkflowEdge("edge-" + added.Id, gate.Id, added.Id)],
            });
            workflow.Revision = 5;
        }
    }
}
