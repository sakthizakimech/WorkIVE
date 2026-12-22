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
    /// <param name="subjectLegalEntityId">For company-level requests without an employee (payroll runs): only group members covering this entity are chosen.</param>
    Task<IReadOnlyList<ResolvedApprover>> ResolveAsync(ApproverType type, string? value, Guid? subjectEmployeeId, Guid initiatorUserId, CancellationToken ct,
        Guid? subjectLegalEntityId = null);
}

public sealed class ApproverResolver(IReadStore db, IUserDirectory users, IScopeResolver scopes) : IApproverResolver
{
    public async Task<IReadOnlyList<ResolvedApprover>> ResolveAsync(ApproverType type, string? value, Guid? subjectEmployeeId, Guid initiatorUserId, CancellationToken ct,
        Guid? subjectLegalEntityId = null)
    {
        var employee = subjectEmployeeId is null ? null : await db.Query<Employee>()
            .Where(e => e.Id == subjectEmployeeId)
            .Select(e => new EmployeeRef(e.Id, e.ManagerId, e.DepartmentId, e.LegalEntityId, e.CountryCode, e.FunctionalManagerId, e.PositionId))
            .FirstOrDefaultAsync(ct);

        IReadOnlyList<Guid> userIds = type switch
        {
            ApproverType.LineManager => await ManagerChainAsync(employee, 1, ct),
            ApproverType.NthLevelManager => await ManagerChainAsync(employee, int.TryParse(value, out var n) ? Math.Clamp(n, 1, 10) : 2, ct),
            ApproverType.DepartmentHead => await DepartmentHeadAsync(employee, ct),
            ApproverType.FunctionalManager => await UserOfAsync(employee?.FunctionalManagerId, ct),
            ApproverType.PositionManager => await PositionManagerAsync(employee, ct),
            ApproverType.Role => await GroupMembersAsync(g => g.Code == (value ?? string.Empty).ToUpper(), employee, subjectLegalEntityId, ct),
            ApproverType.UserGroup => Guid.TryParse(value, out var gid) ? await GroupMembersAsync(g => g.Id == gid, employee, subjectLegalEntityId, ct) : [],
            ApproverType.SpecificUser => Guid.TryParse(value, out var uid) ? [uid] : [],
            ApproverType.Initiator => [initiatorUserId],
            _ => []
        };

        if (userIds.Count == 0) return [];
        var entries = await users.GetManyAsync(userIds, ct);
        return entries.Where(e => e.IsActive).Select(e => new ResolvedApprover(e.UserId, e.DisplayName)).ToList();
    }

    private sealed record EmployeeRef(Guid Id, Guid? ManagerId, Guid DepartmentId, Guid LegalEntityId, string CountryCode, Guid? FunctionalManagerId, Guid? PositionId);

    private async Task<IReadOnlyList<Guid>> UserOfAsync(Guid? employeeId, CancellationToken ct)
    {
        if (employeeId is null) return [];
        var map = await users.UserIdsByEmployeeAsync([employeeId.Value], ct);
        return map.TryGetValue(employeeId.Value, out var userId) ? [userId] : [];
    }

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

    /// <summary>Head of the employee's department; when there is none (or it is the employee), the nearest head further up, across legal entities.</summary>
    private async Task<IReadOnlyList<Guid>> DepartmentHeadAsync(EmployeeRef? employee, CancellationToken ct)
    {
        if (employee is null) return [];
        var departments = await db.Query<Department>().Select(d => new { d.Id, d.ParentId, d.HeadEmployeeId }).ToDictionaryAsync(d => d.Id, ct);
        foreach (var id in Hierarchy.Ancestry(employee.DepartmentId, departments.ToDictionary(d => d.Key, d => d.Value.ParentId)))
        {
            var head = departments.GetValueOrDefault(id)?.HeadEmployeeId;
            if (head is null || head == employee.Id) continue;
            var found = await UserOfAsync(head, ct);
            if (found.Count > 0) return found;
        }
        return [];
    }

    /// <summary>
    /// Holders of the position the employee's position reports to; when that position is vacant, the holders of the next one up.
    /// Works through vacancies and acting managers without anyone keeping the line-manager field in step.
    /// </summary>
    private async Task<IReadOnlyList<Guid>> PositionManagerAsync(EmployeeRef? employee, CancellationToken ct)
    {
        if (employee?.PositionId is null) return [];
        var reportsTo = await db.Query<Position>().Select(p => new { p.Id, p.ReportsToPositionId }).ToDictionaryAsync(p => p.Id, p => p.ReportsToPositionId, ct);
        foreach (var positionId in Hierarchy.Ancestry(employee.PositionId.Value, reportsTo).Skip(1))
        {
            var holders = await db.Query<Employee>()
                .Where(e => e.PositionId == positionId && e.Id != employee.Id && e.Status != EmploymentStatus.Terminated)
                .Select(e => e.Id).ToListAsync(ct);
            if (holders.Count == 0) continue;
            var map = await users.UserIdsByEmployeeAsync(holders, ct);
            if (map.Count > 0) return map.Values.Distinct().ToList();
        }
        return [];
    }

    /// <summary>
    /// Group members whose data scope covers the subject employee (e.g. HR of the employee's legal entity only), or for company-level requests
    /// the subject legal entity. Without either, every member.
    /// </summary>
    private async Task<IReadOnlyList<Guid>> GroupMembersAsync(System.Linq.Expressions.Expression<Func<UserGroup, bool>> groupFilter, EmployeeRef? employee,
        Guid? legalEntityId, CancellationToken ct)
    {
        var groupIds = await db.Query<UserGroup>().Where(groupFilter).Select(g => g.Id).ToListAsync(ct);
        var members = await db.Query<UserGroupMember>().Where(m => groupIds.Contains(m.UserGroupId))
            .Select(m => new { m.UserId, m.DataScope, m.ScopeValue }).ToListAsync(ct);
        if (employee is null && legalEntityId is null) return members.Select(m => m.UserId).Distinct().ToList();

        var memberUsers = (await users.GetManyAsync(members.Select(m => m.UserId).Distinct(), ct)).ToDictionary(u => u.UserId);
        var subject = employee is null ? null : await db.Query<Employee>().Include(e => e.Dimensions).AsNoTracking().FirstOrDefaultAsync(e => e.Id == employee.Id, ct);
        var result = new List<Guid>();
        foreach (var m in members)
        {
            var grant = await scopes.ResolveAsync(m.DataScope, m.ScopeValue, memberUsers.GetValueOrDefault(m.UserId)?.EmployeeId, ct);
            var covers = subject is not null
                ? grant.Filter() is { } filter && filter.Compile()(subject)
                : grant.CoversLegalEntity(legalEntityId!.Value);
            if (covers) result.Add(m.UserId);
        }
        return result.Distinct().ToList();
    }
}
