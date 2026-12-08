namespace APCS.Application.Abstractions.Authentication;

public interface ILoginAttemptStore
{
    Task<bool> HasReachedLimitAsync(string email, int limit, CancellationToken cancellationToken);
    Task<bool> RecordFailureAsync(string email, int limit, CancellationToken cancellationToken);
    Task ClearAsync(string email, CancellationToken cancellationToken);
}
