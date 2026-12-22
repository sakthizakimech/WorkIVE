using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Organization;
using HCM.Domain.Payroll;
using HCM.Domain.Security;
using HCM.Domain.Tenancy;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Employees;

// ======================= Second-company assignments =======================
public sealed record SecondaryAssignmentDto(Guid Id, Guid EmployeeId, string EmployeeNumber, string EmployeeName, Guid HomeLegalEntityId, string HomeLegalEntityName,
    Guid LegalEntityId, string LegalEntityName, Guid? DepartmentId, string? DepartmentName, Guid? PositionId, Guid? ManagerId, string? ManagerName, string JobTitle,
    AssignmentKind Kind, DateOnly StartDate, DateOnly? EndDate, decimal Fte, decimal RechargePercent, bool PaidByHost, string? Notes, bool IsActive);

/// <summary>Assignments of one employee, or of everyone assigned to (or from) a company; <paramref name="ActiveOn"/> keeps those running that day.</summary>
[RequirePermission(Permissions.Employees.View)]
public sealed record ListSecondaryAssignmentsQuery(Guid? EmployeeId = null, Guid? LegalEntityId = null, DateOnly? ActiveOn = null)
    : IQuery<IReadOnlyList<SecondaryAssignmentDto>>;

internal sealed class ListSecondaryAssignmentsHandler(IReadStore db, IAccessService access, IClock clock)
    : IRequestHandler<ListSecondaryAssignmentsQuery, IReadOnlyList<SecondaryAssignmentDto>>
{
    public async Task<IReadOnlyList<SecondaryAssignmentDto>> Handle(ListSecondaryAssignmentsQuery q, CancellationToken ct)
    {
        IQueryable<Employee> people;
        if (q.EmployeeId is { } id)
        {
            await access.EnsureCanAccessEmployeeAsync(id, Permissions.Employees.View, ct);
            people = db.Query<Employee>().Where(e => e.Id == id);
        }
        else people = db.Query<Employee>().Where(await access.EmployeeFilterAsync(Permissions.Employees.View, ct));
        var rows = await people.SelectMany(e => e.SecondaryAssignments, (e, a) => new { e, a })
            .Where(x => q.LegalEntityId == null || x.a.LegalEntityId == q.LegalEntityId || x.e.LegalEntityId == q.LegalEntityId)
            .Where(x => q.ActiveOn == null || (x.a.StartDate <= q.ActiveOn && (x.a.EndDate == null || x.a.EndDate >= q.ActiveOn)))
            .Select(x => new { x.e.EmployeeNumber, x.e.DisplayName, Home = x.e.LegalEntityId, x.a })
            .ToListAsync(ct);
        return await ToDtosAsync(db, rows.Select(r => (r.a, r.EmployeeNumber, r.DisplayName, r.Home)).ToList(), DateOnly.FromDateTime(clock.UtcNow), ct);
    }

    internal static async Task<IReadOnlyList<SecondaryAssignmentDto>> ToDtosAsync(IReadStore db,
        IReadOnlyList<(SecondaryAssignment A, string Number, string Name, Guid Home)> rows, DateOnly today, CancellationToken ct)
    {
        var companies = await db.Query<LegalEntity>().ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        var deptIds = rows.Where(r => r.A.DepartmentId != null).Select(r => r.A.DepartmentId!.Value).Distinct().ToList();
        var departments = await db.Query<Department>().Where(d => deptIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var mgrIds = rows.Where(r => r.A.ManagerId != null).Select(r => r.A.ManagerId!.Value).Distinct().ToList();
        var managers = await db.Query<Employee>().Where(e => mgrIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.DisplayName, ct);
        return rows.OrderBy(r => r.Name).ThenByDescending(r => r.A.StartDate).Select(r => new SecondaryAssignmentDto(r.A.Id, r.A.EmployeeId, r.Number, r.Name,
            r.Home, companies.GetValueOrDefault(r.Home) ?? "", r.A.LegalEntityId, companies.GetValueOrDefault(r.A.LegalEntityId) ?? "",
            r.A.DepartmentId, r.A.DepartmentId is { } d ? departments.GetValueOrDefault(d) : null, r.A.PositionId,
            r.A.ManagerId, r.A.ManagerId is { } m ? managers.GetValueOrDefault(m) : null, r.A.JobTitle, r.A.Kind, r.A.StartDate, r.A.EndDate, r.A.Fte,
            r.A.RechargePercent, r.A.PaidByHost, r.A.Notes, r.A.IsActiveOn(today))).ToList();
    }
}

/// <summary>
/// Gives a current employee a role in another company of the group while the home job continues: a concurrent part-time role or a
/// secondment. The host manager and host-scoped users see the employee from the start date; payroll splits salary by FTE when the host pays.
/// </summary>
[RequirePermission(Permissions.Employees.Transfer)]
public sealed record AddSecondaryAssignmentCommand(Guid EmployeeId, Guid LegalEntityId, Guid? DepartmentId, Guid? PositionId, Guid? ManagerId, string JobTitle,
    AssignmentKind Kind, DateOnly StartDate, DateOnly? EndDate, decimal Fte, decimal RechargePercent, bool PaidByHost, string? Notes)
    : ICommand<Guid>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}

[RequirePermission(Permissions.Employees.Transfer)]
public sealed record UpdateSecondaryAssignmentCommand(Guid EmployeeId, Guid AssignmentId, Guid? DepartmentId, Guid? PositionId, Guid? ManagerId, string JobTitle,
    DateOnly StartDate, DateOnly? EndDate, decimal Fte, decimal RechargePercent, bool PaidByHost, string? Notes) : ICommand;

[RequirePermission(Permissions.Employees.Transfer)]
public sealed record EndSecondaryAssignmentCommand(Guid EmployeeId, Guid AssignmentId, DateOnly EndDate) : ICommand;

[RequirePermission(Permissions.Employees.Transfer)]
public sealed record DeleteSecondaryAssignmentCommand(Guid EmployeeId, Guid AssignmentId) : ICommand;

public sealed class AddSecondaryAssignmentValidator : AbstractValidator<AddSecondaryAssignmentCommand>
{
    public AddSecondaryAssignmentValidator()
    {
        RuleFor(x => x.JobTitle).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Notes).MaximumLength(500);
        RuleFor(x => x.Fte).GreaterThan(0).LessThanOrEqualTo(1);
        RuleFor(x => x.RechargePercent).InclusiveBetween(0, 100);
        RuleFor(x => x.EndDate).GreaterThanOrEqualTo(x => x.StartDate).When(x => x.EndDate is not null);
    }
}

public sealed class UpdateSecondaryAssignmentValidator : AbstractValidator<UpdateSecondaryAssignmentCommand>
{
    public UpdateSecondaryAssignmentValidator()
    {
        RuleFor(x => x.JobTitle).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Notes).MaximumLength(500);
        RuleFor(x => x.Fte).GreaterThan(0).LessThanOrEqualTo(1);
        RuleFor(x => x.RechargePercent).InclusiveBetween(0, 100);
        RuleFor(x => x.EndDate).GreaterThanOrEqualTo(x => x.StartDate).When(x => x.EndDate is not null);
    }
}

internal static class AssignmentChecks
{
    /// <summary>Department, position and manager must belong to the host company (the manager may be assigned there too).</summary>
    public static async Task EnsureHostAsync(IReadStore db, Guid hostId, Guid? departmentId, Guid? positionId, Guid? managerId, CancellationToken ct)
    {
        if (!await db.Query<LegalEntity>().AnyAsync(l => l.Id == hostId, ct)) throw new NotFoundException("LegalEntity", hostId);
        if (departmentId is { } d && !await db.Query<Department>().AnyAsync(x => x.Id == d && x.LegalEntityId == hostId, ct))
            throw new DomainException("The department does not belong to the host company.", "invalid_department");
        if (positionId is { } p && !await (from pos in db.Query<Position>() join dep in db.Query<Department>() on pos.DepartmentId equals dep.Id
                                           where pos.Id == p && dep.LegalEntityId == hostId select pos.Id).AnyAsync(ct))
            throw new DomainException("The position does not belong to the host company.", "invalid_position");
        if (managerId is { } m && !await db.Query<Employee>().AnyAsync(e => e.Id == m && e.Status != EmploymentStatus.Terminated, ct))
            throw new DomainException("The manager is not a current employee.", "invalid_manager");
    }
}

internal sealed class AddSecondaryAssignmentHandler(IRepository<Employee> employees, IReadStore db, IAccessService access, ITenantContext tenant)
    : IRequestHandler<AddSecondaryAssignmentCommand, Guid>
{
    public async Task<Guid> Handle(AddSecondaryAssignmentCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Transfer, ct);
        var e = await employees.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        await AssignmentChecks.EnsureHostAsync(db, c.LegalEntityId, c.DepartmentId, c.PositionId, c.ManagerId, ct);
        var a = e.AddSecondaryAssignment(c.LegalEntityId, c.DepartmentId, c.PositionId, c.ManagerId, c.JobTitle, c.Kind, c.StartDate, c.EndDate, c.Fte,
            c.RechargePercent, c.PaidByHost, c.Notes);
        await access.InvalidateAsync(tenant.RequireTenantId(), null, ct);
        return a.Id;
    }
}

internal sealed class UpdateSecondaryAssignmentHandler(IRepository<Employee> employees, IReadStore db, IAccessService access, ITenantContext tenant)
    : IRequestHandler<UpdateSecondaryAssignmentCommand>
{
    public async Task Handle(UpdateSecondaryAssignmentCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Transfer, ct);
        var e = await employees.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        var a = e.SecondaryAssignments.SingleOrDefault(x => x.Id == c.AssignmentId) ?? throw new NotFoundException("SecondaryAssignment", c.AssignmentId);
        await access.EnsureLegalEntityAsync(a.LegalEntityId, [Permissions.Employees.Transfer], ct);
        await AssignmentChecks.EnsureHostAsync(db, a.LegalEntityId, c.DepartmentId, c.PositionId, c.ManagerId, ct);
        e.UpdateSecondaryAssignment(c.AssignmentId, c.DepartmentId, c.PositionId, c.ManagerId, c.JobTitle, c.StartDate, c.EndDate, c.Fte, c.RechargePercent, c.PaidByHost, c.Notes);
        await access.InvalidateAsync(tenant.RequireTenantId(), null, ct);
    }
}

internal sealed class EndSecondaryAssignmentHandler(IRepository<Employee> employees, IAccessService access, ITenantContext tenant)
    : IRequestHandler<EndSecondaryAssignmentCommand>
{
    public async Task Handle(EndSecondaryAssignmentCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Transfer, ct);
        var e = await employees.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        e.EndSecondaryAssignment(c.AssignmentId, c.EndDate);
        await access.InvalidateAsync(tenant.RequireTenantId(), null, ct);
    }
}

internal sealed class DeleteSecondaryAssignmentHandler(IRepository<Employee> employees, IReadStore db, IAccessService access, ITenantContext tenant)
    : IRequestHandler<DeleteSecondaryAssignmentCommand>
{
    public async Task Handle(DeleteSecondaryAssignmentCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Transfer, ct);
        var e = await employees.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        var a = e.SecondaryAssignments.SingleOrDefault(x => x.Id == c.AssignmentId) ?? throw new NotFoundException("SecondaryAssignment", c.AssignmentId);
        // Once a payroll has paid or charged the assignment it is part of history: end it instead.
        if (await (from p in db.Query<Payslip>() join r in db.Query<PayrollRun>() on p.PayrollRunId equals r.Id
                   where p.EmployeeId == e.Id && r.RunStatus != PayrollRunStatus.Cancelled && r.PeriodEnd >= a.StartDate select p.Id).AnyAsync(ct))
            throw new DomainException("A payroll has already covered this assignment; end it instead of deleting it.", "assignment_in_payroll");
        e.RemoveSecondaryAssignment(c.AssignmentId);
        await access.InvalidateAsync(tenant.RequireTenantId(), null, ct);
    }
}

// ======================= Recharge =======================
public sealed record RechargeLineDto(Guid AssignmentId, Guid EmployeeId, string EmployeeNumber, string EmployeeName, Guid HomeLegalEntityId, string HomeLegalEntityName,
    Guid HostLegalEntityId, string HostLegalEntityName, AssignmentKind Kind, decimal Fte, decimal RechargePercent, int DaysInPeriod, int AssignedDays,
    string Currency, decimal HomeCost, decimal Recharge, string? Note);

/// <summary>
/// What each home company charges host companies for a month: the home payslip's gross plus employer contributions × recharge percent ×
/// the share of the month the assignment ran. Host-paid assignments are excluded (the host already paid its share directly).
/// <paramref name="LegalEntityId"/> limits the report to assignments from or to that company.
/// </summary>
[RequirePermission(Permissions.Payroll.View), RequireModule(Modules.Payroll)]
public sealed record GetRechargeReportQuery(int Year, int Month, Guid? LegalEntityId = null) : IQuery<IReadOnlyList<RechargeLineDto>>;

[RequirePermission(Permissions.Payroll.Export), RequireModule(Modules.Payroll)]
public sealed record ExportRechargeReportQuery(int Year, int Month, Guid? LegalEntityId = null) : IQuery<FileDto>;

internal sealed class GetRechargeReportHandler(IReadStore db, IAccessService access) : IRequestHandler<GetRechargeReportQuery, IReadOnlyList<RechargeLineDto>>
{
    public Task<IReadOnlyList<RechargeLineDto>> Handle(GetRechargeReportQuery q, CancellationToken ct) => BuildAsync(db, access, q.Year, q.Month, q.LegalEntityId, ct);

    internal static async Task<IReadOnlyList<RechargeLineDto>> BuildAsync(IReadStore db, IAccessService access, int year, int month, Guid? legalEntityId, CancellationToken ct)
    {
        if (month is < 1 or > 12) throw new DomainException("Month must be between 1 and 12.", "invalid_month");
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var rows = await db.Query<Employee>().SelectMany(e => e.SecondaryAssignments, (e, a) => new { e.EmployeeNumber, e.DisplayName, a })
            .Where(x => !x.a.PaidByHost && x.a.RechargePercent > 0 && x.a.StartDate <= to && (x.a.EndDate == null || x.a.EndDate >= from))
            .ToListAsync(ct);
        var ids = rows.Select(r => r.a.EmployeeId).Distinct().ToList();
        // The company paying the employee that month, from their regular home payslips (not cancelled).
        var slips = await (from p in db.Query<Payslip>() join r in db.Query<PayrollRun>() on p.PayrollRunId equals r.Id
                           where ids.Contains(p.EmployeeId) && r.Year == year && r.Month == month && r.RunStatus != PayrollRunStatus.Cancelled
                               && r.RunType != PayrollRunType.FinalSettlement && r.RunType != PayrollRunType.Bonus
                           select new { p.EmployeeId, r.LegalEntityId, p.Currency, p.GrossEarnings, p.EmployerContributions }).ToListAsync(ct);
        var companies = await db.Query<LegalEntity>().ToDictionaryAsync(l => l.Id, l => (l.Name, l.BaseCurrency), ct);
        // Either side of the recharge must be a company the user runs payroll for.
        var scope = await access.LegalEntityScopeAsync([Permissions.Payroll.View], ct);
        var result = new List<RechargeLineDto>();
        var days = to.DayNumber - from.DayNumber + 1;
        foreach (var x in rows)
        {
            // Home = the company whose payslips are not the host's.
            var home = slips.Where(s => s.EmployeeId == x.a.EmployeeId && s.LegalEntityId != x.a.LegalEntityId).ToList();
            var homeId = home.Select(s => s.LegalEntityId).FirstOrDefault();
            if (homeId == Guid.Empty)
                homeId = await db.Query<Employee>().Where(e => e.Id == x.a.EmployeeId).Select(e => e.LegalEntityId).FirstAsync(ct);
            if (legalEntityId is { } le && le != homeId && le != x.a.LegalEntityId) continue;
            if (scope is not null && !scope.Contains(homeId) && !scope.Contains(x.a.LegalEntityId)) continue;
            var start = x.a.StartDate > from ? x.a.StartDate : from;
            var end = x.a.EndDate is { } e2 && e2 < to ? e2 : to;
            var assigned = end.DayNumber - start.DayNumber + 1;
            var cost = home.Sum(s => s.GrossEarnings + s.EmployerContributions);
            var currency = home.Select(s => s.Currency).FirstOrDefault() ?? companies.GetValueOrDefault(homeId).BaseCurrency ?? "";
            var recharge = Math.Round(cost * x.a.RechargePercent / 100m * assigned / days, 2);
            result.Add(new RechargeLineDto(x.a.Id, x.a.EmployeeId, x.EmployeeNumber, x.DisplayName, homeId, companies.GetValueOrDefault(homeId).Name ?? "",
                x.a.LegalEntityId, companies.GetValueOrDefault(x.a.LegalEntityId).Name ?? "", x.a.Kind, x.a.Fte, x.a.RechargePercent, days, assigned, currency, cost, recharge,
                home.Count == 0 ? "No home payslip for the month yet." : null));
        }
        return result.OrderBy(r => r.HomeLegalEntityName).ThenBy(r => r.HostLegalEntityName).ThenBy(r => r.EmployeeNumber).ToList();
    }
}

internal sealed class ExportRechargeReportHandler(IReadStore db, IAccessService access, ISpreadsheetService sheets) : IRequestHandler<ExportRechargeReportQuery, FileDto>
{
    public async Task<FileDto> Handle(ExportRechargeReportQuery q, CancellationToken ct)
    {
        var rows = await GetRechargeReportHandler.BuildAsync(db, access, q.Year, q.Month, q.LegalEntityId, ct);
        var csv = sheets.ExportCsv(["Employee number", "Employee", "Home company", "Host company", "Kind", "FTE", "Recharge %", "Assigned days", "Days in month", "Currency", "Home cost", "Recharge", "Note"],
            rows.Select(r => (IReadOnlyList<object?>)[r.EmployeeNumber, r.EmployeeName, r.HomeLegalEntityName, r.HostLegalEntityName, r.Kind.ToString(), r.Fte, r.RechargePercent,
                r.AssignedDays, r.DaysInPeriod, r.Currency, r.HomeCost, r.Recharge, r.Note]));
        return new FileDto(csv, "text/csv", $"recharges-{q.Year}-{q.Month:00}.csv");
    }
}

// ======================= FTE by company =======================
public sealed record CompanyFteDto(Guid LegalEntityId, string LegalEntityName, int Headcount, decimal HomeFte, int AssignedIn, decimal AssignedInFte, decimal TotalFte);

/// <summary>
/// Headcount and FTE per company on a date: people employed there (less the time they give to other companies) plus the time of people
/// assigned in from other companies. Each person counts once in headcount, in their home company, so group totals add up.
/// </summary>
[RequirePermission(Permissions.Employees.View)]
public sealed record GetFteByCompanyQuery(DateOnly? AsOf = null) : IQuery<IReadOnlyList<CompanyFteDto>>;

internal sealed class GetFteByCompanyHandler(IReadStore db, IAccessService access, IClock clock) : IRequestHandler<GetFteByCompanyQuery, IReadOnlyList<CompanyFteDto>>
{
    public async Task<IReadOnlyList<CompanyFteDto>> Handle(GetFteByCompanyQuery q, CancellationToken ct)
    {
        var day = q.AsOf ?? DateOnly.FromDateTime(clock.UtcNow);
        var people = await db.Query<Employee>().Where(await access.EmployeeAccessFilterAsync(Permissions.Employees.View, ct))
            .Where(e => e.Status != EmploymentStatus.Terminated && e.HireDate <= day)
            .Select(e => new
            {
                e.LegalEntityId,
                Assigned = e.SecondaryAssignments.Where(a => a.StartDate <= day && (a.EndDate == null || a.EndDate >= day)).Select(a => new { a.LegalEntityId, a.Fte }).ToList()
            }).ToListAsync(ct);
        var names = await db.Query<LegalEntity>().ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        var stats = new Dictionary<Guid, (int Head, decimal HomeFte, int In, decimal InFte)>();
        foreach (var p in people)
        {
            var s = stats.GetValueOrDefault(p.LegalEntityId);
            stats[p.LegalEntityId] = (s.Head + 1, s.HomeFte + Math.Max(0, 1 - p.Assigned.Sum(a => a.Fte)), s.In, s.InFte);
            foreach (var a in p.Assigned)
            {
                var h = stats.GetValueOrDefault(a.LegalEntityId);
                stats[a.LegalEntityId] = (h.Head, h.HomeFte, h.In + 1, h.InFte + a.Fte);
            }
        }
        return stats.Select(kv => new CompanyFteDto(kv.Key, names.GetValueOrDefault(kv.Key) ?? "", kv.Value.Head, Math.Round(kv.Value.HomeFte, 2), kv.Value.In,
                Math.Round(kv.Value.InFte, 2), Math.Round(kv.Value.HomeFte + kv.Value.InFte, 2)))
            .OrderBy(r => r.LegalEntityName).ToList();
    }
}
