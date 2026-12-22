using System.Linq.Expressions;
using HCM.Application.Common.Abstractions;
using HCM.Domain.Employees;
using HCM.Domain.Organization;
using HCM.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Common.Security;

/// <summary>
/// A membership scope turned into concrete ids: departments, legal entities and dimension values with everything below them,
/// regions as their countries, the reporting tree as employee ids. <see cref="LegalEntities"/> null means every legal entity.
/// </summary>
public sealed record ScopeGrant(DataScope Scope, string? Value, Guid? Me = null, IReadOnlyList<Guid>? Ids = null, IReadOnlyList<string>? Codes = null,
    IReadOnlyList<Guid>? LegalEntities = null)
{
    public bool IsUnrestricted => Scope == DataScope.All;

    /// <summary>Employees this grant reaches; null when it reaches nobody (e.g. a team scope for a user without an employee record).</summary>
    public Expression<Func<Employee, bool>>? Filter()
    {
        var me = Me;
        var ids = Ids ?? [];
        var codes = Codes ?? [];
        // Second-company assignments active today also bring the employee into the host manager's team and the host company and department.
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return Scope switch
        {
            DataScope.All => _ => true,
            DataScope.Own when me is not null => e => e.Id == me,
            DataScope.Team when me is not null => e => e.Id == me || e.ManagerId == me || e.FunctionalManagerId == me
                || e.SecondaryAssignments.Any(a => a.ManagerId == me && a.StartDate <= today && (a.EndDate == null || a.EndDate >= today)),
            DataScope.TeamAllLevels when ids.Count > 0 => e => ids.Contains(e.Id),
            DataScope.Department when ids.Count > 0 => e => ids.Contains(e.DepartmentId)
                || e.SecondaryAssignments.Any(a => a.DepartmentId != null && ids.Contains(a.DepartmentId.Value) && a.StartDate <= today && (a.EndDate == null || a.EndDate >= today)),
            DataScope.LegalEntity when ids.Count > 0 => e => ids.Contains(e.LegalEntityId)
                || e.SecondaryAssignments.Any(a => ids.Contains(a.LegalEntityId) && a.StartDate <= today && (a.EndDate == null || a.EndDate >= today)),
            DataScope.Country or DataScope.Region when codes.Count > 0 => e => codes.Contains(e.CountryCode),
            DataScope.Dimension when ids.Count > 0 => e => e.Dimensions.Any(d => ids.Contains(d.DimensionValueId)),
            _ => null
        };
    }

    /// <summary>Whether the grant covers a whole legal entity (company-level work such as payroll runs and setup).</summary>
    public bool CoversLegalEntity(Guid legalEntityId) => LegalEntities is null || LegalEntities.Contains(legalEntityId);
}

public interface IScopeResolver
{
    /// <summary>Resolves a membership's scope for a member whose employee record is <paramref name="memberEmployeeId"/> (null for users without one).</summary>
    Task<ScopeGrant> ResolveAsync(DataScope scope, string? value, Guid? memberEmployeeId, CancellationToken ct);
}

public sealed class ScopeResolver(IReadStore db) : IScopeResolver
{
    private Dictionary<Guid, Guid?>? _departments;
    private Dictionary<Guid, (Guid? Parent, string Country)>? _entities;
    private readonly Dictionary<Guid, (Guid Department, Guid LegalEntity, string Country, Guid[] Dimensions)?> _members = [];

    public async Task<ScopeGrant> ResolveAsync(DataScope scope, string? value, Guid? memberEmployeeId, CancellationToken ct)
    {
        var values = UserGroupMember.Split(value);
        var me = memberEmployeeId is null ? null : await MemberAsync(memberEmployeeId.Value, ct);
        var guids = values.Select(v => Guid.TryParse(v, out var g) ? g : (Guid?)null).Where(g => g is not null).Select(g => g!.Value).ToList();
        var grant = new ScopeGrant(scope, value, memberEmployeeId, LegalEntities: []);
        switch (scope)
        {
            case DataScope.All:
                return grant with { LegalEntities = null };
            case DataScope.TeamAllLevels when memberEmployeeId is not null:
                return grant with { Ids = await ReportingTreeAsync(memberEmployeeId.Value, ct) };
            case DataScope.Department:
            {
                var roots = guids.Count > 0 ? guids : me is null ? [] : [me.Value.Department];
                var parents = _departments ??= await db.Query<Department>().ToDictionaryAsync(d => d.Id, d => d.ParentId, ct);
                return grant with { Ids = Hierarchy.Subtree(roots, parents).ToList() };
            }
            case DataScope.LegalEntity:
            {
                var roots = guids.Count > 0 ? guids : me is null ? [] : [me.Value.LegalEntity];
                var entities = await EntitiesAsync(ct);
                var ids = Hierarchy.Subtree(roots, entities.ToDictionary(e => e.Key, e => e.Value.Parent)).ToList();
                return grant with { Ids = ids, LegalEntities = ids };
            }
            case DataScope.Country:
            {
                var codes = values.Count > 0 ? values.Select(v => v.ToUpperInvariant()).ToList() : me is null ? [] : [me.Value.Country];
                return grant with { Codes = codes, LegalEntities = await EntitiesInAsync(codes, ct) };
            }
            case DataScope.Region:
            {
                var regions = await db.Query<Region>().Where(r => r.IsActive).ToListAsync(ct);
                var roots = regions.Where(r => guids.Contains(r.Id) || values.Contains(r.Code, StringComparer.OrdinalIgnoreCase)).Select(r => r.Id).ToList();
                var ids = Hierarchy.Subtree(roots, regions.ToDictionary(r => r.Id, r => r.ParentId));
                var codes = regions.Where(r => ids.Contains(r.Id)).SelectMany(r => r.CountryCodes).Distinct().ToList();
                return grant with { Codes = codes, LegalEntities = await EntitiesInAsync(codes, ct) };
            }
            case DataScope.Dimension:
            {
                var roots = guids.Count > 0 ? guids : me?.Dimensions.ToList() ?? [];
                var all = await db.Query<DimensionValue>().Select(v => new { v.Id, v.ParentId }).ToDictionaryAsync(v => v.Id, v => v.ParentId, ct);
                return grant with { Ids = Hierarchy.Subtree(roots, all).ToList() };
            }
            default:
                return grant;
        }
    }

    private async Task<(Guid Department, Guid LegalEntity, string Country, Guid[] Dimensions)?> MemberAsync(Guid employeeId, CancellationToken ct)
    {
        if (_members.TryGetValue(employeeId, out var cached)) return cached;
        var e = await db.QueryIncludingDeleted<Employee>().Where(x => x.Id == employeeId)
            .Select(x => new { x.DepartmentId, x.LegalEntityId, x.CountryCode, Dimensions = x.Dimensions.Select(d => d.DimensionValueId).ToList() }).FirstOrDefaultAsync(ct);
        return _members[employeeId] = e is null ? null : (e.DepartmentId, e.LegalEntityId, e.CountryCode, e.Dimensions.ToArray());
    }

    private async Task<Dictionary<Guid, (Guid? Parent, string Country)>> EntitiesAsync(CancellationToken ct) =>
        _entities ??= (await db.Query<LegalEntity>().Select(l => new { l.Id, l.ParentId, l.CountryCode }).ToListAsync(ct)).ToDictionary(l => l.Id, l => (l.ParentId, l.CountryCode));

    private async Task<List<Guid>> EntitiesInAsync(IReadOnlyCollection<string> countries, CancellationToken ct) =>
        (await EntitiesAsync(ct)).Where(e => countries.Contains(e.Value.Country, StringComparer.OrdinalIgnoreCase)).Select(e => e.Key).ToList();

    /// <summary>The member and everyone below them through line or dotted-line reporting, at any depth.</summary>
    private async Task<List<Guid>> ReportingTreeAsync(Guid root, CancellationToken ct)
    {
        var links = await db.Query<Employee>().Where(e => e.Status != EmploymentStatus.Terminated && (e.ManagerId != null || e.FunctionalManagerId != null))
            .Select(e => new { e.Id, e.ManagerId, e.FunctionalManagerId }).ToListAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var secondary = await db.Query<SecondaryAssignment>().Where(a => a.ManagerId != null && a.StartDate <= today && (a.EndDate == null || a.EndDate >= today))
            .Select(a => new { a.ManagerId, a.EmployeeId }).ToListAsync(ct);
        var children = links.SelectMany(l => new[] { (Parent: l.ManagerId, l.Id), (Parent: l.FunctionalManagerId, l.Id) })
            .Concat(secondary.Select(a => (Parent: a.ManagerId, Id: a.EmployeeId)))
            .Where(x => x.Parent is not null).ToLookup(x => x.Parent!.Value, x => x.Id);
        var result = new HashSet<Guid>();
        var stack = new Stack<Guid>([root]);
        while (stack.Count > 0)
        {
            var id = stack.Pop();
            if (!result.Add(id)) continue;
            foreach (var c in children[id]) stack.Push(c);
        }
        return result.ToList();
    }
}
