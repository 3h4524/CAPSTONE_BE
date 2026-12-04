using APCS.Application.Abstractions.Persistence;
using APCS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace APCS.Infrastructure.Persistence;

/// <summary>
/// Keeps application persistence contracts and custom mappings outside generated code.
/// </summary>
public partial class AppDbContext : IUnitOfWork
{
    private bool hasSavedChanges;

    internal bool RequiresPrimaryReads => hasSavedChanges
        || ChangeTracker.HasChanges()
        || Database.CurrentTransaction is not null;

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var count = base.SaveChanges(acceptAllChangesOnSuccess);
        hasSavedChanges |= count > 0;
        return count;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var count = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        hasSavedChanges |= count > 0;
        return count;
    }

    public async Task<IUnitOfWorkTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default)
    {
        var transaction = await Database.BeginTransactionAsync(cancellationToken);
        return new AppDbTransaction(transaction);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder)
    {
        // The production provider is PostgreSQL/pgvector. The existing unit-test
        // contexts use EF Core InMemory, which cannot map Pgvector.Vector.
        if (Database.ProviderName?.Contains("InMemory", StringComparison.OrdinalIgnoreCase) == true)
            modelBuilder.Entity<RagEmbedding>().Ignore(x => x.Embedding);

        modelBuilder.Entity<AuthToken>()
            .Property<uint>("xmin")
            .IsRowVersion()
            .HasColumnName("xmin");
    }

    private sealed class AppDbTransaction(IDbContextTransaction transaction) : IUnitOfWorkTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken = default) =>
            transaction.CommitAsync(cancellationToken);

        public Task RollbackAsync(CancellationToken cancellationToken = default) =>
            transaction.RollbackAsync(cancellationToken);

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
