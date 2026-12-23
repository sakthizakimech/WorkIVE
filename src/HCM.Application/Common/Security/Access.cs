using System.Linq.Expressions;
using HCM.Application.Common.Abstractions;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Common.Security;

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
    /// <summary>
    /// Employees the user may act on with the permission, narrowed to the company picked in the switcher. For lists; checks on a
    /// change the user makes (hire into, transfer to) use <see cref="EmployeeAccessFilterAsync"/>.
    /// </summary>
    Task<Expression<Func<Employee, bool>>> EmployeeFilterAsync(string permission, CancellationToken ct);
    /// <summary>Employees the user may act on with the permission, whatever company is picked in the switcher.</summary>
    Task<Expression<Func<Employee, bool>>> EmployeeAccessFilterAsync(string permission, CancellationToken ct);
    /// <summary>The company picked in the switcher with the companies below it; null when none is picked.</summary>
    Task<IReadOnlyCollection<Guid>?> SelectedLegalEntitiesAsync(CancellationToken ct);
    Task<IQueryable<Guid>> ScopedEmployeeIdsAsync(string permission, CancellationToken ct);
    /// <summary>True when the user sees every employee for the permission (tenant admin or an All-scope grant).</summary>
    Task<bool> HasUnrestrictedScopeAsync(string permission, CancellationToken ct);
    Task<bool> CanAccessEmployeeAsync(Guid employeeId, string permission, CancellationToken ct);
    Task EnsureCanAccessEmployeeAsync(Guid employeeId, string permission, CancellationToken ct);
    Task<bool> CanViewFieldAsync(string field, Guid? employeeId, CancellationToken ct);
    /// <summary>Legal entities the user may work on as a whole with any of the permissions (payroll runs, company setup); null = all of them.</summary>
    Task<IReadOnlyCollection<Guid>?> LegalEntityScopeAsync(IEnumerable<string> permissions, CancellationToken ct);
    /// <summary>Throws unless the user covers the legal entity (or, for <paramref name="legalEntityId"/> null, every legal entity) with one of the permissions.</summary>
    Task EnsureLegalEntityAsync(Guid? legalEntityId, IEnumerable<string> permissions, CancellationToken ct);
    Task InvalidateAsync(Guid tenantId, Guid? userId = null, CancellationToken ct = default);
}

public sealed class AccessService(ICurrentUser user, ITenantContext tenant, IReadStore db, ICacheService cache, IUserDirectory users, IScopeResolver scopes) : IAccessService
{
    /// <summary>Group whose permissions every manager gets over their direct and dotted-line reports, member or not.</summary>
    public const string LineManagerGroup = "MANAGER";

    private UserAccess? _cached;

    public async Task<UserAccess> GetAsync(CancellationToken ct)
    {
        if (_cached is not null) return _cached;
        var userId = user.RequireUserId();
        var tenantId = tenant.RequireTenantId();
        // The scheduler has no user record to load rights from; without this every scheduled command is refused.
        if (user.IsSystem) return _cached = new UserAccess(userId, null, null, null, null, true, new Dictionary<string, IReadOnlyList<ScopeGrant>>(), new HashSet<string>(), []);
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

        Guid? deptId = null, leId = null;
        string? country = null;
        var hasReports = false;
        if (info?.EmployeeId is { } empId)
        {
            var emp = await db.Query<Employee>().Where(e => e.Id == empId).Select(e => new { e.DepartmentId, e.LegalEntityId, e.CountryCode }).FirstOrDefaultAsync(ct);
            deptId = emp?.DepartmentId;
            leId = emp?.LegalEntityId;
            country = emp?.CountryCode;
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            hasReports = await db.Query<Employee>().AnyAsync(e => (e.ManagerId == empId || e.FunctionalManagerId == empId
                || e.SecondaryAssignments.Any(a => a.ManagerId == empId && a.StartDate <= today && (a.EndDate == null || a.EndDate >= today)))
                && e.Status != EmploymentStatus.Terminated, ct);
        }

        // Managers get the line-manager group's permissions over their team without having to be added to it.
        var scoped = memberships.Select(m => (m.UserGroupId, m.DataScope, m.ScopeValue)).ToList();
        if (hasReports)
        {
            var managerGroup = await db.Query<UserGroup>().Where(g => g.Code == LineManagerGroup).Select(g => (Guid?)g.Id).FirstOrDefaultAsync(ct);
            if (managerGroup is { } mg && !groupIds.Contains(mg))
            {
                scoped.Add((mg, DataScope.Team, null));
                permissions.AddRange(await db.Query<GroupPermission>().Where(p => p.UserGroupId == mg).Select(p => new { p.UserGroupId, p.PermissionCode }).ToListAsync(ct));
            }
        }

        var resolved = new Dictionary<(DataScope, string?), ScopeGrant>();
        foreach (var (scope, value) in scoped.Select(m => (m.DataScope, m.ScopeValue)).Distinct())
            resolved[(scope, value)] = await scopes.ResolveAsync(scope, value, info?.EmployeeId, ct);

        var grants = new Dictionary<string, List<ScopeGrant>>();
        foreach (var p in permissions)
        {
            foreach (var m in scoped.Where(m => m.UserGroupId == p.UserGroupId))
            {
                if (!grants.TryGetValue(p.PermissionCode, out var list)) grants[p.PermissionCode] = list = [];
                var grant = resolved[(m.DataScope, m.ScopeValue)];
                if (!list.Contains(grant)) list.Add(grant);
            }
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
        var filter = await EmployeeAccessFilterAsync(permission, ct);
        if (await SelectedLegalEntitiesAsync(ct) is not { } selected) return filter;
        var ids = selected.ToList();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        // People assigned into the picked company from another one of the group count as its people too while the assignment runs.
        return And(filter, e => ids.Contains(e.LegalEntityId)
            || e.SecondaryAssignments.Any(a => ids.Contains(a.LegalEntityId) && a.StartDate <= today && (a.EndDate == null || a.EndDate >= today)));
    }

    private IReadOnlyCollection<Guid>? _selected;
    private bool _selectedResolved;

    public async Task<IReadOnlyCollection<Guid>?> SelectedLegalEntitiesAsync(CancellationToken ct)
    {
        if (_selectedResolved) return _selected;
        _selectedResolved = true;
        if (user.SelectedLegalEntityId is not { } root || tenant.TenantId is null) return null;
        var parents = await db.Query<Domain.Organization.LegalEntity>().Select(l => new { l.Id, l.ParentId }).ToDictionaryAsync(l => l.Id, l => l.ParentId, ct);
        // An unknown id (another tenant's, or a deleted company) selects nothing rather than everything.
        _selected = parents.ContainsKey(root) ? Domain.Organization.Hierarchy.Subtree([root], parents).ToList() : [];
        return _selected;
    }

    public async Task<Expression<Func<Employee, bool>>> EmployeeAccessFilterAsync(string permission, CancellationToken ct)
    {
        var access = await GetAsync(ct);
        if (access.IsTenantAdmin) return _ => true;
        var me = access.EmployeeId;
        if (!access.Grants.TryGetValue(permission, out var grants) || grants.Count == 0)
            return me is null ? _ => false : e => e.Id == me; // everyone may see themselves

        if (grants.Any(g => g.IsUnrestricted)) return _ => true;

        Expression<Func<Employee, bool>>? combined = me is null ? null : e => e.Id == me;
        foreach (var part in grants.Select(g => g.Filter()).OfType<Expression<Func<Employee, bool>>>())
            combined = combined is null ? part : Or(combined, part);
        return combined ?? (_ => false);
    }

    public async Task<IReadOnlyCollection<Guid>?> LegalEntityScopeAsync(IEnumerable<string> permissions, CancellationToken ct)
    {
        var allowed = await LegalEntityAccessAsync(permissions, ct);
        if (await SelectedLegalEntitiesAsync(ct) is not { } selected) return allowed;
        return allowed is null ? selected : allowed.Intersect(selected).ToList();
    }

    private async Task<IReadOnlyCollection<Guid>?> LegalEntityAccessAsync(IEnumerable<string> permissions, CancellationToken ct)
    {
        var access = await GetAsync(ct);
        if (access.IsTenantAdmin) return null;
        var result = new HashSet<Guid>();
        foreach (var p in permissions)
        {
            if (!access.Grants.TryGetValue(p, out var grants)) continue;
            foreach (var g in grants)
            {
                if (g.LegalEntities is null) return null;
                result.UnionWith(g.LegalEntities);
            }
        }
        return result;
    }

    public async Task EnsureLegalEntityAsync(Guid? legalEntityId, IEnumerable<string> permissions, CancellationToken ct)
    {
        var allowed = await LegalEntityAccessAsync(permissions, ct);
        if (allowed is null) return;
        if (legalEntityId is null)
            throw new ForbiddenException("This applies to the whole company; it needs access to every legal entity.");
        if (!allowed.Contains(legalEntityId.Value))
            throw new ForbiddenException("You do not have access to this legal entity.");
    }

    public async Task<IQueryable<Guid>> ScopedEmployeeIdsAsync(string permission, CancellationToken ct)
    {
        var filter = await EmployeeFilterAsync(permission, ct);
        return db.QueryIncludingDeleted<Employee>().Where(filter).Select(e => e.Id);
    }

    public async Task<bool> HasUnrestrictedScopeAsync(string permission, CancellationToken ct)
    {
        var access = await GetAsync(ct);
        return access.IsTenantAdmin || (access.Grants.TryGetValue(permission, out var grants) && grants.Any(g => g.IsUnrestricted));
    }

    public async Task<bool> CanAccessEmployeeAsync(Guid employeeId, string permission, CancellationToken ct)
    {
        var access = await GetAsync(ct);
        if (access.EmployeeId == employeeId) return true;
        if (!access.Has(permission)) return IsReadPermission(permission) && await HasOpenTaskForAsync(access.UserId, employeeId, ct);
        var filter = await EmployeeAccessFilterAsync(permission, ct);
        if (await db.QueryIncludingDeleted<Employee>().Where(e => e.Id == employeeId).AnyAsync(filter, ct)) return true;
        // An approver may look at the person whose request is waiting on them, even outside their usual scope.
        return IsReadPermission(permission) && await HasOpenTaskForAsync(access.UserId, employeeId, ct);
    }

    private static bool IsReadPermission(string permission) => permission.EndsWith(".View", StringComparison.Ordinal);

    private Task<bool> HasOpenTaskForAsync(Guid userId, Guid employeeId, CancellationToken ct) =>
        db.Query<Domain.Workflow.WorkflowTask>().Where(t => t.AssigneeUserId == userId && t.Status == Domain.Workflow.WorkflowTaskStatus.Pending)
            .Join(db.Query<Domain.Workflow.WorkflowInstance>(), t => t.WorkflowInstanceId, i => i.Id, (t, i) => i)
            .AnyAsync(i => i.SubjectEmployeeId == employeeId && (i.Status == Domain.Workflow.WorkflowStatus.Submitted || i.Status == Domain.Workflow.WorkflowStatus.InProgress), ct);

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

    private static Expression<Func<Employee, bool>> And(Expression<Func<Employee, bool>> a, Expression<Func<Employee, bool>> b)
    {
        var p = Expression.Parameter(typeof(Employee), "e");
        var left = new Rebind(a.Parameters[0], p).Visit(a.Body)!;
        var right = new Rebind(b.Parameters[0], p).Visit(b.Body)!;
        return Expression.Lambda<Func<Employee, bool>>(Expression.AndAlso(left, right), p);
    }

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
