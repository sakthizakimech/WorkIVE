using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using HCM.API.Endpoints;
using HCM.Infrastructure.Identity;
using HCM.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.Tokens;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace HCM.API.Hosting;

public static class ApiServices
{
    public const string SmartScheme = "Smart";

    public static IServiceCollection AddApi(this IServiceCollection services, IConfiguration configuration, IHostEnvironment env)
    {
        services.ConfigureHttpJsonOptions(o => Configure(o.SerializerOptions));
        services.AddProblemDetails();
        services.AddExceptionHandler<ApiExceptionHandler>();
        services.AddOpenApi(o => o.AddDocumentTransformer((doc, _, _) =>
        {
            doc.Info.Title = "WorkIVE HCM API";
            doc.Info.Version = "v1";
            doc.Info.Description = "Multi-tenant HCM platform. Authenticate with a Bearer access token (POST /api/v1/auth/login) or an X-Api-Key header.";
            return Task.CompletedTask;
        }));

        // ---- Authentication: Bearer JWT for people, X-Api-Key for integrations ----
        var jwt = configuration.GetSection("Jwt").Get<JwtOptions>() ?? throw new InvalidOperationException("Jwt section is missing.");
        services.AddAuthentication(SmartScheme)
            .AddPolicyScheme(SmartScheme, "Bearer or API key", o =>
                o.ForwardDefaultSelector = http => http.Request.Headers.ContainsKey(ApiKeyAuthentication.Header) ? ApiKeyAuthentication.Scheme : JwtBearerDefaults.AuthenticationScheme)
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthentication>(ApiKeyAuthentication.Scheme, null)
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, o =>
            {
                o.MapInboundClaims = false;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Issuer, ValidAudience = jwt.Audience, IssuerSigningKey = jwt.Key, ValidateIssuerSigningKey = true,
                    NameClaimType = HcmClaims.Name, ClockSkew = TimeSpan.FromSeconds(30)
                };
                o.Events = new JwtBearerEvents
                {
                    // Browsers cannot set headers on WebSocket connections: SignalR sends the token in the query string.
                    OnMessageReceived = ctx =>
                    {
                        if (ctx.HttpContext.Request.Path.StartsWithSegments("/hubs") && ctx.Request.Query["access_token"].ToString() is { Length: > 0 } t) ctx.Token = t;
                        return Task.CompletedTask;
                    },
                    OnTokenValidated = async ctx =>
                    {
                        var validator = ctx.HttpContext.RequestServices.GetRequiredService<SessionValidator>();
                        if (!await validator.IsValidAsync(ctx.Principal!, ctx.HttpContext.RequestAborted)) ctx.Fail("Session revoked.");
                    }
                };
            });
        services.AddAuthorization();

        // ---- Rate limiting (per user, falling back to client IP) ----
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(RateLimits.Sensitive, http => RateLimitPartition.GetFixedWindowLimiter("s:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = configuration.GetValue("RateLimits:SensitivePerMinute", 10), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.AddPolicy(RateLimits.ClientErrors, http => RateLimitPartition.GetFixedWindowLimiter("e:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
            {
                var key = http.User.FindFirst(HcmClaims.ApiKey)?.Value ?? http.User.FindFirst(HcmClaims.UserId)?.Value ?? http.Connection.RemoteIpAddress?.ToString() ?? "anon";
                return RateLimitPartition.GetTokenBucketLimiter(key, _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = configuration.GetValue("RateLimits:BurstPerClient", 200), TokensPerPeriod = configuration.GetValue("RateLimits:PerSecondPerClient", 20),
                    ReplenishmentPeriod = TimeSpan.FromSeconds(1), QueueLimit = 0, AutoReplenishment = true
                });
            });
        });

        services.AddCors(o => o.AddDefaultPolicy(p =>
        {
            var origins = (configuration["Cors:Origins"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (origins.Length > 0) p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials().WithExposedHeaders("Content-Disposition");
        }));
        services.AddResponseCompression(o =>
        {
            o.EnableForHttps = true;
            o.Providers.Add<BrotliCompressionProvider>();
            o.Providers.Add<GzipCompressionProvider>();
        });
        services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
            o.KnownIPNetworks.Clear();
            o.KnownProxies.Clear();
            o.ForwardLimit = configuration.GetValue("App:ProxyHops", 1);
        });
        services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = RequestBinder.MaxUploadBytes + 1024 * 1024);

        services.AddHealthChecks()
            .AddDbContextCheck<HcmDbContext>("database", tags: ["ready"])
            .AddCheck<CacheHealthCheck>("cache", tags: ["ready"]);

        // ---- OpenTelemetry (OTLP exporter when OTEL_EXPORTER_OTLP_ENDPOINT is set) ----
        var otlp = !string.IsNullOrEmpty(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);
        services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(configuration["OTEL_SERVICE_NAME"] ?? "workive-hcm-api", serviceVersion: typeof(ApiServices).Assembly.GetName().Version?.ToString()))
            .WithTracing(t =>
            {
                t.AddAspNetCoreInstrumentation(o => o.Filter = http => !http.Request.Path.StartsWithSegments("/health"))
                 .AddHttpClientInstrumentation()
                 .AddSource("Microsoft.EntityFrameworkCore");
                if (otlp) t.AddOtlpExporter();
            })
            .WithMetrics(m =>
            {
                m.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddRuntimeInstrumentationIfAvailable();
                if (otlp) m.AddOtlpExporter();
            });
        return services;
    }

    public static void Configure(JsonSerializerOptions o)
    {
        o.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        o.PropertyNameCaseInsensitive = true;
        o.NumberHandling = JsonNumberHandling.AllowReadingFromString;
        o.Converters.Add(new JsonStringEnumConverter());
        o.Converters.Add(new HCM.Application.Common.Models.UtcDateTimeConverter());
        o.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
    }

    private static MeterProviderBuilder AddRuntimeInstrumentationIfAvailable(this MeterProviderBuilder builder) =>
        builder.AddMeter("System.Runtime", "Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Server.Kestrel");
}

public sealed class CacheHealthCheck(HCM.Application.Common.Abstractions.ICacheService cache) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            await cache.SetAsync("health:ping", DateTime.UtcNow.Ticks, TimeSpan.FromSeconds(30), ct);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Degraded("Cache unavailable.", ex);
        }
    }
}
