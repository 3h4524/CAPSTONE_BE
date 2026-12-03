using APCS.Application.Features.SystemStatistics;
using APCS.Domain.Entities;
using APCS.Infrastructure.Persistence;
using APCS.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace APCS.Infrastructure.IntegrationTests;

[TestClass]
public sealed class ProductWorkflowPerformanceTests(TestContext testContext)
{
    [TestMethod]
    public async Task ReportQueries_ExecuteOnMigratedPostgreSql()
    {
        var connectionString = Environment.GetEnvironmentVariable("APCS_REPORT_READONLY_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Assert.Inconclusive("Configure a migrated PostgreSQL database for the read-only report test.");
            return;
        }

        var ct = testContext.CancellationToken;
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString, postgres => postgres.UseVector()).Options;
        await using var db = new AppDbContext(options);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", ct);
        var service = new ProductWorkflowPerformanceService(
            new Repository<WorkflowRun>(db), new Repository<WorkflowNodeRun>(db), new Repository<WorkflowNodeAttempt>(db), TimeProvider.System);

        var result = await service.GetAsync(null, null, null, 1, null, 1, ct);
        Assert.IsNotNull(result);
        Assert.IsGreaterThanOrEqualTo(0, result.Current.Count);
        Assert.HasCount(0, await service.GetAttemptsAsync(Guid.Empty, Guid.Empty, ct));
    }
}
