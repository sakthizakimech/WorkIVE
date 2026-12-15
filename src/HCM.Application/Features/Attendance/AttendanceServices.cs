using HCM.Application.Common.Abstractions;
using HCM.Application.Features.Leave;
using HCM.Domain.Attendance;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Leave;
using HCM.Domain.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Attendance;

public interface IAttendanceCalculator
{
    Task RecalculateAsync(AttendanceRecord record, CancellationToken ct);
    Task<Shift?> ResolveShiftAsync(Guid employeeId, DateOnly date, CancellationToken ct);
    Task<string> EmployeeTimeZoneAsync(Guid employeeId, CancellationToken ct);
}

public sealed class AttendanceCalculator(IReadStore db, IWorkCalendarService calendar, IClock clock) : IAttendanceCalculator
{
    public async Task<Shift?> ResolveShiftAsync(Guid employeeId, DateOnly date, CancellationToken ct)
    {
        var shiftId = await db.Query<ShiftAssignment>()
            .Where(a => a.EmployeeId == employeeId && a.EffectiveFrom <= date && (a.EffectiveTo == null || a.EffectiveTo >= date))
            .OrderByDescending(a => a.EffectiveFrom).Select(a => (Guid?)a.ShiftId).FirstOrDefaultAsync(ct);
        if (shiftId is not null) return await db.Query<Shift>().FirstOrDefaultAsync(s => s.Id == shiftId, ct);
        // Fallback: tenant default shift (code GENERAL) if defined.
        return await db.Query<Shift>().Where(s => s.IsActive).OrderBy(s => s.Code == "GENERAL" ? 0 : 1).ThenBy(s => s.CreatedAt).FirstOrDefaultAsync(ct);
    }

    public async Task<string> EmployeeTimeZoneAsync(Guid employeeId, CancellationToken ct)
    {
        var e = await db.Query<Employee>().Where(x => x.Id == employeeId).Select(x => new { x.BranchId, x.LegalEntityId }).FirstOrDefaultAsync(ct)
                ?? throw new NotFoundException("Employee", employeeId);
        var branchTz = e.BranchId is null ? null : await db.Query<Domain.Organization.Branch>().Where(b => b.Id == e.BranchId).Select(b => b.TimeZone).FirstOrDefaultAsync(ct);
        return branchTz ?? await db.Query<Domain.Organization.LegalEntity>().Where(l => l.Id == e.LegalEntityId).Select(l => l.TimeZone).FirstAsync(ct);
    }

    public async Task RecalculateAsync(AttendanceRecord record, CancellationToken ct)
    {
        var shift = record.ShiftId is null ? await ResolveShiftAsync(record.EmployeeId, record.WorkDate, ct) : await db.Query<Shift>().FirstOrDefaultAsync(s => s.Id == record.ShiftId, ct);
        if (shift is not null && record.ShiftId != shift.Id) record.AssignShift(shift.Id);
        var otRule = shift?.OvertimeRuleId is null ? null : await db.Query<OvertimeRule>().FirstOrDefaultAsync(r => r.Id == shift.OvertimeRuleId && r.IsActive, ct);
        var cal = await calendar.GetForEmployeeAsync(record.EmployeeId, record.WorkDate, record.WorkDate, ct);
        var isWeekend = shift is { WeeklyOffDays.Count: > 0 } ? shift.WeeklyOffDays.Contains(record.WorkDate.DayOfWeek) : cal.WeekendDays.Contains(record.WorkDate.DayOfWeek);
        var isHoliday = cal.Holidays.Contains(record.WorkDate);
        var leave = await db.Query<LeaveRequest>().Where(r => r.EmployeeId == record.EmployeeId && r.Status == WorkflowStatus.Approved && r.StartDate <= record.WorkDate && r.EndDate >= record.WorkDate)
            .Select(r => new { r.StartDate, r.EndDate, r.StartSession, r.EndSession }).FirstOrDefaultAsync(ct);
        decimal leaveDays = 0;
        if (leave is not null)
        {
            leaveDays = 1;
            if ((record.WorkDate == leave.StartDate && leave.StartSession != HalfDaySession.None) || (record.WorkDate == leave.EndDate && leave.EndSession != HalfDaySession.None)) leaveDays = 0.5m;
        }
        var tz = cal.TimeZone;
        var offset = clock.OffsetFor(record.FirstInUtc ?? record.WorkDate.ToDateTime(TimeOnly.FromTimeSpan(TimeSpan.FromHours(12)), DateTimeKind.Utc), tz);
        record.Recalculate(shift, otRule, offset, isWeekend, isHoliday, leaveDays);
    }
}
