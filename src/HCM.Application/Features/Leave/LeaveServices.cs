using HCM.Application.Common.Abstractions;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Leave;
using HCM.Domain.Organization;
using HCM.Domain.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Leave;

public sealed record WorkCalendar(IReadOnlyCollection<DayOfWeek> WeekendDays, IReadOnlySet<DateOnly> Holidays, string TimeZone);

/// <summary>Resolves weekends (country) and holidays (branch calendar → country default calendar) for an employee.</summary>
public interface IWorkCalendarService
{
    Task<WorkCalendar> GetForEmployeeAsync(Guid employeeId, DateOnly from, DateOnly to, CancellationToken ct);
    Task<WorkCalendar> GetAsync(string countryCode, Guid? branchId, DateOnly from, DateOnly to, CancellationToken ct);
}

public sealed class WorkCalendarService(IReadStore db) : IWorkCalendarService
{
    public async Task<WorkCalendar> GetForEmployeeAsync(Guid employeeId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var e = await db.Query<Employee>().Where(x => x.Id == employeeId).Select(x => new { x.CountryCode, x.BranchId }).FirstOrDefaultAsync(ct)
                ?? throw new NotFoundException("Employee", employeeId);
        return await GetAsync(e.CountryCode, e.BranchId, from, to, ct);
    }

    public async Task<WorkCalendar> GetAsync(string countryCode, Guid? branchId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var country = await db.Query<Country>().Where(c => c.Code == countryCode).Select(c => new { c.WeekendDays, c.DefaultTimeZone }).FirstOrDefaultAsync(ct);
        var branch = branchId is null ? null : await db.Query<Branch>().Where(b => b.Id == branchId).Select(b => new { b.HolidayCalendarId, b.TimeZone }).FirstOrDefaultAsync(ct);
        var calendarId = branch?.HolidayCalendarId ?? await db.Query<HolidayCalendar>()
            .Where(h => h.CountryCode == countryCode && h.IsDefaultForCountry).Select(h => (Guid?)h.Id).FirstOrDefaultAsync(ct);
        var holidays = calendarId is null ? [] : await db.Query<Holiday>()
            .Where(h => h.HolidayCalendarId == calendarId && h.Date >= from && h.Date <= to && !h.IsOptional).Select(h => h.Date).ToListAsync(ct);
        return new WorkCalendar(country?.WeekendDays ?? [DayOfWeek.Saturday, DayOfWeek.Sunday], holidays.ToHashSet(), branch?.TimeZone ?? country?.DefaultTimeZone ?? "UTC");
    }
}

public sealed record LeaveBalanceDto(Guid LeaveTypeId, string Code, string Name, string Color, bool IsPaid, LeaveUnit Unit, decimal Opening, decimal Accrued, decimal Taken,
    decimal Adjusted, decimal Pending, decimal Available, decimal Entitlement, bool IsBalanceTracked, bool EncashOnExit = false);

public interface ILeaveBalanceService
{
    Task<IReadOnlyList<LeaveBalanceDto>> GetBalancesAsync(Guid employeeId, int year, string culture, CancellationToken ct);
    Task<decimal> GetAvailableAsync(Guid employeeId, Guid leaveTypeId, int year, Guid? excludeRequestId, CancellationToken ct);
    Task<LeavePolicy?> ResolvePolicyAsync(Employee employee, Guid leaveTypeId, DateOnly asOf, CancellationToken ct);
}

public sealed class LeaveBalanceService(IReadStore db) : ILeaveBalanceService
{
    public async Task<IReadOnlyList<LeaveBalanceDto>> GetBalancesAsync(Guid employeeId, int year, string culture, CancellationToken ct)
    {
        var employee = await db.Query<Employee>().FirstOrDefaultAsync(e => e.Id == employeeId, ct) ?? throw new NotFoundException("Employee", employeeId);
        var types = (await db.Query<LeaveType>().Where(t => t.IsActive).OrderBy(t => t.SortOrder).ToListAsync(ct))
            .Where(t => t.AppliesTo(employee.CountryCode, employee.LegalEntityId) && (t.GenderRestriction is null || t.GenderRestriction == employee.Gender)).ToList();
        var ledger = await db.Query<LeaveLedgerEntry>().Where(l => l.EmployeeId == employeeId && l.Year == year)
            .GroupBy(l => new { l.LeaveTypeId, l.EntryType }).Select(g => new { g.Key.LeaveTypeId, g.Key.EntryType, Amount = g.Sum(x => x.Amount) }).ToListAsync(ct);
        var pending = await db.Query<LeaveRequest>().Where(r => r.EmployeeId == employeeId && r.StartDate.Year == year &&
                (r.Status == WorkflowStatus.Submitted || r.Status == WorkflowStatus.InProgress))
            .GroupBy(r => r.LeaveTypeId).Select(g => new { LeaveTypeId = g.Key, Days = g.Sum(x => x.Days) }).ToListAsync(ct);
        var asOf = new DateOnly(year, 12, 31);
        var result = new List<LeaveBalanceDto>();
        foreach (var t in types)
        {
            decimal Sum(params LeaveLedgerEntryType[] kinds) => ledger.Where(l => l.LeaveTypeId == t.Id && kinds.Contains(l.EntryType)).Sum(l => l.Amount);
            var opening = Sum(LeaveLedgerEntryType.Opening, LeaveLedgerEntryType.CarryForward);
            var accrued = Sum(LeaveLedgerEntryType.Accrual);
            var taken = -Sum(LeaveLedgerEntryType.Taken, LeaveLedgerEntryType.Reversal);
            var adjusted = Sum(LeaveLedgerEntryType.Adjustment, LeaveLedgerEntryType.Expiry, LeaveLedgerEntryType.Encashment);
            var pend = pending.FirstOrDefault(p => p.LeaveTypeId == t.Id)?.Days ?? 0;
            var policy = await ResolvePolicyAsync(employee, t.Id, asOf, ct);
            var entitlement = policy?.EntitlementFor(employee.YearsOfService(asOf)) ?? 0;
            result.Add(new LeaveBalanceDto(t.Id, t.Code, t.Name.Resolve(culture), t.Color, t.IsPaid, t.Unit, opening, accrued, taken, adjusted, pend,
                opening + accrued - taken + adjusted - pend, entitlement, t.IsBalanceTracked, policy?.EncashOnExit ?? false));
        }
        return result;
    }

    public async Task<decimal> GetAvailableAsync(Guid employeeId, Guid leaveTypeId, int year, Guid? excludeRequestId, CancellationToken ct)
    {
        var ledger = await db.Query<LeaveLedgerEntry>().Where(l => l.EmployeeId == employeeId && l.LeaveTypeId == leaveTypeId && l.Year == year).SumAsync(l => l.Amount, ct);
        var pending = await db.Query<LeaveRequest>().Where(r => r.EmployeeId == employeeId && r.LeaveTypeId == leaveTypeId && r.StartDate.Year == year && r.Id != excludeRequestId &&
            (r.Status == WorkflowStatus.Submitted || r.Status == WorkflowStatus.InProgress)).SumAsync(r => r.Days, ct);
        return ledger - pending;
    }

    public async Task<LeavePolicy?> ResolvePolicyAsync(Employee employee, Guid leaveTypeId, DateOnly asOf, CancellationToken ct)
    {
        var policies = await db.Query<LeavePolicy>().Where(p => p.LeaveTypeId == leaveTypeId && p.EffectiveFrom <= asOf && (p.EffectiveTo == null || p.EffectiveTo >= asOf)).ToListAsync(ct);
        return policies.Where(p => p.Matches(employee.LegalEntityId, employee.GradeId, employee.EmploymentType)).OrderByDescending(p => p.Specificity).FirstOrDefault();
    }
}
