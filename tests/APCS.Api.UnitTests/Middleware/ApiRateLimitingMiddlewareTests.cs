using System.Security.Claims;
using APCS.Api.Middleware;
using APCS.Infrastructure.Options;
using APCS.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using StackExchange.Redis;

namespace APCS.Api.UnitTests.Middleware;

[TestClass]
public sealed class ApiRateLimitingMiddlewareTests
{
    [TestMethod]
    public async Task InvokeAsync_SignedInUserWithDefaultLimits_UsesThreeHundredTokenCapacityAndRefill()
    {
        const string userId = "demo-user";
        var database = new Mock<IDatabase>();
        database.Setup(redis => redis.ScriptEvaluateAsync(
                It.IsAny<string>(),
                It.Is<RedisKey[]>(keys => keys.Length == 1 && keys[0] == "test:rate-limit:v2:user:" + userId),
                It.Is<RedisValue[]>(arguments => arguments.Length == 2 && arguments[0] == 300 && arguments[1] == 300),
                CommandFlags.None))
            .ReturnsAsync(RedisResult.Create((RedisValue)0));

        var connection = new Mock<IConnectionMultiplexer>();
        connection.Setup(redis => redis.GetDatabase(-1, null)).Returns(database.Object);
        var limiter = new RedisApiRateLimiter(connection.Object, Options.Create(new RedisOptions { InstanceName = "test:" }));
        using var services = new ServiceCollection().AddSingleton(limiter).BuildServiceProvider();
        var context = new DefaultHttpContext
        {
            RequestServices = services,
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId)], "Test"))
        };
        var middleware = new ApiRateLimitingMiddleware(_ => Task.CompletedTask, Options.Create(new RateLimitingOptions()),
            NullLogger<ApiRateLimitingMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        database.VerifyAll();
    }
}
