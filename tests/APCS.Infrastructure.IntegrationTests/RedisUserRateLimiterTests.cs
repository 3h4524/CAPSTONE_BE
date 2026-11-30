using APCS.Infrastructure.Options;
using APCS.Infrastructure.Services;
using StackExchange.Redis;

namespace APCS.Infrastructure.IntegrationTests;

[TestClass]
public sealed class RedisUserRateLimiterTests
{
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
        var limits = Microsoft.Extensions.Options.Options.Create(new RateLimitingOptions());
        var first = new RedisUserRateLimiter(firstConnection, options, limits);
        var second = new RedisUserRateLimiter(secondConnection, options, limits);
        var userId = Guid.NewGuid().ToString();

        var results = await Task.WhenAll(Enumerable.Range(0, 65)
            .Select(index => (index % 2 == 0 ? first : second).ConsumeAsync(userId, default)));

        Assert.AreEqual(60, results.Count(wait => wait == TimeSpan.Zero));
        var retryAfter = results.Max();
        Assert.IsTrue(retryAfter > TimeSpan.Zero && retryAfter <= TimeSpan.FromSeconds(1));
        Assert.AreEqual(TimeSpan.Zero, await second.ConsumeAsync(Guid.NewGuid().ToString(), default));

        await Task.Delay(retryAfter + TimeSpan.FromMilliseconds(25));
        Assert.AreEqual(TimeSpan.Zero, await second.ConsumeAsync(userId, default));
    }
}
