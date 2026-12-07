using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Security;
using HCM.Domain.Employees;
using HCM.Domain.Organization;
using HCM.Domain.Security;
using HCM.Domain.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Workflow;

public interface IApproverResolver
{
    Task<IReadOnlyList<ResolvedApprover>> ResolveAsync(ApproverType type, string? value, Guid? subjectEmployeeId, Guid initiatorUserId, CancellationToken ct);
}

public sealed class ApproverResolver(IReadStore db, IUserDirectory users) : IApproverResolver
{
    public async Task<IReadOnlyList<ResolvedApprover>> ResolveAsync(ApproverType type, string? value, Guid? subjectEmployeeId, Guid initiatorUserId, CancellationToken ct)
    {
        var employee = subjectEmployeeId is null ? null : await db.Query<Employee>()
            .Where(e => e.Id == subjectEmployeeId)
            .Select(e => new EmployeeRef(e.Id, e.ManagerId, e.DepartmentId, e.LegalEntityId, e.CountryCode))
            .FirstOrDefaultAsync(ct);

        IReadOnlyList<Guid> userIds = type switch
        {
            ApproverType.LineManager => await ManagerChainAsync(employee, 1, ct),
            ApproverType.NthLevelManager => await ManagerChainAsync(employee, int.TryParse(value, out var n) ? Math.Clamp(n, 1, 10) : 2, ct),
            ApproverType.DepartmentHead => await DepartmentHeadAsync(employee, ct),
            ApproverType.Role => await GroupMembersAsync(g => g.Code == (value ?? string.Empty).ToUpper(), employee, ct),
            ApproverType.UserGroup => Guid.TryParse(value, out var gid) ? await GroupMembersAsync(g => g.Id == gid, employee, ct) : [],
            ApproverType.SpecificUser => Guid.TryParse(value, out var uid) ? [uid] : [],
            ApproverType.Initiator => [initiatorUserId],
            _ => []
        };

        if (userIds.Count == 0) return [];
        var entries = await users.GetManyAsync(userIds, ct);
        return entries.Where(e => e.IsActive).Select(e => new ResolvedApprover(e.UserId, e.DisplayName)).ToList();
    }

    private sealed record EmployeeRef(Guid Id, Guid? ManagerId, Guid DepartmentId, Guid LegalEntityId, string CountryCode);

    /// <summary>Returns the user of the n-th manager up the reporting line (1 = direct manager).</summary>
    private async Task<IReadOnlyList<Guid>> ManagerChainAsync(EmployeeRef? employee, int level, CancellationToken ct)
    {
        if (employee is null) return [];
        Guid? current = employee.ManagerId;
        for (var i = 1; i < level && current is not null; i++)
        {
            var id = current;
            current = await db.Query<Employee>().Where(e => e.Id == id).Select(e => e.ManagerId).FirstOrDefaultAsync(ct);
        }
        if (current is null) return [];
        var map = await users.UserIdsByEmployeeAsync([current.Value], ct);
        return map.TryGetValue(current.Value, out var userId) ? [userId] : [];
    }

    private async Task<IReadOnlyList<Guid>> DepartmentHeadAsync(EmployeeRef? employee, CancellationToken ct)
    {
        if (employee is null) return [];
        var head = await db.Query<Department>().Where(d => d.Id == employee.DepartmentId).Select(d => d.HeadEmployeeId).FirstOrDefaultAsync(ct);
        if (head is null || head == employee.Id)
        {
            // Department head requesting: escalate to parent department head.
            var parentId = await db.Query<Department>().Where(d => d.Id == employee.DepartmentId).Select(d => d.ParentId).FirstOrDefaultAsync(ct);
            if (parentId is null) return [];
            head = await db.Query<Department>().Where(d => d.Id == parentId).Select(d => d.HeadEmployeeId).FirstOrDefaultAsync(ct);
            if (head is null) return [];
        }
        var map = await users.UserIdsByEmployeeAsync([head.Value], ct);
        return map.TryGetValue(head.Value, out var userId) ? [userId] : [];
    }

    /// <summary>Group members whose data scope covers the subject employee (e.g. HR of the employee's legal entity only).</summary>
    private async Task<IReadOnlyList<Guid>> GroupMembersAsync(System.Linq.Expressions.Expression<Func<UserGroup, bool>> groupFilter, EmployeeRef? employee, CancellationToken ct)
    {
        var groupIds = await db.Query<UserGroup>().Where(groupFilter).Select(g => g.Id).ToListAsync(ct);
        var members = await db.Query<UserGroupMember>().Where(m => groupIds.Contains(m.UserGroupId))
            .Select(m => new { m.UserId, m.DataScope, m.ScopeValue }).ToListAsync(ct);
        if (employee is null) return members.Select(m => m.UserId).Distinct().ToList();

        var memberUsers = await users.GetManyAsync(members.Select(m => m.UserId).Distinct(), ct);
        var memberEmployeeIds = memberUsers.Where(u => u.EmployeeId is not null).Select(u => u.EmployeeId!.Value).ToList();
        var memberEmployees = await db.Query<Employee>().Where(e => memberEmployeeIds.Contains(e.Id))
            .Select(e => new EmployeeRef(e.Id, e.ManagerId, e.DepartmentId, e.LegalEntityId, e.CountryCode)).ToListAsync(ct);

        var result = new List<Guid>();
        foreach (var m in members)
        {
            var me = memberUsers.FirstOrDefault(u => u.UserId == m.UserId);
            var mine = me?.EmployeeId is null ? null : memberEmployees.FirstOrDefault(e => e.Id == me.EmployeeId);
            var covers = m.DataScope switch
            {
                DataScope.All => true,
                DataScope.Country => (m.ScopeValue ?? mine?.CountryCode) == employee.CountryCode,
                DataScope.LegalEntity => (Guid.TryParse(m.ScopeValue, out var le) ? le : mine?.LegalEntityId) == employee.LegalEntityId,
                DataScope.Department => (Guid.TryParse(m.ScopeValue, out var d) ? d : mine?.DepartmentId) == employee.DepartmentId,
                DataScope.Team => mine is not null && employee.ManagerId == mine.Id,
                DataScope.Own => mine is not null && mine.Id == employee.Id,
                _ => false
            };
            if (covers) result.Add(m.UserId);
        }
        return result.Distinct().ToList();
    }
}
