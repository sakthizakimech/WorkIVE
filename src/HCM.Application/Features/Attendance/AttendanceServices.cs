using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Settings;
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
    /// <summary>The shift worked on a date by the published roster, the standing assignment or the default shift; null on a rostered day off.</summary>
    Task<Shift?> ResolveShiftAsync(Guid employeeId, DateOnly date, CancellationToken ct);
    /// <summary>The previous work date when a check-out at this local time closes last night's shift; otherwise null.</summary>
    Task<DateOnly?> NightWorkDateAsync(Guid employeeId, DateTime local, CancellationToken ct);
    Task<string> EmployeeTimeZoneAsync(Guid employeeId, CancellationToken ct);
    /// <summary>Typed-in local times as UTC; the check-out of a night shift falls on the next day.</summary>
    Task<(DateTime? InUtc, DateTime? OutUtc)> TypedTimesAsync(Guid employeeId, DateOnly workDate, TimeOnly? checkIn, TimeOnly? checkOut, CancellationToken ct);
}

public sealed class AttendanceCalculator(IReadStore db, IWorkCalendarService calendar, IClock clock, ISettingsProvider<AttendanceSettings> settings) : IAttendanceCalculator
{
    /// <summary>How long after the end of a night shift a check-out still belongs to it (overtime).</summary>
    private const int NightCheckOutHours = 4;

    public async Task<Shift?> ResolveShiftAsync(Guid employeeId, DateOnly date, CancellationToken ct)
    {
        if (await RosteredAsync(employeeId, date, ct) is { } day) return day.Type == RosterDayType.Off ? null : await ShiftAsync(day.ShiftId, ct);
        return await StandingShiftAsync(employeeId, date, ct) ?? await DefaultShiftAsync(ct);
    }

    public async Task<DateOnly?> NightWorkDateAsync(Guid employeeId, DateTime local, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(local);
        var last = await ResolveShiftAsync(employeeId, today.AddDays(-1), ct);
        if (last is { CrossesMidnight: true } && local <= last.ScheduleFor(today.AddDays(-1)).End.AddHours(NightCheckOutHours)) return today.AddDays(-1);
        // Regular night staff leaving late: anything before tonight's start still belongs to last night.
        return last is { CrossesMidnight: true } && await ResolveShiftAsync(employeeId, today, ct) is { CrossesMidnight: true } tonight && TimeOnly.FromDateTime(local) < tonight.StartTime
            ? today.AddDays(-1) : null;
    }

    public async Task<(DateTime? InUtc, DateTime? OutUtc)> TypedTimesAsync(Guid employeeId, DateOnly workDate, TimeOnly? checkIn, TimeOnly? checkOut, CancellationToken ct)
    {
        var tz = await EmployeeTimeZoneAsync(employeeId, ct);
        DateTime? outUtc = null;
        if (checkOut is { } o)
        {
            var nextDay = checkIn is { } i ? o <= i : await ResolveShiftAsync(employeeId, workDate, ct) is { CrossesMidnight: true } s && o < s.StartTime;
            outUtc = clock.ToUtc(workDate.AddDays(nextDay ? 1 : 0).ToDateTime(o), tz);
        }
        return (checkIn is null ? null : clock.ToUtc(workDate.ToDateTime(checkIn.Value), tz), outUtc);
    }

    private async Task<RosterPlan?> RosteredAsync(Guid employeeId, DateOnly date, CancellationToken ct) =>
        (await db.Query<RosterDay>().FirstOrDefaultAsync(d => d.EmployeeId == employeeId && d.Date == date, ct))?.Published;

    private async Task<Shift?> StandingShiftAsync(Guid employeeId, DateOnly date, CancellationToken ct) =>
        await ShiftAsync(await db.Query<ShiftAssignment>()
            .Where(a => a.EmployeeId == employeeId && a.EffectiveFrom <= date && (a.EffectiveTo == null || a.EffectiveTo >= date))
            .OrderByDescending(a => a.EffectiveFrom).Select(a => (Guid?)a.ShiftId).FirstOrDefaultAsync(ct), ct);

    private async Task<Shift?> ShiftAsync(Guid? id, CancellationToken ct) => id is null ? null : await db.Query<Shift>().FirstOrDefaultAsync(s => s.Id == id, ct);

    /// <summary>Tenant default shift (code GENERAL) if defined.</summary>
    private Task<Shift?> DefaultShiftAsync(CancellationToken ct) =>
        db.Query<Shift>().Where(s => s.IsActive).OrderBy(s => s.Code == "GENERAL" ? 0 : 1).ThenBy(s => s.CreatedAt).FirstOrDefaultAsync(ct);

    /// <summary>The shift's own overtime rule, else the company's, else the one for every company (as payroll picks it).</summary>
    private async Task<OvertimeRule?> OvertimeRuleAsync(Shift? shift, Guid legalEntityId, CancellationToken ct)
    {
        if (shift is null) return null;
        if (shift.OvertimeRuleId is { } id) return await db.Query<OvertimeRule>().FirstOrDefaultAsync(r => r.Id == id && r.IsActive, ct);
        return await db.Query<OvertimeRule>().Where(r => r.IsActive && (r.LegalEntityId == legalEntityId || r.LegalEntityId == null))
            .OrderBy(r => r.LegalEntityId == null ? 1 : 0).ThenBy(r => r.CreatedAt).FirstOrDefaultAsync(ct);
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
        // The roster is asked every time, so a change made after the day started is picked up. Without a roster or standing assignment
        // the shift first recorded is kept: a new default shift must not rewrite old days.
        var rostered = await RosteredAsync(record.EmployeeId, record.WorkDate, ct);
        var shift = (rostered?.ShiftId is { } id ? await ShiftAsync(id, ct) : null) ?? await StandingShiftAsync(record.EmployeeId, record.WorkDate, ct)
                    ?? await ShiftAsync(record.ShiftId, ct) ?? await DefaultShiftAsync(ct);
        if (shift is not null && record.ShiftId != shift.Id && !record.IsLocked) record.AssignShift(shift.Id);
        var employee = await db.Query<Employee>().Where(e => e.Id == record.EmployeeId).Select(e => new { e.CountryCode, e.LegalEntityId, e.BranchId, e.DepartmentId }).FirstAsync(ct);
        var otRule = await OvertimeRuleAsync(shift, employee.LegalEntityId, ct);
        var cal = await calendar.GetForEmployeeAsync(record.EmployeeId, record.WorkDate, record.WorkDate, ct);
        // On call there is no duty to attend; whatever is worked counts like work on a day off.
        var isWeekend = rostered is not null ? rostered.Type != RosterDayType.Work
            : shift is { WeeklyOffDays.Count: > 0 } ? shift.WeeklyOffDays.Contains(record.WorkDate.DayOfWeek) : cal.WeekendDays.Contains(record.WorkDate.DayOfWeek);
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
        TimeOnly? nightStart = null, nightEnd = null;
        if (otRule is not null && record.Punches.Count > 1)
        {
            var cfg = await settings.GetAsync(new SettingContext(employee.CountryCode, employee.LegalEntityId, employee.BranchId, employee.DepartmentId, record.EmployeeId), ct);
            if (TimeOnly.TryParse(cfg.NightStart, System.Globalization.CultureInfo.InvariantCulture, out var ns) && TimeOnly.TryParse(cfg.NightEnd, System.Globalization.CultureInfo.InvariantCulture, out var ne))
                (nightStart, nightEnd) = (ns, ne);
        }
        record.Recalculate(shift, otRule, offset, isWeekend, isHoliday, leaveDays, nightStart, nightEnd);
    }
}
