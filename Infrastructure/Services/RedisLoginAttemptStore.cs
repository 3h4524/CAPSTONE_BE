using System.Security.Cryptography;
using System.Text;
using APCS.Application.Abstractions.Authentication;
using APCS.Infrastructure.Options;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace APCS.Infrastructure.Services;

public sealed class RedisLoginAttemptStore(
    IConnectionMultiplexer redis,
    IOptions<RedisOptions> options) : ILoginAttemptStore
{
    private const int FailureLifetimeSeconds = 15 * 60;
    private const string IncrementWithExpiry = """
        local limit = tonumber(ARGV[1])
        local failures = tonumber(redis.call('GET', KEYS[1])) or 0
        failures = math.min(failures + 1, limit)
        redis.call('SET', KEYS[1], failures, 'EX', ARGV[2])
        return failures
        """;

    public async Task<bool> HasReachedLimitAsync(string email, string? ipAddress, int limit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var failures = await redis.GetDatabase().StringGetAsync(Key(email, ipAddress)).WaitAsync(cancellationToken);
        return (long?)failures >= limit;
    }

    public async Task<bool> RecordFailureAsync(string email, string? ipAddress, int limit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var failures = await redis.GetDatabase()
            .ScriptEvaluateAsync(IncrementWithExpiry, [Key(email, ipAddress)], [limit, FailureLifetimeSeconds])
            .WaitAsync(cancellationToken);
        return (long)failures >= limit;
    }

    public async Task ClearAsync(string email, string? ipAddress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await redis.GetDatabase().KeyDeleteAsync(Key(email, ipAddress)).WaitAsync(cancellationToken);
    }

    private RedisKey Key(string email, string? ipAddress)
    {
        var subject = string.IsNullOrWhiteSpace(ipAddress)
            ? email
            : $"{email}|{ipAddress.Trim().ToLowerInvariant()}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(subject)));
        return $"{options.Value.InstanceName}auth:login-failures:{hash}";
    }
}
