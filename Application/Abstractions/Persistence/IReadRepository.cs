namespace APCS.Application.Abstractions.Persistence;

/// <summary>Queries which may observe replication delay; never use for authorization or write decisions.</summary>
public interface IReadRepository<TEntity> where TEntity : class
{
    IQueryable<TEntity> Query();
}

/// <summary>Read-only reporting queries routed through the analytics pool.</summary>
public interface IAnalyticsRepository<TEntity> : IReadRepository<TEntity> where TEntity : class;
