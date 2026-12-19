using APCS.Application.Features.Workflows;
using APCS.Infrastructure.Persistence;
using APCS.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Pgvector.EntityFrameworkCore;

namespace APCS.Infrastructure.IntegrationTests;

[TestClass]
public sealed class RunGroupListingRecoveryTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task ClaimStalledGroupRunAsync_FailedVideoRecoversOnlyAnUnfinishedListing()
    {
        var adminConnection = Environment.GetEnvironmentVariable("APCS_TEST_DISPATCHER_POSTGRES");
        if (string.IsNullOrWhiteSpace(adminConnection))
        {
            Assert.Inconclusive("Set APCS_TEST_DISPATCHER_POSTGRES to an isolated PostgreSQL service.");
            return;
        }
        var database = "apcs_listing_test_" + Guid.NewGuid().ToString("N");
        await using var admin = new NpgsqlConnection(adminConnection);
        await admin.OpenAsync(TestContext.CancellationToken);
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {database}", admin)) await create.ExecuteNonQueryAsync(TestContext.CancellationToken);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(adminConnection) { Database = database, Pooling = false }.ConnectionString;
            var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection, o => o.UseVector()).Options;
            await using var db = new AppDbContext(options);
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE public.workflow_runs (
                  id uuid PRIMARY KEY, workflow_id uuid NOT NULL DEFAULT gen_random_uuid(), user_id uuid NOT NULL DEFAULT gen_random_uuid(),
                  product_id uuid NOT NULL DEFAULT gen_random_uuid(), workflow_revision bigint NOT NULL DEFAULT 1,
                  definition_snapshot jsonb NOT NULL DEFAULT '{{}}', status text NOT NULL, revision bigint NOT NULL DEFAULT 1,
                  idempotency_key text NOT NULL DEFAULT '', request_hash text NOT NULL DEFAULT '', parent_run_id uuid,
                  run_group_id uuid, artwork_group_key text, error_message text, created_at timestamptz NOT NULL DEFAULT now(),
                  updated_at timestamptz NOT NULL DEFAULT now(), completed_at timestamptz,
                  first_started_at timestamptz, first_completed_at timestamptz);
                CREATE TABLE public.workflow_node_runs (
                  workflow_run_id uuid NOT NULL, node_type text NOT NULL, status text NOT NULL, stage text, updated_at timestamptz NOT NULL);
                """, TestContext.CancellationToken);
            var now = new DateTime(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);
            var group = Guid.NewGuid();
            var eligible = Guid.NewGuid();
            var cases = new (string RunStatus, string NodeType, string NodeStatus, string Stage, bool Fresh)[]
            {
                ("failed", "generate-listing", "running", WorkflowRuntime.WritingListingStage, false),
                ("cancelled", "generate-listing", "running", WorkflowRuntime.WritingListingStage, false),
                ("completed", "generate-listing", "running", WorkflowRuntime.WritingListingStage, false),
                ("failed", "generate-video", "running", WorkflowRuntime.PreparingPromptsStage, false),
                ("failed", "generate-listing", "running", WorkflowRuntime.WritingListingStage, true),
                ("failed", "generate-listing", "succeeded", WorkflowRuntime.WritingListingStage, false),
                ("failed", "generate-listing", "running", "another-stage", false)
            };
            for (var index = 0; index < cases.Length; index++)
            {
                var item = cases[index];
                var id = index == 0 ? eligible : Guid.NewGuid();
                var updated = item.Fresh ? now : now.AddMinutes(-11);
                await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO public.workflow_runs(id, status, run_group_id) VALUES ({id}, {item.RunStatus}, {group})", TestContext.CancellationToken);
                await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO public.workflow_node_runs(workflow_run_id, node_type, status, stage, updated_at) VALUES ({id}, {item.NodeType}, {item.NodeStatus}, {item.Stage}, {updated})", TestContext.CancellationToken);
            }
            var repository = new WorkflowStateRepository(db);

            var recovered = await repository.ClaimStalledGroupRunAsync(now.AddMinutes(-10), WorkflowRuntime.PreparingPromptsStage, WorkflowRuntime.WritingListingStage, TestContext.CancellationToken);

            Assert.IsNotNull(recovered);
            Assert.AreEqual(eligible, recovered.Id);
            Assert.AreEqual("failed", recovered.Status, "Recovering its listing must leave the video failure intact.");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE public.workflow_node_runs SET status = 'succeeded' WHERE workflow_run_id = {eligible}", TestContext.CancellationToken);
            db.ChangeTracker.Clear();
            Assert.IsNull(await repository.ClaimStalledGroupRunAsync(now.AddMinutes(-10), WorkflowRuntime.PreparingPromptsStage, WorkflowRuntime.WritingListingStage, TestContext.CancellationToken),
                "A cancelled, completed, fresh or already-written listing must not be recovered, nor a failed video's prompts.");
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {database} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync(TestContext.CancellationToken);
        }
    }
}
