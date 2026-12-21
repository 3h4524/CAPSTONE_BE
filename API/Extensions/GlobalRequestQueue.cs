using System.ComponentModel.DataAnnotations;
using System.Threading.RateLimiting;
using APCS.Common.Constants;
using APCS.Infrastructure.Options;
using Microsoft.AspNetCore.RateLimiting;

namespace APCS.Api.Extensions;

/// <summary>Registers one bounded, FIFO admission queue for ordinary HTTP requests to this API instance.</summary>
public static class GlobalRequestQueue
{
    public static IServiceCollection AddGlobalRequestQueue(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(GlobalRequestQueueOptions.SectionName).Get<GlobalRequestQueueOptions>()
            ?? new GlobalRequestQueueOptions();
        Validator.ValidateObject(settings, new ValidationContext(settings), validateAllProperties: true);
        services.AddOptions<GlobalRequestQueueOptions>()
            .Bind(configuration.GetSection(GlobalRequestQueueOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status503ServiceUnavailable;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                // Health probes and long-lived SignalR connections must never occupy an HTTP execution permit for
                // their entire connection lifetime. They already opt out of the existing API rate limiter.
                if (!settings.Enabled || context.GetEndpoint()?.Metadata.GetMetadata<DisableRateLimitingAttribute>() is not null)
                    return RateLimitPartition.GetNoLimiter("excluded");

                return RateLimitPartition.GetConcurrencyLimiter("global", _ => new ConcurrencyLimiterOptions
                {
                    PermitLimit = settings.MaxConcurrentRequests,
                    QueueLimit = settings.QueueLimit,
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                });
            });
            options.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "1";
                await ApiRateLimiting.WriteProblemAsync(context.HttpContext, StatusCodes.Status503ServiceUnavailable,
                    ErrorCodes.RequestQueueFull, "The server is busy. Try again shortly.", cancellationToken);
            };
        });

        return services;
    }
}
