namespace APCS.Application.Abstractions.Authentication;

public interface ILoginAttemptStore
{
    Task<bool> HasReachedLimitAsync(string email, string? ipAddress, int limit, CancellationToken cancellationToken);
    Task<bool> RecordFailureAsync(string email, string? ipAddress, int limit, CancellationToken cancellationToken);
    Task ClearAsync(string email, string? ipAddress, CancellationToken cancellationToken);
}
