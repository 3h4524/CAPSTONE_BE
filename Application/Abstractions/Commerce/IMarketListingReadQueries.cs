namespace APCS.Application.Abstractions.Commerce;

/// <summary>Read-only market listing lookups that may run against a read replica.</summary>
public interface IMarketListingReadQueries
{
    Task<IReadOnlySet<Guid>> GetDigitalOpportunityIdsAsync(
        IReadOnlyCollection<Guid> opportunityIds,
        CancellationToken cancellationToken = default);
}
