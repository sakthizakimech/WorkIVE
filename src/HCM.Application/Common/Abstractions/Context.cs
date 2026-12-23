using HCM.Domain.Security;

namespace HCM.Application.Common.Abstractions;

/// <summary>The authenticated principal for the current request.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    Guid? UserId { get; }
    Guid? EmployeeId { get; }
    string? UserName { get; }
    string? Email { get; }
    string Culture { get; }
    string TimeZone { get; }
    bool IsPlatformAdmin { get; }
    bool IsTenantAdmin { get; }
    /// <summary>True when the caller authenticated with an API key rather than as a person.</summary>
    bool IsApiClient => false;
    string? IpAddress { get; }
    /// <summary>
    /// Company chosen in the top-bar switcher (X-Legal-Entity): lists and dashboards show only it and the companies below it.
    /// A view filter, never a grant: it narrows what the user may see and is ignored by background work.
    /// </summary>
    Guid? SelectedLegalEntityId => null;
    Guid RequireUserId() => UserId ?? throw new UnauthorizedAccessException("Authentication required.");
    Guid RequireEmployeeId() => EmployeeId ?? throw new Domain.Common.DomainException("Your user account is not linked to an employee record.", "no_employee");
    /// <summary>True for the scheduler's own identity: it has no user record and works with full rights in the tenant.</summary>
    bool IsSystem => false;
    /// <summary>Runs subsequent work as another user (background jobs acting on behalf of the requester). Dispose to restore.</summary>
    IDisposable RunAs(Guid userId, Guid? employeeId, string? userName, string culture, bool isTenantAdmin);
}

/// <summary>The tenant resolved for the current request (subdomain, header or JWT claim).</summary>
public interface ITenantContext
{
    Guid? TenantId { get; }
    string? Subdomain { get; }
    string? PlanCode { get; }
    string? ConnectionString { get; }
    bool HasTenant => TenantId is not null;
    Guid RequireTenantId() => TenantId ?? throw new Domain.Common.DomainException("A tenant context is required.", "tenant_required");
    /// <summary>Temporarily switch tenant (background jobs, onboarding, super-admin impersonation).</summary>
    IDisposable BeginScope(Guid? tenantId, string? planCode = null);
}

public interface IClock
{
    DateTime UtcNow { get; }
    DateOnly TodayIn(string timeZoneId);
    DateTime ToLocal(DateTime utc, string timeZoneId);
    DateTime ToUtc(DateTime local, string timeZoneId);
    TimeSpan OffsetFor(DateTime utc, string timeZoneId);
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;

    public static TimeZoneInfo Resolve(string tz)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(tz) ? "UTC" : tz); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.Utc; }
        catch (InvalidTimeZoneException) { return TimeZoneInfo.Utc; }
    }

    public DateOnly TodayIn(string timeZoneId) => DateOnly.FromDateTime(ToLocal(UtcNow, timeZoneId));
    public DateTime ToLocal(DateTime utc, string timeZoneId) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Resolve(timeZoneId));
    public DateTime ToUtc(DateTime local, string timeZoneId) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Resolve(timeZoneId));
    public TimeSpan OffsetFor(DateTime utc, string timeZoneId) => Resolve(timeZoneId).GetUtcOffset(utc);
}

/// <summary>Read side for queries: tracked-free IQueryable over any entity, with global filters applied.</summary>
public interface IReadStore
{
    IQueryable<T> Query<T>() where T : class;
    /// <summary>Same as Query but ignores the soft-delete filter (tenant filter still applies).</summary>
    IQueryable<T> QueryIncludingDeleted<T>() where T : class;
    /// <summary>Platform-level read across every tenant (super-admin console, billing jobs). Soft-delete filter still applies.</summary>
    IQueryable<T> QueryAllTenants<T>() where T : class;
}

public enum SqlDialect { SqlServer = 0, PostgreSql = 1 }

/// <summary>Dapper-based raw SQL access for reporting reads (read-replica ready).</summary>
public interface IReportingConnection
{
    /// <summary>The SQL dialect of the underlying database; report SQL is written in T-SQL and translated when needed.</summary>
    SqlDialect Dialect { get; }

    Task<IReadOnlyList<IDictionary<string, object?>>> QueryAsync(string sql, object? parameters, CancellationToken ct);
    Task<T?> ScalarAsync<T>(string sql, object? parameters, CancellationToken ct);
}
