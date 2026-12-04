using System.Linq.Expressions;
using APCS.Application.Abstractions.Persistence;
using Microsoft.EntityFrameworkCore;

namespace APCS.Infrastructure.Persistence.Repositories;

/// <summary>
/// Implements common persistence operations for an entity type with Entity Framework Core.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
public class Repository<TEntity>(AppDbContext dbContext) : IRepository<TEntity>
    where TEntity : class
{
    // Existing callers use these reads to make write decisions and mutate tracked entities.
    // Replica reads must be explicitly requested through IReadRepository instead.
    private readonly DbContext readContext = dbContext;
    /// <inheritdoc />
    public async Task<TEntity?> GetByIdAsync(object id, CancellationToken cancellationToken = default) =>
        await readContext.Set<TEntity>().FindAsync([id], cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<TEntity>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await readContext.Set<TEntity>().AsNoTracking().ToListAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<TEntity>> FindAsync(
        Expression<Func<TEntity, bool>> predicate,
        CancellationToken cancellationToken = default) =>
        await readContext.Set<TEntity>().AsTracking().Where(predicate).ToListAsync(cancellationToken);

    /// <inheritdoc />
    public IQueryable<TEntity> Query() => readContext.Set<TEntity>().AsNoTracking();

    /// <inheritdoc />
    public async Task AddAsync(TEntity entity, bool saveChange = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        dbContext.Set<TEntity>().Add(entity);
        await SaveIfRequestedAsync(saveChange, cancellationToken);
    }

    /// <inheritdoc />
    public async Task UpdateAsync(TEntity entity, bool saveChange = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        dbContext.Set<TEntity>().Update(entity);
        await SaveIfRequestedAsync(saveChange, cancellationToken);
    }

    /// <inheritdoc />
    public async Task RemoveAsync(TEntity entity, bool saveChange = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        dbContext.Set<TEntity>().Remove(entity);
        await SaveIfRequestedAsync(saveChange, cancellationToken);
    }

    private Task SaveIfRequestedAsync(bool saveChange, CancellationToken cancellationToken) =>
        saveChange ? dbContext.SaveChangesAsync(cancellationToken) : Task.CompletedTask;
}
