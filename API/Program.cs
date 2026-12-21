using System.Text;
using APCS.Api.Auth;
using APCS.Api.Extensions;
using APCS.Api.Hubs;
using APCS.Api.Middleware;
using APCS.Application;
using APCS.Application.Abstractions.Caching;
using APCS.Common.Constants;
using APCS.Common.Extensions;
using APCS.Infrastructure;
using APCS.Infrastructure.Options;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

DotEnvLoader.Load();

var builder = WebApplication.CreateBuilder(args);
var jwtOptions = builder.Configuration.GetRequiredOptions<JwtOptions>(ConfigurationSections.Jwt);
var allowedOrigins = builder.Configuration.GetOptionalStringArray(ConfigurationKeys.Cors.AllowedOrigins);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "APCS API",
        Version = "v1"
    });

    var bearerScheme = new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Description = "Enter: Bearer {access token}",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = JwtBearerDefaults.AuthenticationScheme,
        BearerFormat = "JWT",
        Reference = new OpenApiReference
        {
            Type = ReferenceType.SecurityScheme,
            Id = JwtBearerDefaults.AuthenticationScheme
        }
    };

    options.AddSecurityDefinition(JwtBearerDefaults.AuthenticationScheme, bearerScheme);
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        [bearerScheme] = Array.Empty<string>()
    });
});

builder.Services.AddApiRateLimiting(builder.Configuration);
builder.Services.AddGlobalRequestQueue(builder.Configuration);
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
    {
        if (allowedOrigins.Length > 0)
        {
            policy.WithOrigins(allowedOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials();
        }
        else
        {
            policy.AllowAnyHeader()
                .AllowAnyMethod();
        }
    });
});

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };

        // The access token never reaches client-side JS: it travels only in the HttpOnly
        // __Host-apcs_access cookie, so it is read from there instead of an Authorization
        // header. Falling through when the cookie is absent keeps the Authorization header
        // path available for non-browser callers (Swagger, future mobile clients).
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                if (context.Request.Cookies.TryGetValue(
                        AuthConstants.AccessTokenCookieName, out var accessToken)
                    && !string.IsNullOrEmpty(accessToken))
                {
                    context.Token = accessToken;
                }

                // SignalR fallback: Đọc Token từ URL nếu Cookie không đi kèm được trên WebSocket
                var path = context.HttpContext.Request.Path;
                if (string.IsNullOrEmpty(context.Token) && (path.StartsWithSegments("/hubs/support") || path.StartsWithSegments("/hubs/notification") || path.StartsWithSegments("/hubs/workflow")))
                {
                    var accessTokenQuery = context.Request.Query["access_token"];
                    if (!string.IsNullOrEmpty(accessTokenQuery))
                    {
                        context.Token = accessTokenQuery;
                    }
                }

                return Task.CompletedTask;
            }
        };
    })
    .AddScheme<AuthenticationSchemeOptions, TestReportProxyAuthenticationHandler>(
        TestReportProxyAuthenticationHandler.SchemeName, _ => { });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(TestReportProxyAuthenticationHandler.AccessPolicy, policy => policy
        .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme, TestReportProxyAuthenticationHandler.SchemeName)
        .RequireAuthenticatedUser()
        .RequireAssertion(context => context.User.IsInRole("Admin")
            || context.User.IsInRole("Super Admin")
            || context.User.Identities.Any(identity => identity.IsAuthenticated
                && identity.AuthenticationType == TestReportProxyAuthenticationHandler.SchemeName)));
builder.Services.AddSignalR();
builder.Services.AddScoped<APCS.Application.Features.Workflows.ISceneVideoNotifier, APCS.Api.Hubs.SceneVideoNotifier>();
builder.Services.AddScoped<APCS.Application.Features.Workflows.IWorkflowRunNotifier, APCS.Api.Hubs.WorkflowRunNotifier>();
builder.Services.AddScoped<APCS.Application.Features.DesignGeneration.IDesignJobNotifier, APCS.Api.Hubs.DesignJobNotifier>();
builder.Services.AddScoped<APCS.Application.Abstractions.Notifications.ISupportTicketNotifier, APCS.Api.Hubs.SupportTicketNotifier>();
builder.Services.AddScoped<APCS.Application.Abstractions.Notifications.INotificationHubClient, APCS.Api.Hubs.NotificationHubClient>();
builder.Services.AddSingleton<APCS.Application.Features.TestReports.ITestReportRunBroadcaster, APCS.Api.Hubs.TestReportRunBroadcaster>();
builder.Services.AddHealthChecks();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

app.UseMiddleware<GlobalExceptionMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();

    app.MapGet("/api/dev/redis-test", async (
        ICacheService cache,
        CancellationToken cancellationToken) =>
    {
        const string key = "dev:redis-test";

        var payload = new
        {
            Message = "Redis works",
            Time = DateTime.UtcNow
        };

        await cache.SetAsync(key, payload, TimeSpan.FromMinutes(1), cancellationToken);

        var cached = await cache.GetAsync<object>(key, cancellationToken);

        return Results.Ok(cached);
    });

    // One-time (or on-ngrok-restart) dev setup: registers the webhook URL PayOS should call.
    // Example: curl -X POST "http://localhost:5191/api/dev/confirm-payos-webhook?url=https://<id>.ngrok-free.app/api/subscriptions/webhooks/payos"
    app.MapPost("/api/dev/confirm-payos-webhook", async (
        string url,
        APCS.Application.Features.Subscriptions.Common.IPaymentGatewayClient paymentGateway,
        CancellationToken cancellationToken) =>
    {
        await paymentGateway.ConfirmWebhookAsync(url, cancellationToken);
        return Results.Ok(new { confirmed = url });
    });
}

app.UseHttpsRedirection();
app.UseCors("Frontend");
app.UseAuthentication();
app.UseRateLimiter();
app.UseMiddleware<ApiRateLimitingMiddleware>();
app.UseAuthorization();

app.MapHub<SupportHub>("/hubs/support").DisableRateLimiting();
app.MapHub<NotificationHub>("/hubs/notification").DisableRateLimiting();
app.MapHub<TestReportHub>("/hubs/test-reports").DisableRateLimiting();
app.MapHub<WorkflowHub>("/hubs/workflow").DisableRateLimiting();
app.MapControllers();
app.MapHealthChecks("/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = _ => false
}).DisableRateLimiting();
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
}).DisableRateLimiting();

app.Run();

// Exposes the entry point so tests/APCS.IntegrationTests can host the real pipeline
// through WebApplicationFactory<Program>.
public partial class Program
{
}
