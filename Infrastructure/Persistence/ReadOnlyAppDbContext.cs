using Microsoft.EntityFrameworkCore;

namespace APCS.Infrastructure.Persistence;

/// <summary>Context used only for read queries; save operations fail fast.</summary>
public class ReadOnlyAppDbContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
{
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
        => throw new InvalidOperationException("The read-only database context cannot save changes.");

    public override int SaveChanges()
        => throw new InvalidOperationException("The read-only database context cannot save changes.");

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("The read-only database context cannot save changes.");

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("The read-only database context cannot save changes.");
}

public sealed class AnalyticsDbContext(DbContextOptions<AppDbContext> options) : ReadOnlyAppDbContext(options);
