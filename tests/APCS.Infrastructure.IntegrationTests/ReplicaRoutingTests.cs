using APCS.Domain.Entities;
using APCS.Infrastructure.Persistence;
using APCS.Infrastructure.Persistence.Repositories;
using APCS.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pgvector.EntityFrameworkCore;

namespace APCS.Infrastructure.IntegrationTests;

/// <summary>Session-local fixtures simulate replica delay without changing public data or pausing a VM.</summary>
[TestClass]
public sealed class ReplicaRoutingTests
{
    public TestContext TestContext { get; set; } = null!;

    private static string ConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("APCS_TEST_CONNECTION_STRING");
        if (string.IsNullOrWhiteSpace(value)) Assert.Inconclusive("Set APCS_TEST_CONNECTION_STRING to run PostgreSQL routing tests.");
        if (new NpgsqlConnectionStringBuilder(value).Username?.StartsWith("dev_", StringComparison.Ordinal) == true)
            Assert.Inconclusive("Use an isolated test database; personal shared-dev accounts cannot run fixture DDL.");
        return value!;
    }

    private static async Task<NpgsqlConnection> SessionAsync(Guid id, string name, CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(ConnectionString());
        await connection.OpenAsync(cancellationToken);
        try
        {
            await using var schema = new NpgsqlCommand("""
                CREATE TEMP TABLE users (
                  id uuid PRIMARY KEY, email text NOT NULL, full_name text NOT NULL, password_hash text,
                  oauth_google_id text, oauth_provider text, avatar_url text, account_status text NOT NULL,
                  email_verified boolean, email_verified_at timestamp, last_login_at timestamp,
                  created_at timestamp, updated_at timestamp, deleted_at timestamp, birthday timestamp, suspended_until timestamp);
                INSERT INTO pg_temp.users (id,email,full_name,account_status,email_verified,password_hash)
                VALUES (@id,'replica-test@example.invalid',@name,'pending_verification',false,'original-hash');
                """, connection);
            schema.Parameters.AddWithValue("id", id);
            schema.Parameters.AddWithValue("name", name);
            await schema.ExecuteNonQueryAsync(cancellationToken);
            return connection;
        }
        catch { await connection.DisposeAsync(); throw; }
    }

    private static DbContextOptions<AppDbContext> Options(NpgsqlConnection connection) =>
        new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection, o => o.UseVector()).Options;

    [TestMethod]
    public async Task AccountMutationAndWorkflowStyleLoad_SaveOnPrimary_EvenWithStaleReplica()
    {
        var cancellationToken = TestContext.CancellationToken;
        var id = Guid.NewGuid();
        await using var primarySession = await SessionAsync(id, "Primary current", cancellationToken);
        await using var replicaSession = await SessionAsync(id, "Replica stale", cancellationToken);
        await using var primary = new AppDbContext(Options(primarySession));
        await using var replica = new ReadOnlyAppDbContext(Options(replicaSession));
        var reads = new ReadRepository<User>(primary, replica);
        Assert.AreEqual("Replica stale", (await reads.Query().SingleAsync(cancellationToken)).FullName);
        var accounts = new AccountRepository(primary);
        var service = new AccountService(accounts, new PasswordHasher<User>(), TimeProvider.System);
        Assert.IsTrue(await service.ConfirmEmailAsync(id, DateTimeOffset.UtcNow, cancellationToken));
        Assert.IsTrue(await service.UpdatePasswordAsync(id, "Synthetic-Password-123!", cancellationToken));
        await primary.SaveChangesAsync(cancellationToken);
        primary.ChangeTracker.Clear();
        var saved = await accounts.GetByIdAsync(id, cancellationToken);
        Assert.IsTrue(saved!.EmailVerified);
        Assert.AreEqual("active", saved.AccountStatus);
        Assert.AreNotEqual("original-hash", saved.PasswordHash);
        Assert.AreEqual("Primary current", saved.FullName);
        Assert.AreEqual("Primary current", (await reads.Query().SingleAsync(cancellationToken)).FullName, "Reads after a write must stay on primary.");
        saved.FullName = "Workflow mutation";
        await primary.SaveChangesAsync(cancellationToken);
        primary.ChangeTracker.Clear();
        Assert.AreEqual("Workflow mutation", (await accounts.GetByIdAsync(id, cancellationToken))!.FullName);
        Assert.AreEqual("Replica stale", (await replica.Users.AsNoTracking().SingleAsync(cancellationToken)).FullName);
    }

    [TestMethod]
    public async Task Transaction_ReadRepository_UsesPrimaryAndRollsBackTogether()
    {
        var cancellationToken = TestContext.CancellationToken;
        var id = Guid.NewGuid();
        await using var primarySession = await SessionAsync(id, "Primary", cancellationToken);
        await using var replicaSession = await SessionAsync(id, "Replica", cancellationToken);
        await using var primary = new AppDbContext(Options(primarySession));
        await using var replica = new ReadOnlyAppDbContext(Options(replicaSession));
        var reads = new ReadRepository<User>(primary, replica);
        await using (var transaction = await primary.Database.BeginTransactionAsync(cancellationToken))
        {
            Assert.AreEqual("Primary", (await reads.Query().SingleAsync(cancellationToken)).FullName);
            var user = await new Repository<User>(primary).GetByIdAsync(id, cancellationToken);
            user!.FullName = "Uncommitted";
            await primary.SaveChangesAsync(cancellationToken);
            Assert.AreEqual("Uncommitted", (await reads.Query().SingleAsync(cancellationToken)).FullName);
            await transaction.RollbackAsync(cancellationToken);
        }
        primary.ChangeTracker.Clear();
        Assert.AreEqual("Primary", (await reads.Query().SingleAsync(cancellationToken)).FullName);
    }

    [TestMethod]
    public async Task FindAsync_ReturnsPrimaryTrackedEntities_WithoutDuplicateTracking()
    {
        var cancellationToken = TestContext.CancellationToken;
        var id = Guid.NewGuid();
        await using var session = await SessionAsync(id, "Original", cancellationToken);
        await using var primary = new AppDbContext(Options(session));
        var repository = new Repository<User>(primary);
        var tracked = await repository.GetByIdAsync(id, cancellationToken);
        var found = (await repository.FindAsync(user => user.Id == id, cancellationToken)).Single();
        Assert.AreSame(tracked, found);
        found.FullName = "Updated";
        await repository.UpdateAsync(found, true, cancellationToken);
        primary.ChangeTracker.Clear();
        Assert.AreEqual("Updated", (await repository.GetByIdAsync(id, cancellationToken))!.FullName);
    }

    [TestMethod]
    public async Task PrimaryFallback_ReadPool_RejectsBulkWrites()
    {
        var cancellationToken = TestContext.CancellationToken;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = ConnectionString(),
            ["Jwt:SigningKey"] = new string('k', 32),
            ["Redis:ConnectionString"] = "localhost:6379",
            ["App:BaseUrl"] = "http://localhost:3000"
        }).Build();
        var services = new ServiceCollection();
        DependencyInjection.AddInfrastructure(services, configuration);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var reads = scope.ServiceProvider.GetRequiredService<ReadOnlyAppDbContext>();
        PostgresException? error = null;
        try
        {
            // WHERE false guarantees no public rows change even if the protection regresses.
            await reads.Users.Where(user => false).ExecuteUpdateAsync(s => s.SetProperty(user => user.FullName, "never-written"), cancellationToken);
            Assert.Fail("A read pool must reject UPDATE even when routed to primary.");
        }
        catch (PostgresException caught) { error = caught; }

        Assert.IsNotNull(error);
        Assert.AreEqual("25006", error.SqlState);
    }
}
