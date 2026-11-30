using APCS.Infrastructure.Options;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace APCS.Infrastructure.Services;

public sealed class RedisApiRateLimiter(
    IConnectionMultiplexer redis,
    IOptions<RedisOptions> redisOptions)
{
    public readonly record struct TokenBucket(string Key, int Capacity, int TokensPerMinute);

    private const string ConsumeToken = """
        local creditsPerToken = 60000
        local time = redis.call('TIME')
        local now = tonumber(time[1]) * 1000 + math.floor(tonumber(time[2]) / 1000)
        local balances = {}
        local retry = 0

        for i, key in ipairs(KEYS) do
            local capacity = tonumber(ARGV[2 * i - 1]) * creditsPerToken
            local refillRate = tonumber(ARGV[2 * i])
            local state = redis.call('HMGET', key, 'credit', 'updated')
            local previous = tonumber(state[2]) or now
            local updated = math.max(now, previous)
            local credit = math.min(capacity, (tonumber(state[1]) or capacity) + (updated - previous) * refillRate)
            retry = math.max(retry, math.ceil((creditsPerToken - credit) / refillRate))
            balances[i] = { credit - creditsPerToken, updated, math.ceil(capacity / refillRate) }
        end

        if retry > 0 then
            return retry
        end

        for i, key in ipairs(KEYS) do
            local balance = balances[i]
            redis.call('HSET', key, 'credit', balance[1], 'updated', balance[2])
            redis.call('PEXPIRE', key, balance[3])
        end

        return 0
        """;

    public async Task<TimeSpan> ConsumeAsync(TokenBucket primary, TokenBucket? endpoint, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var prefix = $"{redisOptions.Value.InstanceName}rate-limit:v2:";
        RedisKey[] keys = [prefix + primary.Key];
        RedisValue[] arguments = [primary.Capacity, primary.TokensPerMinute];
        if (endpoint is { } scope)
        {
            keys = [prefix + primary.Key, prefix + scope.Key];
            arguments = [primary.Capacity, primary.TokensPerMinute, scope.Capacity, scope.TokensPerMinute];
        }

        var retry = await redis.GetDatabase()
            .ScriptEvaluateAsync(ConsumeToken, keys, arguments)
            .WaitAsync(cancellationToken);

        return TimeSpan.FromMilliseconds((long)retry);
    }
}
