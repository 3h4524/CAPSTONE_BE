using APCS.Api.Extensions;
using APCS.Common.Constants;
using APCS.Infrastructure.Options;
using APCS.Infrastructure.Services;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace APCS.Api.Middleware;

public sealed class UserRateLimitingMiddleware(
    RequestDelegate next,
    IOptions<RateLimitingOptions> limits,
    ILogger<UserRateLimitingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!limits.Value.Enabled
            || context.GetEndpoint()?.Metadata.GetMetadata<DisableRateLimitingAttribute>() is not null
            || ApiRateLimiting.UserId(context.User) is not { } userId)
        {
            await next(context);
            return;
        }

        var limiter = context.RequestServices.GetRequiredService<RedisUserRateLimiter>();
        TimeSpan retryAfter;
        try
        {
            retryAfter = await limiter.ConsumeAsync(userId, context.RequestAborted);
        }
        catch (RedisException exception)
        {
            logger.LogError(exception, "The user rate limiter could not complete the Redis check.");
            await ApiRateLimiting.WriteProblemAsync(context, StatusCodes.Status503ServiceUnavailable,
                ErrorCodes.ExternalServiceUnavailable, "Rate limiting service unavailable.", context.RequestAborted);
            return;
        }

        if (retryAfter > TimeSpan.Zero)
        {
            await ApiRateLimiting.WriteRejectionAsync(context, retryAfter, context.RequestAborted);
            return;
        }

        await next(context);
    }
}
