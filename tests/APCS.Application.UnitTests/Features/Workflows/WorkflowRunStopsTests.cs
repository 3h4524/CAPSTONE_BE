using APCS.Application.Features.Workflows;
using APCS.Domain.Entities;
using FluentAssertions;

namespace APCS.Application.UnitTests.Features.Workflows;

[TestClass]
public sealed class WorkflowRunStopsTests
{
    [TestMethod]
    [DataRow("publish-printify")]
    [DataRow("publish-etsy")]
    [DataRow("publish-instagram")]
    public void Reopen_CancelledPublish_StartsANewAttemptOnce(string nodeType)
    {
        var now = WorkflowTestData.Now.UtcDateTime;
        var node = new WorkflowNodeRun { NodeType = nodeType, Status = "cancelled", Attempt = 3,
            ErrorMessage = "Previous failure", Stage = "Publishing", Progress = 60 };
        var completed = new WorkflowNodeRun { NodeType = nodeType, Status = "succeeded", Attempt = 2 };
        var run = new WorkflowRun { ErrorMessage = "Stopped", CompletedAt = now };

        WorkflowRunStops.Reopen(run, [node, completed], now);
        WorkflowRunStops.Reopen(run, [node, completed], now);

        node.Attempt.Should().Be(4);
        node.Status.Should().Be("pending");
        node.ErrorMessage.Should().BeNull();
        node.Stage.Should().BeNull();
        node.Progress.Should().Be(0);
        node.UpdatedAt.Should().Be(now);
        completed.Status.Should().Be("succeeded");
        completed.Attempt.Should().Be(2);
        run.ErrorMessage.Should().BeNull();
        run.CompletedAt.Should().BeNull();
    }

    [TestMethod]
    [DataRow("generate-video")]
    [DataRow("export-zip")]
    [DataRow("review-video")]
    public void Reopen_CancelledVideoStep_KeepsItsVersion(string nodeType)
    {
        var node = new WorkflowNodeRun { NodeType = nodeType, Status = "cancelled", Attempt = 3 };

        WorkflowRunStops.Reopen(new WorkflowRun(), [node], WorkflowTestData.Now.UtcDateTime);

        node.Status.Should().Be("pending");
        node.Attempt.Should().Be(3);
    }
}
