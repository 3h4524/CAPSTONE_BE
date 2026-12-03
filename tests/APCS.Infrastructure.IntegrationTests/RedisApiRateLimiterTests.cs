using APCS.Infrastructure.Options;
using APCS.Infrastructure.Services;
using StackExchange.Redis;
using static APCS.Infrastructure.Services.RedisApiRateLimiter;

namespace APCS.Infrastructure.IntegrationTests;

[TestClass]
public sealed class RedisApiRateLimiterTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task ConsumeAsync_ConcurrentCallers_ShareSixtyTokensAndRefill()
    {
        var connectionString = Environment.GetEnvironmentVariable("APCS_TEST_REDIS_CONNECTION_STRING");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Assert.Inconclusive("Set APCS_TEST_REDIS_CONNECTION_STRING to run the opt-in Redis test.");
            return;
        }

        await using var firstConnection = await ConnectionMultiplexer.ConnectAsync(connectionString);
        await using var secondConnection = await ConnectionMultiplexer.ConnectAsync(connectionString);
        var options = Microsoft.Extensions.Options.Options.Create(new RedisOptions { InstanceName = $"APCS:test:{Guid.NewGuid():N}:" });
        var first = new RedisApiRateLimiter(firstConnection, options);
        var second = new RedisApiRateLimiter(secondConnection, options);
        var user = new TokenBucket("user:first", 60, 60);

        var cancellationToken = TestContext.CancellationToken;
        var results = await Task.WhenAll(Enumerable.Range(0, 65)
            .Select(index => (index % 2 == 0 ? first : second).ConsumeAsync(user, null, cancellationToken)));

        Assert.AreEqual(60, results.Count(wait => wait == TimeSpan.Zero));
        var retryAfter = results.Max();
        Assert.IsTrue(retryAfter > TimeSpan.Zero && retryAfter <= TimeSpan.FromSeconds(1));
        Assert.AreEqual(TimeSpan.Zero, await second.ConsumeAsync(new TokenBucket("user:second", 60, 60), null, cancellationToken));

        await Task.Delay(retryAfter + TimeSpan.FromMilliseconds(25), cancellationToken);
        Assert.AreEqual(TimeSpan.Zero, await second.ConsumeAsync(user, null, cancellationToken));
    }

    [TestMethod]
    public async Task ConsumeAsync_EndpointBucketIsEmpty_PreservesThePrimaryToken()
    {
        var connectionString = Environment.GetEnvironmentVariable("APCS_TEST_REDIS_CONNECTION_STRING");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Assert.Inconclusive("Set APCS_TEST_REDIS_CONNECTION_STRING to run the opt-in Redis test.");
            return;
        }

        await using var connection = await ConnectionMultiplexer.ConnectAsync(connectionString);
        var options = Microsoft.Extensions.Options.Options.Create(new RedisOptions { InstanceName = $"APCS:test:{Guid.NewGuid():N}:" });
        var limiter = new RedisApiRateLimiter(connection, options);
        var guest = new TokenBucket("ip:192.0.2.1", 2, 2);
        var auth = new TokenBucket("auth:ip:192.0.2.1", 1, 5);

        var cancellationToken = TestContext.CancellationToken;
        Assert.AreEqual(TimeSpan.Zero, await limiter.ConsumeAsync(guest, auth, cancellationToken));
        var authWait = await limiter.ConsumeAsync(guest, auth, cancellationToken);
        Assert.IsTrue(authWait > TimeSpan.Zero && authWait <= TimeSpan.FromSeconds(12));
        Assert.AreEqual(TimeSpan.Zero, await limiter.ConsumeAsync(guest, null, cancellationToken));
        Assert.IsGreaterThan(TimeSpan.Zero, await limiter.ConsumeAsync(guest, null, cancellationToken));
        Assert.AreEqual(TimeSpan.Zero,
            await limiter.ConsumeAsync(new TokenBucket("ip:192.0.2.2", 2, 2), null, cancellationToken));
    }
}
