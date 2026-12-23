using Hangfire;
using Hangfire.Dashboard;
using HCM.API.Endpoints;
using HCM.API.Hosting;
using HCM.Application;
using HCM.Infrastructure;
using HCM.Infrastructure.Identity;
using HCM.Infrastructure.Messaging;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((ctx, services, log) => log
    .ReadFrom.Configuration(ctx.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Application", "workive-hcm-api")
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj} {Properties:j}{NewLine}{Exception}"));

builder.WebHost.ConfigureKestrel(k =>
{
    k.AddServerHeader = false;
    k.Limits.MaxRequestBodySize = RequestBinder.MaxUploadBytes + 1024 * 1024;
});

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
builder.Services.AddApi(builder.Configuration, builder.Environment);

var app = builder.Build();

app.UseForwardedHeaders();
app.UseSerilogRequestLogging(o => o.GetLevel = (http, _, ex) =>
    ex is not null || http.Response.StatusCode >= 500 ? Serilog.Events.LogEventLevel.Error
    : http.Request.Path.StartsWithSegments("/health") ? Serilog.Events.LogEventLevel.Verbose : Serilog.Events.LogEventLevel.Information);
app.UseExceptionHandler();
app.UseStatusCodePages();
// Razorpay's payment window loads its script and frame from its own hosts; allowed only where Razorpay is set up.
var paymentCsp = app.Services.CreateScope().ServiceProvider.GetRequiredService<HCM.Application.Common.Abstractions.IRazorpayCheckout>().KeyId is null ? ""
    : "; script-src 'self' https://checkout.razorpay.com; frame-src 'self' https://api.razorpay.com https://checkout.razorpay.com";
app.Use(async (http, next) =>
{
    var h = http.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    h.XFrameOptions = "DENY";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    h["Permissions-Policy"] = "camera=(self), geolocation=(self), microphone=()";
    if (!http.Request.Path.StartsWithSegments("/scalar") && !http.Request.Path.StartsWithSegments("/jobs"))
        h.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data: blob: https:; style-src 'self' 'unsafe-inline'; connect-src 'self' wss: https:; " +
                                  "font-src 'self' data:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'" + paymentCsp;
    await next();
});
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseResponseCompression();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    // Hashed bundles (/assets/*) never change and can be cached for a year; the app shell, service worker and manifest
    // must be revalidated on every load so a new release is picked up at once.
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl =
        ctx.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache"
});
app.UseCors();
app.UseAuthentication();
app.UseMiddleware<TenantResolutionMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();

app.MapApi();
app.MapHub<NotificationHub>("/hubs/notifications");
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") }).AllowAnonymous();
app.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();
app.MapScalarApiReference("/scalar", o => o.WithTitle("WorkIVE HCM API")).AllowAnonymous();
app.MapHangfireDashboard("/jobs", new DashboardOptions
{
    Authorization = [new PlatformAdminDashboardFilter(app.Environment.IsDevelopment())],
    DisplayStorageConnectionString = false
});
// Single-page app: anything that is not an API, hub, health or docs route serves index.html.
app.MapFallbackToFile("index.html", new StaticFileOptions
{
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache"
}).AllowAnonymous();

app.Run();

/// <summary>Hangfire dashboard: platform administrators only (any local request in development).</summary>
internal sealed class PlatformAdminDashboardFilter(bool development) : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        var http = context.GetHttpContext();
        if (development && http.Connection.RemoteIpAddress is { } ip && System.Net.IPAddress.IsLoopback(ip)) return true;
        return http.User.FindFirst(HcmClaims.PlatformAdmin)?.Value == "1";
    }
}

public partial class Program;
