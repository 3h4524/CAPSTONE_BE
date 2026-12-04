using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using APCS.Common.Constants;
using APCS.Infrastructure.Options;
using Microsoft.AspNetCore.Mvc;

namespace APCS.Api.Extensions;

public static class ApiRateLimiting
{
    public const string AuthPolicy = "auth";
    public const string OtpPolicy = "auth-otp";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitingOptions>()
            .Bind(configuration.GetSection(RateLimitingOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        return services;
    }

    internal static string? UserId(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true
            ? user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue(JwtRegisteredClaimNames.Sub)
            : null;

    internal static string ClientIp(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        return (address?.IsIPv4MappedToIPv6 == true ? address.MapToIPv4() : address)?.ToString() ?? "unknown";
    }

    internal static ValueTask WriteRejectionAsync(HttpContext context, TimeSpan retryAfter, CancellationToken cancellationToken)
    {
        var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
        context.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        return WriteProblemAsync(context, StatusCodes.Status429TooManyRequests, ErrorCodes.TooManyRequests,
            $"Too many requests. Try again in {seconds} seconds.", cancellationToken);
    }

    internal static async ValueTask WriteProblemAsync(
        HttpContext context, int status, string code, string title, CancellationToken cancellationToken)
    {
        var response = context.Response;
        response.StatusCode = status;
        response.ContentType = "application/problem+json";

        var problem = new ProblemDetails
        {
            Type = $"https://apcs/errors/{code}",
            Title = title,
            Status = status
        };
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = context.TraceIdentifier;

        await JsonSerializer.SerializeAsync(response.Body, problem, JsonOptions, cancellationToken);
    }
}
