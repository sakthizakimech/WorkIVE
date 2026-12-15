using HCM.Application.Common.Abstractions;
using HCM.Domain.Tenancy;
using HCM.Infrastructure.Identity;
using HCM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HCM.API.Hosting;

/// <summary>
/// Resolves the request's tenant: from the token's "tid" claim when signed in (a mismatching subdomain/header is rejected), otherwise
/// from the X-Tenant header or the host's first label (acme.app.example → "acme"). Requests for cancelled tenants are refused; suspended
/// tenants are reachable by tenant administrators only (to settle billing).
/// </summary>
public sealed class TenantResolutionMiddleware(RequestDelegate next, IConfiguration configuration)
{
    public const string Header = "X-Tenant";
    private sealed record TenantInfo(Guid Id, string Subdomain, TenantStatus Status, string? ConnectionString);
    private readonly string[] _baseHosts = (configuration["App:BaseDomains"] ?? "localhost").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public async Task InvokeAsync(HttpContext http, TenantContext tenant, ICacheService cache, IServiceProvider services)
    {
        var requested = http.Request.Headers[Header].ToString() is { Length: > 0 } h ? h.Trim().ToLowerInvariant() : SubdomainOf(http.Request.Host.Host);
        TenantInfo? info = null;
        if (Guid.TryParse(http.User.FindFirst(HcmClaims.TenantId)?.Value, out var claimed))
        {
            info = await LoadAsync(cache, services, $"tenant:id:{claimed}", t => t.Id == claimed, http.RequestAborted);
            if (info is not null && requested is not null && !string.Equals(info.Subdomain, requested, StringComparison.OrdinalIgnoreCase))
            {
                await Reject(http, StatusCodes.Status403Forbidden, "tenant_mismatch", "Your session belongs to another organisation.");
                return;
            }
        }
        else if (requested is not null)
        {
            info = await LoadAsync(cache, services, $"tenant:sub:{requested}", t => t.Subdomain == requested, http.RequestAborted);
        }

        if (info is not null)
        {
            var isAdmin = http.User.FindFirst(HcmClaims.TenantAdmin)?.Value == "1" || http.User.FindFirst(HcmClaims.PlatformAdmin)?.Value == "1";
            if (info.Status == TenantStatus.Cancelled && http.User.Identity?.IsAuthenticated == true && !isAdmin)
            {
                await Reject(http, StatusCodes.Status403Forbidden, "tenant_cancelled", "This organisation's subscription has been cancelled.");
                return;
            }
            if (info.Status == TenantStatus.Suspended && http.User.Identity?.IsAuthenticated == true && !isAdmin)
            {
                await Reject(http, StatusCodes.Status403Forbidden, "tenant_suspended", "This organisation is suspended. Please contact your administrator.");
                return;
            }
            tenant.Set(info.Id, info.Subdomain, null, info.ConnectionString);
        }
        await next(http);
    }

    private string? SubdomainOf(string host)
    {
        foreach (var b in _baseHosts)
            if (host.EndsWith("." + b, StringComparison.OrdinalIgnoreCase))
            {
                var label = host[..^(b.Length + 1)];
                return label.Contains('.') || label is "www" or "app" or "api" ? null : label.ToLowerInvariant();
            }
        return null;
    }

    private static async Task<TenantInfo?> LoadAsync(ICacheService cache, IServiceProvider services, string key, System.Linq.Expressions.Expression<Func<Tenant, bool>> filter, CancellationToken ct) =>
        await cache.GetOrCreateAsync(key, async c =>
        {
            var db = services.GetRequiredService<HcmDbContext>();
            return await db.Set<Tenant>().IgnoreQueryFilters().AsNoTracking().Where(t => !t.IsDeleted).Where(filter)
                .Select(t => new TenantInfo(t.Id, t.Subdomain, t.Status, t.ConnectionString)).FirstOrDefaultAsync(c);
        }, TimeSpan.FromMinutes(5), ct);

    private static Task Reject(HttpContext http, int status, string code, string message)
    {
        http.Response.StatusCode = status;
        return http.Response.WriteAsJsonAsync(new { status, title = message, code }, http.RequestAborted);
    }
}
