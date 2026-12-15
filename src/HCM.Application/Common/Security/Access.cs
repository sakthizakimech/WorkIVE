using System.Linq.Expressions;
using HCM.Application.Common.Abstractions;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Common.Security;

public sealed record ScopeGrant(DataScope Scope, string? Value);

/// <summary>Effective permissions and data scopes of a user, aggregated over all group memberships.</summary>
public sealed record UserAccess(
    Guid UserId,
    Guid? EmployeeId,
    Guid? DepartmentId,
    Guid? LegalEntityId,
    string? CountryCode,
    bool IsTenantAdmin,
    IReadOnlyDictionary<string, IReadOnlyList<ScopeGrant>> Grants,
    IReadOnlySet<string> UnmaskedFields,
    IReadOnlyList<string> GroupCodes)
{
    public bool Has(string permission) => IsTenantAdmin || Grants.ContainsKey(permission);
    public IReadOnlyCollection<string> PermissionCodes => IsTenantAdmin ? Permissions.All.Where(p => !Permissions.IsPlatformPermission(p.Code)).Select(p => p.Code).ToList() : Grants.Keys.ToList();
}

public static class MaskedFields
{
    public const string Salary = "salary";
    public const string Bank = "bank";
    public const string NationalId = "nationalId";
    public const string DateOfBirth = "dateOfBirth";
    public const string PersonalContact = "personalContact";
    public static readonly string[] All = [Salary, Bank, NationalId, DateOfBirth, PersonalContact];

    public static string Mask(string? value, int visible = 4) =>
        string.IsNullOrEmpty(value) ? string.Empty : value.Length <= visible ? new string('•', value.Length) : new string('•', value.Length - visible) + value[^visible..];
}

public interface IAccessService
{
    Task<UserAccess> GetAsync(CancellationToken ct);
    Task<bool> HasPermissionAsync(string permission, CancellationToken ct);
    Task EnsurePermissionAsync(string permission, CancellationToken ct);
    /// <summary>Expression restricting employees to those the user may act on with the given permission.</summary>
    Task<Expression<Func<Employee, bool>>> EmployeeFilterAsync(string permission, CancellationToken ct);
    Task<IQueryable<Guid>> ScopedEmployeeIdsAsync(string permission, CancellationToken ct);
    /// <summary>True when the user sees every employee for the permission (tenant admin or an All-scope grant).</summary>
    Task<bool> HasUnrestrictedScopeAsync(string permission, CancellationToken ct);
    Task<bool> CanAccessEmployeeAsync(Guid employeeId, string permission, CancellationToken ct);
    Task EnsureCanAccessEmployeeAsync(Guid employeeId, string permission, CancellationToken ct);
    Task<bool> CanViewFieldAsync(string field, Guid? employeeId, CancellationToken ct);
    Task InvalidateAsync(Guid tenantId, Guid? userId = null, CancellationToken ct = default);
}

public sealed class AccessService(ICurrentUser user, ITenantContext tenant, IReadStore db, ICacheService cache, IUserDirectory users) : IAccessService
{
    private UserAccess? _cached;

    public async Task<UserAccess> GetAsync(CancellationToken ct)
    {
        if (_cached is not null) return _cached;
        var userId = user.RequireUserId();
        var tenantId = tenant.RequireTenantId();
        _cached = await cache.GetOrCreateAsync($"t:{tenantId}:access:{userId}", c => LoadAsync(tenantId, userId, c), TimeSpan.FromMinutes(10), ct);
        return _cached;
    }

    private async Task<UserAccess> LoadAsync(Guid tenantId, Guid userId, CancellationToken ct)
    {
        var info = await users.GetAsync(userId, ct);
        var memberships = await db.Query<UserGroupMember>().Where(m => m.UserId == userId)
            .Join(db.Query<UserGroup>(), m => m.UserGroupId, g => g.Id, (m, g) => new { m.UserGroupId, m.DataScope, m.ScopeValue, g.Code, g.UnmaskedFields })
            .ToListAsync(ct);
        var groupIds = memberships.Select(m => m.UserGroupId).ToList();
        var permissions = await db.Query<GroupPermission>().Where(p => groupIds.Contains(p.UserGroupId))
            .Select(p => new { p.UserGroupId, p.PermissionCode }).ToListAsync(ct);

        var grants = new Dictionary<string, List<ScopeGrant>>();
        foreach (var p in permissions)
        {
            foreach (var m in memberships.Where(m => m.UserGroupId == p.UserGroupId))
            {
                if (!grants.TryGetValue(p.PermissionCode, out var list)) grants[p.PermissionCode] = list = [];
                var grant = new ScopeGrant(m.DataScope, m.ScopeValue);
                if (!list.Contains(grant)) list.Add(grant);
            }
        }

        Guid? deptId = null, leId = null;
        string? country = null;
        if (info?.EmployeeId is { } empId)
        {
            var emp = await db.Query<Employee>().Where(e => e.Id == empId).Select(e => new { e.DepartmentId, e.LegalEntityId, e.CountryCode }).FirstOrDefaultAsync(ct);
            deptId = emp?.DepartmentId;
            leId = emp?.LegalEntityId;
            country = emp?.CountryCode;
        }

        var unmasked = memberships.SelectMany(m => m.UnmaskedFields).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new UserAccess(userId, info?.EmployeeId, deptId, leId, country, info?.IsTenantAdmin ?? (user.IsTenantAdmin && user.IsApiClient),
            grants.ToDictionary(k => k.Key, v => (IReadOnlyList<ScopeGrant>)v.Value), unmasked, memberships.Select(m => m.Code).Distinct().ToList());
    }

    public async Task<bool> HasPermissionAsync(string permission, CancellationToken ct)
    {
        if (user.IsPlatformAdmin && Permissions.IsPlatformPermission(permission)) return true;
        if (tenant.TenantId is null) return user.IsPlatformAdmin;
        return (await GetAsync(ct)).Has(permission);
    }

    public async Task EnsurePermissionAsync(string permission, CancellationToken ct)
    {
        if (!await HasPermissionAsync(permission, ct)) throw new ForbiddenException($"Missing permission: {permission}.");
    }

    public async Task<Expression<Func<Employee, bool>>> EmployeeFilterAsync(string permission, CancellationToken ct)
    {
        var access = await GetAsync(ct);
        if (access.IsTenantAdmin) return _ => true;
        var me = access.EmployeeId;
        if (!access.Grants.TryGetValue(permission, out var grants) || grants.Count == 0)
            return me is null ? _ => false : e => e.Id == me; // everyone may see themselves

        if (grants.Any(g => g.Scope == DataScope.All)) return _ => true;

        Expression<Func<Employee, bool>>? combined = me is null ? null : e => e.Id == me;
        foreach (var g in grants)
        {
            Expression<Func<Employee, bool>>? part = g.Scope switch
            {
                DataScope.Own when me is not null => e => e.Id == me,
                DataScope.Team when me is not null => e => e.ManagerId == me || e.Id == me,
                DataScope.Department => ParseGuid(g.Value, access.DepartmentId) is { } d ? e => e.DepartmentId == d : null,
                DataScope.LegalEntity => ParseGuid(g.Value, access.LegalEntityId) is { } le ? e => e.LegalEntityId == le : null,
                DataScope.Country => (g.Value ?? access.CountryCode) is { } c ? e => e.CountryCode == c : null,
                _ => null
            };
            if (part is null) continue;
            combined = combined is null ? part : Or(combined, part);
        }
        return combined ?? (_ => false);
    }

    public async Task<IQueryable<Guid>> ScopedEmployeeIdsAsync(string permission, CancellationToken ct)
    {
        var filter = await EmployeeFilterAsync(permission, ct);
        return db.QueryIncludingDeleted<Employee>().Where(filter).Select(e => e.Id);
    }

    public async Task<bool> HasUnrestrictedScopeAsync(string permission, CancellationToken ct)
    {
        var access = await GetAsync(ct);
        return access.IsTenantAdmin || (access.Grants.TryGetValue(permission, out var grants) && grants.Any(g => g.Scope == DataScope.All));
    }

    public async Task<bool> CanAccessEmployeeAsync(Guid employeeId, string permission, CancellationToken ct)
    {
        var access = await GetAsync(ct);
        if (access.EmployeeId == employeeId) return true;
        if (!access.Has(permission)) return false;
        var filter = await EmployeeFilterAsync(permission, ct);
        return await db.QueryIncludingDeleted<Employee>().Where(e => e.Id == employeeId).AnyAsync(filter, ct);
    }

    public async Task EnsureCanAccessEmployeeAsync(Guid employeeId, string permission, CancellationToken ct)
    {
        if (!await CanAccessEmployeeAsync(employeeId, permission, ct))
            throw new ForbiddenException("You do not have access to this employee.");
    }

    public async Task<bool> CanViewFieldAsync(string field, Guid? employeeId, CancellationToken ct)
    {
        var access = await GetAsync(ct);
        if (access.IsTenantAdmin) return true;
        if (employeeId is not null && employeeId == access.EmployeeId) return true; // own data is never masked
        if (access.UnmaskedFields.Contains(field)) return true;
        return field switch
        {
            MaskedFields.Salary => access.Has(Permissions.Employees.SalaryView),
            MaskedFields.Bank => access.Has(Permissions.Employees.BankView),
            _ => false
        };
    }

    public Task InvalidateAsync(Guid tenantId, Guid? userId = null, CancellationToken ct = default)
    {
        _cached = null;
        return userId is null ? cache.RemoveByPrefixAsync($"t:{tenantId}:access:", ct) : cache.RemoveAsync($"t:{tenantId}:access:{userId}", ct);
    }

    private static Guid? ParseGuid(string? value, Guid? fallback) => Guid.TryParse(value, out var g) ? g : fallback;

    private static Expression<Func<Employee, bool>> Or(Expression<Func<Employee, bool>> a, Expression<Func<Employee, bool>> b)
    {
        var p = Expression.Parameter(typeof(Employee), "e");
        var left = new Rebind(a.Parameters[0], p).Visit(a.Body)!;
        var right = new Rebind(b.Parameters[0], p).Visit(b.Body)!;
        return Expression.Lambda<Func<Employee, bool>>(Expression.OrElse(left, right), p);
    }

    private sealed class Rebind(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}

public sealed record UserDirectoryEntry(Guid UserId, Guid TenantId, string UserName, string Email, string DisplayName, Guid? EmployeeId, bool IsTenantAdmin, bool IsActive, string Culture, string? PhoneNumber);

/// <summary>Read access to identity users (implemented over ASP.NET Core Identity).</summary>
public interface IUserDirectory
{
    Task<UserDirectoryEntry?> GetAsync(Guid userId, CancellationToken ct);
    Task<UserDirectoryEntry?> FindByEmployeeAsync(Guid employeeId, CancellationToken ct);
    Task<IReadOnlyList<UserDirectoryEntry>> GetManyAsync(IEnumerable<Guid> userIds, CancellationToken ct);
    Task<IReadOnlyDictionary<Guid, Guid>> UserIdsByEmployeeAsync(IEnumerable<Guid> employeeIds, CancellationToken ct);
    Task<int> CountActiveUsersAsync(CancellationToken ct);
}
