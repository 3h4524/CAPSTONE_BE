using APCS.Application.Abstractions.Moderation;
using APCS.Application.Features.Workflows;
using FluentAssertions;
using Moq;

namespace APCS.Application.UnitTests.Features.Workflows;

[TestClass]
public sealed class WorkflowRunConfigSaveTests
{
    [TestMethod]
    [DataRow("cancelled")]
    [DataRow("failed")]
    [DataRow("waiting_for_input")]
    [DataRow("waiting_for_review")]
    public async Task SaveConfig_CheckedPrompt_IsPersistedWithoutStartingVideo(string status)
    {
        var moderation = Allowed();
        var data = new WorkflowTestData(moderation: moderation.Object);
        var run = WorkflowRunServiceTests.PrepareReview(data);
        run.Status = status;
        var generate = data.NodeRows.Single(x => x.NodeType == "generate-video");
        var config = new GenerateVideoConfig(DurationSeconds: 12, AiGlobalInstructions: "A calm product showcase.");
        using var cancellation = new CancellationTokenSource();

        var result = await data.RunService.ActionAsync(run.Id, new(7, "save_config", Config: config), cancellation.Token);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        result.Value.Status.Should().Be(status);
        result.Value.Revision.Should().Be(8);
        WorkflowJson.Read<GenerateVideoConfig>(generate.InputSnapshot).Should().BeEquivalentTo(config);
        generate.Attempt.Should().Be(2);
        data.JobRows.Should().BeEmpty();
        data.VideoRows.Should().ContainSingle();
        data.Quotes.Verify(x => x.VerifyAsync(It.IsAny<APCS.Domain.Entities.WorkflowRun>(), It.IsAny<GenerateVideoConfig>(),
            It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Never);
        moderation.Verify(x => x.CheckTextAsync(It.Is<IReadOnlyList<ModerationText>>(texts => texts.Single().Value == config.AiGlobalInstructions),
            It.Is<ModerationContext>(context => context.SubjectId == run.Id), cancellation.Token, false), Times.Once);
        data.Transaction.Verify(x => x.CommitAsync(cancellation.Token), Times.Once);
    }

    [TestMethod]
    public async Task SaveConfig_BlockedPromptAfterCancel_IsRefusedBeforeChangingTheRun()
    {
        var moderation = Allowed();
        moderation.Setup(x => x.CheckTextAsync(It.IsAny<IReadOnlyList<ModerationText>>(), It.IsAny<ModerationContext>(), It.IsAny<CancellationToken>(), false))
            .ReturnsAsync(new ModerationVerdict(ModerationDecision.Block,
                [new(ModerationCategories.ViolenceGore, ModerationSeverity.High, "scene 1 custom prompt")], ModerationDeciders.Gemini));
        var data = new WorkflowTestData(moderation: moderation.Object);
        var run = WorkflowRunServiceTests.PrepareReview(data); run.Status = "cancelled";
        var generate = data.NodeRows.Single(x => x.NodeType == "generate-video");
        var before = generate.InputSnapshot;
        var config = new GenerateVideoConfig(Mode: "ai_shot", AiScenes: [new(CustomPrompt: "giết người")]);

        var result = await data.RunService.ActionAsync(run.Id, new(7, "save_config", Config: config), default);

        result.Error.Code.Should().Be("ContentPolicyViolation");
        result.Error.Message.Should().Contain("scene 1 custom prompt");
        generate.InputSnapshot.Should().Be(before);
        run.Status.Should().Be("cancelled");
        run.Revision.Should().Be(7);
        data.State.Verify(x => x.LockRunAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        data.Unit.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        data.JobRows.Should().BeEmpty();
        moderation.Verify(x => x.CheckTextAsync(It.Is<IReadOnlyList<ModerationText>>(texts => texts.Single().Value == "giết người"),
            It.IsAny<ModerationContext>(), It.IsAny<CancellationToken>(), false), Times.Once);
    }

    [TestMethod]
    [DataRow("running")]
    [DataRow("queued")]
    [DataRow("completed")]
    public async Task SaveConfig_WorkingOrCompletedRun_RefusesChanges(string status)
    {
        var data = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(data); run.Status = status;
        var generate = data.NodeRows.Single(x => x.NodeType == "generate-video");
        var before = generate.InputSnapshot;

        var result = await data.RunService.ActionAsync(run.Id, new(7, "save_config", Config: new(DurationSeconds: 12)), default);

        result.Error.Code.Should().Be("InvalidCheckpoint");
        generate.InputSnapshot.Should().Be(before);
        run.Revision.Should().Be(7);
        data.Unit.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task SaveConfig_StaleOrForeignRun_RefusesChanges(bool foreign)
    {
        var data = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(data); run.Status = "cancelled";
        if (foreign) run.UserId = Guid.NewGuid();
        var before = data.NodeRows.Single(x => x.NodeType == "generate-video").InputSnapshot;

        var result = await data.RunService.ActionAsync(run.Id, new(foreign ? 7 : 6, "save_config", Config: new(DurationSeconds: 12)), default);

        result.Error.Code.Should().Be(foreign ? "WorkflowRunNotFound" : "StaleRevision");
        data.NodeRows.Single(x => x.NodeType == "generate-video").InputSnapshot.Should().Be(before);
        data.Unit.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task SaveConfig_InvalidDuration_DoesNotOverwriteTheSavedSettings()
    {
        var data = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(data); run.Status = "cancelled";
        var before = data.NodeRows.Single(x => x.NodeType == "generate-video").InputSnapshot;

        var result = await data.RunService.ActionAsync(run.Id, new(7, "save_config", Config: new(DurationSeconds: 31)), default);

        result.IsFailure.Should().BeTrue();
        data.NodeRows.Single(x => x.NodeType == "generate-video").InputSnapshot.Should().Be(before);
        data.Unit.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task SaveConfig_WaitingRunWithAnActiveFinalRender_RefusesChanges()
    {
        var data = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(data);
        data.AddJob(run);

        var result = await data.RunService.ActionAsync(run.Id, new(7, "save_config", Config: new(DurationSeconds: 12)), default);

        result.Error.Code.Should().Be("InvalidCheckpoint");
        data.Unit.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        data.JobRows.Single().Status.Should().Be("leased");
    }

    [TestMethod]
    public async Task SaveConfig_ChangedStoppedVideo_ResumesUsingTheSavedSettings()
    {
        var data = new WorkflowTestData();
        var run = WorkflowRunServiceTests.PrepareReview(data);
        await data.RunService.ActionAsync(run.Id, new(7, "cancel"), default);
        var config = new GenerateVideoConfig(DurationSeconds: 10);

        var saved = await data.RunService.ActionAsync(run.Id, new(run.Revision, "save_config", Config: config), default);

        saved.IsSuccess.Should().BeTrue(saved.IsFailure ? saved.Error.Message : null);
        data.NodeRows.Single(x => x.NodeType == "generate-video").Status.Should().Be("cancelled");
        data.JobRows.Should().BeEmpty();
        var resumed = await data.RunService.ActionAsync(run.Id, new(saved.Value.Revision, "resume"), default);

        resumed.IsSuccess.Should().BeTrue(resumed.IsFailure ? resumed.Error.Message : null);
        resumed.Value.Status.Should().Be("running");
        WorkflowJson.Read<GenerateVideoConfig>(data.NodeRows.Single(x => x.NodeType == "generate-video").InputSnapshot).DurationSeconds.Should().Be(10);
        data.JobRows.Should().ContainSingle();
        data.VideoRows.Should().HaveCount(2);
    }

    private static Mock<IContentModerationService> Allowed()
    {
        var moderation = new Mock<IContentModerationService>();
        moderation.Setup(x => x.CheckTextAsync(It.IsAny<IReadOnlyList<ModerationText>>(), It.IsAny<ModerationContext>(), It.IsAny<CancellationToken>(), false))
            .ReturnsAsync(ModerationVerdict.Allowed(ModerationDeciders.Gemini));
        return moderation;
    }
}
