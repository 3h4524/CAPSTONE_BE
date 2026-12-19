using APCS.Api.Extensions;
using APCS.Common.Constants;
using APCS.Infrastructure.Options;
using APCS.Infrastructure.Services;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using static APCS.Infrastructure.Services.RedisApiRateLimiter;

namespace APCS.Api.Middleware;

public sealed class ApiRateLimitingMiddleware(
    RequestDelegate next,
    IOptions<RateLimitingOptions> limits,
    ILogger<ApiRateLimitingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var options = limits.Value;
        var metadata = context.GetEndpoint()?.Metadata;
        if (!options.Enabled || metadata?.GetMetadata<DisableRateLimitingAttribute>() is not null)
        {
            await next(context);
            return;
        }

        var ip = ApiRateLimiting.ClientIp(context);
        var primary = ApiRateLimiting.UserId(context.User) is { } userId
            ? new TokenBucket($"user:{userId}", options.UserTokenLimit, options.UserTokensPerMinute)
            : new TokenBucket($"ip:{ip}", options.AnonymousPermitsPerMinute, options.AnonymousPermitsPerMinute);
        TokenBucket? endpoint = metadata?.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName switch
        {
            ApiRateLimiting.AuthPolicy => new TokenBucket($"auth:ip:{ip}", options.AuthPermitsPerMinute, options.AuthPermitsPerMinute),
            ApiRateLimiting.OtpPolicy => new TokenBucket($"otp:ip:{ip}", options.OtpPermitsPerMinute, options.OtpPermitsPerMinute),
            _ => null
        };

        var limiter = context.RequestServices.GetRequiredService<RedisApiRateLimiter>();
        TimeSpan retryAfter;
        try
        {
            retryAfter = await limiter.ConsumeAsync(primary, endpoint, context.RequestAborted);
        }
        catch (RedisException exception)
        {
            logger.LogError(exception, "The API rate limiter could not complete the Redis check.");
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
