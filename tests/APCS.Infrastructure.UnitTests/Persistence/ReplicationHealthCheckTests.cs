using APCS.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace APCS.Infrastructure.UnitTests.Persistence;

[TestClass]
public sealed class ReplicationHealthCheckTests
{
    [TestMethod]
    [DataRow(false, false, 0L, HealthStatus.Healthy)]
    [DataRow(true, false, 0L, HealthStatus.Degraded)]
    [DataRow(true, true, 1024L, HealthStatus.Healthy)]
    [DataRow(true, true, 1025L, HealthStatus.Degraded)]
    public void Evaluate_RoutingAndReplayGap_ReportsAvailability(bool configured, bool standby, long gap, HealthStatus expected) =>
        ReplicationHealthCheck.Evaluate(configured, standby, gap, 1024).Should().Be(expected);

    [TestMethod]
    public void ReadDataSource_PrimaryFallback_RequestsDatabaseEnforcedReadOnlySessions()
    {
        using var source = new ReadReplicaDataSource("Host=replica,primary;Database=apcs;Username=test;Target Session Attributes=prefer-standby");
        using var connection = source.DataSource.CreateConnection();
        new NpgsqlConnectionStringBuilder(connection.ConnectionString).Options
            .Should().Contain("default_transaction_read_only=on");
    }
}
