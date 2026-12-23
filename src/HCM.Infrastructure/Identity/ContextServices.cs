using System.Security.Claims;
using HCM.Application.Common.Abstractions;
using Microsoft.AspNetCore.Http;

namespace HCM.Infrastructure.Identity;

public static class HcmClaims
{
    public const string UserId = "sub";
    public const string TenantId = "tid";
    public const string EmployeeId = "emp";
    public const string Name = "name";
    public const string Email = "email";
    public const string Culture = "culture";
    public const string TimeZone = "tz";
    public const string TenantAdmin = "tadm";
    public const string PlatformAdmin = "padm";
    public const string SecurityVersion = "sv";
    public const string Purpose = "purpose";
    public const string ApiKey = "apikey";
}

/// <summary>
/// Tenant for the current request (set by the tenant-resolution middleware or from the token) with nestable scopes for
/// background jobs and cross-tenant operations.
/// </summary>
public sealed class TenantContext : ITenantContext
{
    private readonly Stack<(Guid? Id, string? Sub, string? Plan, string? Conn)> _scopes = new();
    private (Guid? Id, string? Sub, string? Plan, string? Conn) _current;

    public Guid? TenantId => _current.Id;
    public string? Subdomain => _current.Sub;
    public string? PlanCode => _current.Plan;
    public string? ConnectionString => _current.Conn;

    /// <summary>Sets the request's tenant (middleware only).</summary>
    public void Set(Guid? tenantId, string? subdomain, string? planCode, string? connectionString) => _current = (tenantId, subdomain, planCode, connectionString);

    public IDisposable BeginScope(Guid? tenantId, string? planCode = null)
    {
        _scopes.Push(_current);
        _current = (tenantId, tenantId == _current.Id ? _current.Sub : null, planCode, tenantId == _current.Id ? _current.Conn : null);
        return new Restore(this);
    }

    private sealed class Restore(TenantContext owner) : IDisposable
    {
        private bool _done;
        public void Dispose()
        {
            if (_done) return;
            _done = true;
            owner._current = owner._scopes.Pop();
        }
    }
}

/// <summary>Current principal from the HTTP request, overridable with RunAs for background work.</summary>
public sealed class CurrentUser(IHttpContextAccessor http) : ICurrentUser
{
    private sealed record Override(Guid UserId, Guid? EmployeeId, string? UserName, string Culture, bool IsTenantAdmin);
    private readonly Stack<Override> _overrides = new();

    private ClaimsPrincipal? Principal => http.HttpContext?.User is { Identity.IsAuthenticated: true } p ? p : null;
    private Override? Active => _overrides.Count > 0 ? _overrides.Peek() : null;
    private string? Claim(string type) => Principal?.FindFirst(type)?.Value;
    private static Guid? AsGuid(string? s) => Guid.TryParse(s, out var g) ? g : null;

    public bool IsAuthenticated => Active is not null || Principal is not null;
    public Guid? UserId => Active?.UserId ?? AsGuid(Claim(HcmClaims.UserId) ?? Claim(ClaimTypes.NameIdentifier));
    public Guid? EmployeeId => Active is { } a ? a.EmployeeId : AsGuid(Claim(HcmClaims.EmployeeId));
    public string? UserName => Active?.UserName ?? Claim(HcmClaims.Name);
    public string? Email => Active is null ? Claim(HcmClaims.Email) : null;
    /// <summary>Background overrides first, then the language chosen in the client (X-Culture), the profile claim and Accept-Language.</summary>
    public string Culture => Active?.Culture ?? ClientCulture() ?? Claim(HcmClaims.Culture) ?? HeaderCulture() ?? "en";
    public string TimeZone => Claim(HcmClaims.TimeZone) ?? "UTC";
    public bool IsPlatformAdmin => Active is null && Claim(HcmClaims.PlatformAdmin) == "1";
    public bool IsTenantAdmin => Active?.IsTenantAdmin ?? Claim(HcmClaims.TenantAdmin) == "1";
    public bool IsApiClient => Active is null && Claim(HcmClaims.ApiKey) is not null;
    // Only RunAs can set it: a token or API key carrying this id does not count.
    public bool IsSystem => Active is { IsTenantAdmin: true } a && a.UserId == Application.Features.Jobs.RecurringJobs.SystemUserId;
    public string? IpAddress => http.HttpContext?.Connection.RemoteIpAddress?.ToString();
    public Guid? SelectedLegalEntityId => Active is null ? AsGuid(http.HttpContext?.Request.Headers["X-Legal-Entity"].ToString()) : null;

    public IDisposable RunAs(Guid userId, Guid? employeeId, string? userName, string culture, bool isTenantAdmin)
    {
        _overrides.Push(new Override(userId, employeeId, userName, culture, isTenantAdmin));
        return new Pop(_overrides);
    }

    private string? ClientCulture() => http.HttpContext?.Request.Headers["X-Culture"].ToString() switch
    {
        "ar" => "ar",
        "en" => "en",
        _ => null
    };

    private string? HeaderCulture()
    {
        var lang = http.HttpContext?.Request.Headers.AcceptLanguage.ToString();
        return string.IsNullOrEmpty(lang) ? null : lang.StartsWith("ar", StringComparison.OrdinalIgnoreCase) ? "ar" : "en";
    }

    private sealed class Pop(Stack<Override> stack) : IDisposable
    {
        private bool _done;
        public void Dispose() { if (!_done) { _done = true; stack.Pop(); } }
    }
}
