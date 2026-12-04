using APCS.Infrastructure.BackgroundServices;
using APCS.Infrastructure.Options;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace APCS.Infrastructure.UnitTests.BackgroundServices;

[TestClass]
public sealed class RetentionWorkerTests
{
    [TestMethod]
    public async Task StartAsync_WhenDisabled_DoesNotCreateDatabaseScope()
    {
        var services = new Mock<IServiceProvider>(MockBehavior.Strict);
        var worker = new RetentionWorker(
            services.Object,
            Microsoft.Extensions.Options.Options.Create(new RetentionOptions { Enabled = false }),
            TimeProvider.System,
            NullLogger<RetentionWorker>.Instance);

        await worker.StartAsync(CancellationToken.None);
        await worker.StopAsync(CancellationToken.None);

        services.Verify(
            provider => provider.GetService(typeof(IServiceScopeFactory)),
            Times.Never);
    }

    [TestMethod]
    public void Defaults_KeepTechnicalDataShorterThanBusinessHistory()
    {
        var options = new RetentionOptions();

        options.MediaOutboxDays.Should().Be(7);
        options.TestReportDays.Should().Be(90);
        options.AuthTokenGraceDays.Should().Be(7);
        options.MarketSnapshotFullTextDays.Should().Be(7);
        options.AuditLogDays.Should().Be(730);
        options.WorkflowRunDays.Should().Be(365);
        options.BatchSize.Should().Be(1000);
        options.MarketSnapshotBatchSize.Should().Be(5000);
    }

    [TestMethod]
    public void Options_AllowShortTestWindowsButRejectInvalidValues()
    {
        var validator = new DataAnnotationValidateOptions<RetentionOptions>(RetentionOptions.SectionName);

        validator.Validate(RetentionOptions.SectionName, new RetentionOptions
        {
            AuditLogDays = 10,
            WorkflowRunDays = 10
        }).Succeeded.Should().BeTrue();

        validator.Validate(RetentionOptions.SectionName, new RetentionOptions
        {
            AuditLogDays = 0,
            WorkflowRunDays = 365
        }).Succeeded.Should().BeFalse();
    }
}
