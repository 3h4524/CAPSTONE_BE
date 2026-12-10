using Npgsql;
using Pgvector;

namespace APCS.Infrastructure.Persistence;

/// <summary>
/// Owns the writer pool and accepts connections only from a PostgreSQL server that
/// currently accepts read-write transactions.
/// </summary>
/// <remarks>
/// Put every possible writer/standby host in the connection string's <c>Host</c>
/// value. After an operator promotes a standby, new connections can then find the
/// promoted writer without changing application code. This does not perform the
/// promotion or fence the old primary.
/// </remarks>
public sealed class WriterDataSource : IDisposable
{
    private readonly NpgsqlMultiHostDataSource pool;

    public WriterDataSource(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString)
        {
            LoadBalanceHosts = true,
            HostRecheckSeconds = 5
        };
        settings.Remove("Target Session Attributes");

        var builder = new NpgsqlDataSourceBuilder(settings.ConnectionString);
        builder.UseVector();
        pool = builder.BuildMultiHost();
        DataSource = pool.WithTargetSession(TargetSessionAttributes.ReadWrite);
    }

    public NpgsqlDataSource DataSource { get; }

    public void Dispose() => pool.Dispose();
}
