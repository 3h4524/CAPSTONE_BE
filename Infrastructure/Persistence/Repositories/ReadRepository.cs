using APCS.Application.Abstractions.Persistence;
using Microsoft.EntityFrameworkCore;

namespace APCS.Infrastructure.Persistence.Repositories;

public class ReadRepository<TEntity>(AppDbContext primary, ReadOnlyAppDbContext replica) : IReadRepository<TEntity>
    where TEntity : class
{
    public IQueryable<TEntity> Query() =>
        (primary.RequiresPrimaryReads ? primary : replica).Set<TEntity>().AsNoTracking();
}

public sealed class AnalyticsRepository<TEntity>(AppDbContext primary, AnalyticsDbContext analytics)
    : ReadRepository<TEntity>(primary, analytics), IAnalyticsRepository<TEntity> where TEntity : class;
