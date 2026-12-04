using Npgsql;
using Pgvector;

namespace APCS.Infrastructure.Persistence;

/// <summary>Owns a shared connection pool that prefers standby servers for read queries.</summary>
internal sealed class ReadReplicaDataSource : IDisposable
{
    private readonly NpgsqlMultiHostDataSource pool;

    public ReadReplicaDataSource(string connectionString, int lockTimeoutMilliseconds = 5_000)
    {
        lockTimeoutMilliseconds = Math.Clamp(lockTimeoutMilliseconds, 1, 300_000);
        var settings = new NpgsqlConnectionStringBuilder(connectionString)
        {
            LoadBalanceHosts = true,
            HostRecheckSeconds = 5
        };
        // The preference belongs to the wrapper, not the multi-host pool builder.
        settings.Remove("Target Session Attributes");
        // Also protects the primary fallback from ExecuteUpdate/ExecuteSql and write functions.
        settings.Options = string.Join(' ', new[]
            {
                settings.Options,
                "-c default_transaction_read_only=on",
                $"-c lock_timeout={lockTimeoutMilliseconds}ms"
            }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        var builder = new NpgsqlDataSourceBuilder(settings.ConnectionString);
        builder.UseVector();
        pool = builder.BuildMultiHost();
        DataSource = pool.WithTargetSession(TargetSessionAttributes.PreferStandby);
    }

    public NpgsqlDataSource DataSource { get; }

    public void Dispose() => pool.Dispose();
}
