using APCS.Infrastructure.Options;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace APCS.Infrastructure.Services;

public sealed class RedisUserRateLimiter(
    IConnectionMultiplexer redis,
    IOptions<RedisOptions> redisOptions,
    IOptions<RateLimitingOptions> limits)
{
    private const string ConsumeToken = """
        local creditsPerToken = 1000
        local capacity = tonumber(ARGV[1]) * creditsPerToken
        local time = redis.call('TIME')
        local now = tonumber(time[1]) * 1000 + math.floor(tonumber(time[2]) / 1000)
        local state = redis.call('HMGET', KEYS[1], 'credit', 'updated')
        local previous = tonumber(state[2]) or now
        now = math.max(now, previous)
        local credit = math.min(capacity, (tonumber(state[1]) or capacity) + now - previous)
        local retry = 0
        if credit >= creditsPerToken then
            credit = credit - creditsPerToken
        else
            retry = creditsPerToken - credit
        end
        redis.call('HSET', KEYS[1], 'credit', credit, 'updated', now)
        redis.call('PEXPIRE', KEYS[1], capacity)
        return retry
        """;

    public async Task<TimeSpan> ConsumeAsync(string userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = $"{redisOptions.Value.InstanceName}rate-limit:user:{userId}";
        var retry = await redis.GetDatabase()
            .ScriptEvaluateAsync(ConsumeToken, [key], [limits.Value.UserTokenLimit])
            .WaitAsync(cancellationToken);

        return TimeSpan.FromMilliseconds((long)retry);
    }
}
