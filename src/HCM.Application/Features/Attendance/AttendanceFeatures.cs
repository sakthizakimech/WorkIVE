using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Application.Features.Workflow;
using HCM.Domain.Attendance;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Organization;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Attendance;

public sealed record PunchDto(Guid Id, DateTime TimestampUtc, PunchType Type, PunchSource Source, double? Latitude, double? Longitude, bool? WithinGeofence, Guid? SelfieFileId);
public sealed record AttendanceDayDto(Guid? Id, Guid EmployeeId, string? EmployeeName, DateOnly WorkDate, string? ShiftName, DateTime? FirstInUtc, DateTime? LastOutUtc, int WorkedMinutes,
    int LateMinutes, int EarlyOutMinutes, int OvertimeMinutes, int ApprovedOvertimeMinutes, AttendanceStatus Status, bool IsRegularized, bool IsLocked, bool HasGeofenceViolation, IReadOnlyList<PunchDto> Punches);
public sealed record TodayStatusDto(DateOnly WorkDate, string TimeZone, bool IsCheckedIn, DateTime? FirstInUtc, DateTime? LastOutUtc, int WorkedMinutes, string? ShiftName,
    TimeOnly? ShiftStart, TimeOnly? ShiftEnd, Geofence? Geofence, bool RequireSelfie, bool EnforceGeofence, bool MobileEnabled, bool WebEnabled, IReadOnlyList<PunchDto> Punches);
public sealed record ShiftDto(Guid Id, string Code, string Name, TimeOnly StartTime, TimeOnly EndTime, int BreakMinutes, int GraceInMinutes, int GraceOutMinutes, bool IsFlexible,
    TimeOnly? CoreStart, TimeOnly? CoreEnd, int RequiredMinutes, int HalfDayThresholdMinutes, int AbsentThresholdMinutes, List<DayOfWeek> WeeklyOffDays, string Color, Guid? OvertimeRuleId, bool IsActive, decimal AllowancePerDay = 0);
public sealed record RosterEntryDto(Guid Id, Guid EmployeeId, string EmployeeName, Guid ShiftId, string ShiftName, string Color, DateOnly EffectiveFrom, DateOnly? EffectiveTo);
public sealed record OvertimeRuleDto(Guid Id, string Name, Guid? LegalEntityId, int MinimumMinutes, int RoundingMinutes, decimal WorkdayMultiplier, decimal WeekendMultiplier,
    decimal HolidayMultiplier, decimal NightMultiplier, int MaxDailyMinutes, int MaxMonthlyMinutes, bool RequiresApproval, string? Expression, bool IsActive);
public sealed record AttendanceSummaryDto(int Present, int Late, int Absent, int HalfDay, int OnLeave, int Holidays, int WeeklyOff, int TotalWorkedMinutes, int TotalOvertimeMinutes, int TotalLateMinutes);
public sealed record TimesheetDto(Guid Id, DateOnly WeekStart, bool IsSubmitted, bool IsApproved, decimal TotalHours, IReadOnlyList<TimesheetEntryDto> Entries);
public sealed record TimesheetEntryDto(DateOnly Date, string Project, string? Task, decimal Hours, string? Notes);

// ======================= Punch =======================
[RequirePermission(Permissions.Attendance.Punch), RequireModule(Modules.Attendance)]
public sealed record PunchCommand(PunchType Type, PunchSource Source, double? Latitude, double? Longitude, Guid? SelfieFileId, string? DeviceId, string? ClientId,
    DateTime? ClientTimestampUtc, string? Notes) : ICommand<AttendanceDayDto>;

public sealed class PunchValidator : AbstractValidator<PunchCommand>
{
    public PunchValidator()
    {
        RuleFor(x => x.Source).Must(s => s is PunchSource.Mobile or PunchSource.Web or PunchSource.Kiosk).WithMessage("Invalid punch source.");
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90).When(x => x.Latitude is not null);
        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180).When(x => x.Longitude is not null);
        RuleFor(x => x.ClientId).MaximumLength(64);
    }
}

internal sealed class PunchHandler(IRepository<AttendanceRecord> records, IReadStore db, ICurrentUser user, ITenantContext tenant, IClock clock,
    IAttendanceCalculator calculator, ISettingsProvider<AttendanceSettings> settings, IRealtimeNotifier realtime) : IRequestHandler<PunchCommand, AttendanceDayDto>
{
    public async Task<AttendanceDayDto> Handle(PunchCommand c, CancellationToken ct)
    {
        var employeeId = user.RequireEmployeeId();
        var employee = await db.Query<Employee>().Where(e => e.Id == employeeId).Select(e => new { e.CountryCode, e.LegalEntityId, e.BranchId, e.DepartmentId, e.Status, e.DisplayName }).FirstAsync(ct);
        if (employee.Status == EmploymentStatus.Terminated) throw new ForbiddenException("Terminated employees cannot punch.");
        var cfg = await settings.GetAsync(new SettingContext(employee.CountryCode, employee.LegalEntityId, employee.BranchId, employee.DepartmentId, employeeId), ct);
        if (c.Source == PunchSource.Mobile && !cfg.EnableMobilePunch) throw new ForbiddenException("Mobile check-in is disabled.");
        if (c.Source == PunchSource.Web && !cfg.EnableWebPunch) throw new ForbiddenException("Web check-in is disabled.");
        if (cfg.RequireSelfie && c.Source == PunchSource.Mobile && c.SelfieFileId is null) throw new DomainException("A selfie is required for mobile check-in.", "selfie_required");

        // Offline punches carry the device timestamp; accept up to 72h old, never in the future.
        var now = clock.UtcNow;
        var timestamp = c.ClientTimestampUtc is { } t && t <= now.AddMinutes(2) && t >= now.AddHours(-72) ? t : now;
        var tz = await calculator.EmployeeTimeZoneAsync(employeeId, ct);
        var local = clock.ToLocal(timestamp, tz);
        var workDate = DateOnly.FromDateTime(local);
        // Night shifts: a check-out after midnight belongs to the date the shift started, unless a new day was already started.
        if (c.Type == PunchType.Out && !await db.Query<AttendanceRecord>().AnyAsync(r => r.EmployeeId == employeeId && r.WorkDate == workDate && r.FirstInUtc != null, ct)
            && await calculator.NightWorkDateAsync(employeeId, local, ct) is { } night) workDate = night;
        var shift = await calculator.ResolveShiftAsync(employeeId, workDate, ct);

        var geofence = employee.BranchId is null ? null : await db.Query<Branch>().Where(b => b.Id == employee.BranchId).Select(b => b.Geofence).FirstOrDefaultAsync(ct);
        var location = c.Latitude is not null && c.Longitude is not null ? new GeoPoint(c.Latitude.Value, c.Longitude.Value) : null;

        var record = await records.FirstOrDefaultAsync(new RecordForDaySpec(employeeId, workDate), ct);
        if (record is null)
        {
            record = AttendanceRecord.Create(tenant.RequireTenantId(), employeeId, workDate, shift?.Id);
            await records.AddAsync(record, ct);
        }
        record.AddPunch(timestamp, c.Type, c.Source, location, geofence, cfg.EnforceGeofence, c.SelfieFileId, c.DeviceId, c.ClientId, c.Notes);
        await calculator.RecalculateAsync(record, ct);
        await realtime.ToTenantAsync(tenant.RequireTenantId(), "attendance.punched", new { employeeId, workDate, type = c.Type.ToString() }, ct);
        return AttendanceMapping.ToDto(record, employee.DisplayName, shift?.Name);
    }
}

internal sealed class RecordForDaySpec : Specification<AttendanceRecord>
{
    public RecordForDaySpec(Guid employeeId, DateOnly date) : base(r => r.EmployeeId == employeeId && r.WorkDate == date) => Include(nameof(AttendanceRecord.Punches));
}

/// <summary>Background-sync endpoint for the PWA offline punch queue. Each punch is processed independently.</summary>
[RequirePermission(Permissions.Attendance.Punch), RequireModule(Modules.Attendance)]
public sealed record SyncOfflinePunchesCommand(IReadOnlyList<PunchCommand> Punches) : IQuery<IReadOnlyList<OfflinePunchResult>>;
public sealed record OfflinePunchResult(string? ClientId, bool Succeeded, string? Error);
internal sealed class SyncOfflinePunchesHandler(ISender sender) : IRequestHandler<SyncOfflinePunchesCommand, IReadOnlyList<OfflinePunchResult>>
{
    public async Task<IReadOnlyList<OfflinePunchResult>> Handle(SyncOfflinePunchesCommand c, CancellationToken ct)
    {
        var results = new List<OfflinePunchResult>();
        foreach (var p in c.Punches.OrderBy(p => p.ClientTimestampUtc).Take(100))
        {
            try { await sender.Send(p, ct); results.Add(new OfflinePunchResult(p.ClientId, true, null)); }
            catch (DomainException ex) { results.Add(new OfflinePunchResult(p.ClientId, false, ex.Message)); }
            catch (ValidationException ex) { results.Add(new OfflinePunchResult(p.ClientId, false, ex.Message)); }
        }
        return results;
    }
}

[Authenticated, RequireModule(Modules.Attendance)]
public sealed record GetTodayStatusQuery : IQuery<TodayStatusDto>;
internal sealed class GetTodayStatusHandler(IReadStore db, ICurrentUser user, IClock clock, IAttendanceCalculator calculator, ISettingsProvider<AttendanceSettings> settings) : IRequestHandler<GetTodayStatusQuery, TodayStatusDto>
{
    public async Task<TodayStatusDto> Handle(GetTodayStatusQuery q, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var employee = await db.Query<Employee>().Where(e => e.Id == me).Select(e => new { e.CountryCode, e.LegalEntityId, e.BranchId, e.DepartmentId }).FirstAsync(ct);
        var tz = await calculator.EmployeeTimeZoneAsync(me, ct);
        var today = clock.TodayIn(tz);
        var shift = await calculator.ResolveShiftAsync(me, today, ct);
        var record = await db.Query<AttendanceRecord>().Include(r => r.Punches).FirstOrDefaultAsync(r => r.EmployeeId == me && r.WorkDate == today, ct);
        if (record is null && await calculator.NightWorkDateAsync(me, clock.ToLocal(clock.UtcNow, tz), ct) is { } night
            && await db.Query<AttendanceRecord>().Include(r => r.Punches).FirstOrDefaultAsync(r => r.EmployeeId == me && r.WorkDate == night && r.LastOutUtc == null, ct) is { } open)
        {
            record = open;
            shift = await calculator.ResolveShiftAsync(me, night, ct);
        }
        var geofence = employee.BranchId is null ? null : await db.Query<Branch>().Where(b => b.Id == employee.BranchId).Select(b => b.Geofence).FirstOrDefaultAsync(ct);
        var cfg = await settings.GetAsync(new SettingContext(employee.CountryCode, employee.LegalEntityId, employee.BranchId, employee.DepartmentId, me), ct);
        var punches = record?.Punches.Select(AttendanceMapping.ToDto).ToList() ?? [];
        var checkedIn = punches.Count > 0 && punches[^1].Type == PunchType.In;
        return new TodayStatusDto(record?.WorkDate ?? today, tz, checkedIn, record?.FirstInUtc, record?.LastOutUtc, record?.WorkedMinutes ?? 0, shift?.Name, shift?.StartTime, shift?.EndTime,
            geofence, cfg.RequireSelfie, cfg.EnforceGeofence, cfg.EnableMobilePunch, cfg.EnableWebPunch, punches);
    }
}

// ======================= Register / my attendance =======================
[Authenticated, RequireModule(Modules.Attendance)]
public sealed record GetMyAttendanceQuery(DateOnly From, DateOnly To) : IQuery<IReadOnlyList<AttendanceDayDto>>;
internal sealed class GetMyAttendanceHandler(IReadStore db, ICurrentUser user) : IRequestHandler<GetMyAttendanceQuery, IReadOnlyList<AttendanceDayDto>>
{
    public async Task<IReadOnlyList<AttendanceDayDto>> Handle(GetMyAttendanceQuery q, CancellationToken ct)
    {
        if (q.To < q.From || q.To.DayNumber - q.From.DayNumber > 92) throw new DomainException("Range must be at most 92 days.");
        var me = user.RequireEmployeeId();
        var rows = await db.Query<AttendanceRecord>().Include(r => r.Punches).Where(r => r.EmployeeId == me && r.WorkDate >= q.From && r.WorkDate <= q.To).OrderByDescending(r => r.WorkDate).ToListAsync(ct);
        var shifts = await db.Query<Shift>().ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        return rows.Select(r => AttendanceMapping.ToDto(r, null, r.ShiftId is null ? null : shifts.GetValueOrDefault(r.ShiftId.Value))).ToList();
    }
}

[RequirePermission(Permissions.Attendance.View), RequireModule(Modules.Attendance)]
public sealed record GetAttendanceRegisterQuery(DateOnly Date, Guid? DepartmentId, AttendanceStatus? Status, PageRequest Page) : IQuery<PagedResult<AttendanceDayDto>>;
internal sealed class GetAttendanceRegisterHandler(IReadStore db, IAccessService access) : IRequestHandler<GetAttendanceRegisterQuery, PagedResult<AttendanceDayDto>>
{
    public async Task<PagedResult<AttendanceDayDto>> Handle(GetAttendanceRegisterQuery q, CancellationToken ct)
    {
        var filter = await access.EmployeeFilterAsync(Permissions.Attendance.View, ct);
        var employees = db.Query<Employee>().Where(filter).Where(e => e.Status != EmploymentStatus.Terminated && e.HireDate <= q.Date);
        if (q.DepartmentId is not null) employees = employees.Where(e => e.DepartmentId == q.DepartmentId);
        if (!string.IsNullOrWhiteSpace(q.Page.Search)) employees = employees.Where(e => e.DisplayName.Contains(q.Page.Search) || e.EmployeeNumber.Contains(q.Page.Search));
        var joined = from e in employees
                     join r in db.Query<AttendanceRecord>().Where(r => r.WorkDate == q.Date) on e.Id equals r.EmployeeId into rs
                     from r in rs.DefaultIfEmpty()
                     select new { e.Id, e.DisplayName, Record = r };
        if (q.Status is not null) joined = joined.Where(x => (x.Record == null ? AttendanceStatus.Pending : x.Record.Status) == q.Status);
        var total = await joined.CountAsync(ct);
        var page = await joined.OrderBy(x => x.DisplayName).Skip(q.Page.Skip).Take(q.Page.SafePageSize).ToListAsync(ct);
        var recordIds = page.Where(p => p.Record != null).Select(p => p.Record!.Id).ToList();
        var punches = await db.Query<AttendancePunch>().Where(p => recordIds.Contains(p.AttendanceRecordId)).ToListAsync(ct);
        var shifts = await db.Query<Shift>().ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var items = page.Select(p => p.Record is null
            ? new AttendanceDayDto(null, p.Id, p.DisplayName, q.Date, null, null, null, 0, 0, 0, 0, 0, AttendanceStatus.Pending, false, false, false, [])
            : new AttendanceDayDto(p.Record.Id, p.Id, p.DisplayName, q.Date, p.Record.ShiftId is null ? null : shifts.GetValueOrDefault(p.Record.ShiftId.Value), p.Record.FirstInUtc, p.Record.LastOutUtc,
                p.Record.WorkedMinutes, p.Record.LateMinutes, p.Record.EarlyOutMinutes, p.Record.OvertimeMinutes, p.Record.ApprovedOvertimeMinutes, p.Record.Status, p.Record.IsRegularized,
                p.Record.IsLocked, p.Record.HasGeofenceViolation, punches.Where(x => x.AttendanceRecordId == p.Record.Id).OrderBy(x => x.TimestampUtc).Select(AttendanceMapping.ToDto).ToList())).ToList();
        return new PagedResult<AttendanceDayDto>(items, total, q.Page.SafePage, q.Page.SafePageSize);
    }
}

/// <summary>Status counts for one day across the employees the caller may see (attendance register header).</summary>
[RequirePermission(Permissions.Attendance.View), RequireModule(Modules.Attendance)]
public sealed record GetDailyAttendanceSummaryQuery(DateOnly Date, Guid? DepartmentId = null) : IQuery<AttendanceSummaryDto>;
internal sealed class GetDailyAttendanceSummaryHandler(IReadStore db, IAccessService access) : IRequestHandler<GetDailyAttendanceSummaryQuery, AttendanceSummaryDto>
{
    public async Task<AttendanceSummaryDto> Handle(GetDailyAttendanceSummaryQuery q, CancellationToken ct)
    {
        var filter = await access.EmployeeFilterAsync(Permissions.Attendance.View, ct);
        var employees = db.Query<Employee>().Where(filter);
        if (q.DepartmentId is { } dept) employees = employees.Where(e => e.DepartmentId == dept);
        var rows = await (from r in db.Query<AttendanceRecord>() join e in employees on r.EmployeeId equals e.Id where r.WorkDate == q.Date
                          select new { r.Status, r.WorkedMinutes, r.ApprovedOvertimeMinutes, r.LateMinutes }).ToListAsync(ct);
        return new AttendanceSummaryDto(rows.Count(r => r.Status == AttendanceStatus.Present), rows.Count(r => r.Status == AttendanceStatus.Late), rows.Count(r => r.Status == AttendanceStatus.Absent),
            rows.Count(r => r.Status is AttendanceStatus.HalfDay or AttendanceStatus.HalfDayLeave), rows.Count(r => r.Status == AttendanceStatus.OnLeave), rows.Count(r => r.Status == AttendanceStatus.Holiday),
            rows.Count(r => r.Status == AttendanceStatus.WeeklyOff), rows.Sum(r => r.WorkedMinutes), rows.Sum(r => r.ApprovedOvertimeMinutes), rows.Sum(r => r.LateMinutes));
    }
}

[Authenticated, RequireModule(Modules.Attendance)]
public sealed record GetAttendanceSummaryQuery(Guid? EmployeeId, DateOnly From, DateOnly To) : IQuery<AttendanceSummaryDto>;
internal sealed class GetAttendanceSummaryHandler(IReadStore db, ICurrentUser user, IAccessService access) : IRequestHandler<GetAttendanceSummaryQuery, AttendanceSummaryDto>
{
    public async Task<AttendanceSummaryDto> Handle(GetAttendanceSummaryQuery q, CancellationToken ct)
    {
        var id = q.EmployeeId ?? user.RequireEmployeeId();
        if (id != user.EmployeeId) await access.EnsureCanAccessEmployeeAsync(id, Permissions.Attendance.View, ct);
        var rows = await db.Query<AttendanceRecord>().Where(r => r.EmployeeId == id && r.WorkDate >= q.From && r.WorkDate <= q.To)
            .Select(r => new { r.Status, r.WorkedMinutes, r.ApprovedOvertimeMinutes, r.LateMinutes }).ToListAsync(ct);
        return new AttendanceSummaryDto(rows.Count(r => r.Status == AttendanceStatus.Present), rows.Count(r => r.Status == AttendanceStatus.Late), rows.Count(r => r.Status == AttendanceStatus.Absent),
            rows.Count(r => r.Status is AttendanceStatus.HalfDay or AttendanceStatus.HalfDayLeave), rows.Count(r => r.Status == AttendanceStatus.OnLeave), rows.Count(r => r.Status == AttendanceStatus.Holiday),
            rows.Count(r => r.Status == AttendanceStatus.WeeklyOff), rows.Sum(r => r.WorkedMinutes), rows.Sum(r => r.ApprovedOvertimeMinutes), rows.Sum(r => r.LateMinutes));
    }
}

// ======================= Regularization & overtime =======================
[RequirePermission(Permissions.Attendance.RegularizeRequest, Permissions.Ess.RequestCreate), RequireModule(Modules.Attendance)]
public sealed record RequestRegularizationCommand(DateOnly WorkDate, TimeOnly? CheckIn, TimeOnly? CheckOut, string Reason) : ICommand<Guid>;
public sealed class RequestRegularizationValidator : AbstractValidator<RequestRegularizationCommand>
{
    public RequestRegularizationValidator() { RuleFor(x => x.Reason).NotEmpty().MaximumLength(1000); RuleFor(x => x).Must(x => x.CheckIn is not null || x.CheckOut is not null).WithMessage("Provide a check-in or check-out time."); }
}
internal sealed class RequestRegularizationHandler(IRepository<RegularizationRequest> repo, IReadStore db, ICurrentUser user, ITenantContext tenant, IClock clock,
    IAttendanceCalculator calculator, ISettingsProvider<AttendanceSettings> settings, IWorkflowEngine workflow) : IRequestHandler<RequestRegularizationCommand, Guid>
{
    public async Task<Guid> Handle(RequestRegularizationCommand c, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var tz = await calculator.EmployeeTimeZoneAsync(me, ct);
        var today = clock.TodayIn(tz);
        var cfg = await settings.GetAsync(null, ct);
        var monthStart = new DateOnly(c.WorkDate.Year, c.WorkDate.Month, 1);
        var used = await db.Query<RegularizationRequest>().CountAsync(r => r.EmployeeId == me && r.WorkDate >= monthStart && r.WorkDate < monthStart.AddMonths(1)
            && r.Status != Domain.Workflow.WorkflowStatus.Rejected && r.Status != Domain.Workflow.WorkflowStatus.Cancelled, ct);
        if (used >= cfg.MaxRegularizationsPerMonth) throw new DomainException($"You can submit at most {cfg.MaxRegularizationsPerMonth} regularizations per month.", "regularization_limit");
        if (await db.Query<AttendanceRecord>().AnyAsync(r => r.EmployeeId == me && r.WorkDate == c.WorkDate && r.IsLocked, ct))
            throw new DomainException("Attendance for this date is locked for payroll.", "attendance_locked");
        var (inUtc, outUtc) = await calculator.TypedTimesAsync(me, c.WorkDate, c.CheckIn, c.CheckOut, ct);
        var request = RegularizationRequest.Create(tenant.RequireTenantId(), me, c.WorkDate, inUtc, outUtc, c.Reason, today, cfg.RegularizationMaxPastDays);
        await repo.AddAsync(request, ct);
        await workflow.SubmitAsync(request, $"Attendance regularization – {c.WorkDate:dd MMM yyyy}", c.Reason, me, ct);
        return request.Id;
    }
}

internal sealed class RegularizationApprovedHandler(IRepository<AttendanceRecord> records, IAttendanceCalculator calculator) : INotificationHandler<DomainEventNotification<RegularizationApproved>>
{
    public async Task Handle(DomainEventNotification<RegularizationApproved> n, CancellationToken ct)
    {
        var e = n.Event;
        var record = await records.FirstOrDefaultAsync(new RecordForDaySpec(e.EmployeeId, e.WorkDate), ct);
        if (record is null)
        {
            record = AttendanceRecord.Create(e.TenantId, e.EmployeeId, e.WorkDate, null);
            await records.AddAsync(record, ct);
        }
        record.ApplyRegularization(e.InUtc, e.OutUtc, e.Reason);
        await calculator.RecalculateAsync(record, ct);
    }
}

[RequirePermission(Permissions.Attendance.OvertimeApprove), RequireModule(Modules.Attendance)]
public sealed record ApproveOvertimeCommand(Guid RecordId, int ApprovedMinutes) : ICommand;
internal sealed class ApproveOvertimeHandler(IRepository<AttendanceRecord> records, IAccessService access) : IRequestHandler<ApproveOvertimeCommand>
{
    public async Task Handle(ApproveOvertimeCommand c, CancellationToken ct)
    {
        var r = await records.GetRequiredAsync(c.RecordId, ct);
        await access.EnsureCanAccessEmployeeAsync(r.EmployeeId, Permissions.Attendance.OvertimeApprove, ct);
        r.ApproveOvertime(c.ApprovedMinutes);
    }
}

[RequirePermission(Permissions.Attendance.Edit), RequireModule(Modules.Attendance)]
public sealed record EditAttendanceCommand(Guid EmployeeId, DateOnly WorkDate, TimeOnly? CheckIn, TimeOnly? CheckOut, string Reason) : ICommand;
internal sealed class EditAttendanceHandler(IRepository<AttendanceRecord> records, IAccessService access, ITenantContext tenant, IAttendanceCalculator calculator) : IRequestHandler<EditAttendanceCommand>
{
    public async Task Handle(EditAttendanceCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Attendance.Edit, ct);
        var record = await records.FirstOrDefaultAsync(new RecordForDaySpec(c.EmployeeId, c.WorkDate), ct);
        if (record is null) { record = AttendanceRecord.Create(tenant.RequireTenantId(), c.EmployeeId, c.WorkDate, null); await records.AddAsync(record, ct); }
        var (inUtc, outUtc) = await calculator.TypedTimesAsync(c.EmployeeId, c.WorkDate, c.CheckIn, c.CheckOut, ct);
        record.ApplyRegularization(inUtc, outUtc, c.Reason);
        await calculator.RecalculateAsync(record, ct);
    }
}

// ======================= Biometric / CSV import =======================
public sealed record DevicePunch(string EmployeeNumber, DateTime LocalTimestamp, PunchType? Type);

/// <summary>Biometric device push (authenticated by API key). Timestamps are in the device's time zone.</summary>
[RequirePermission(Permissions.Attendance.Import), RequireModule(Modules.Attendance)]
public sealed record ImportDevicePunchesCommand(string DeviceSerial, IReadOnlyList<DevicePunch> Punches) : ICommand<ImportPunchesResult>;
public sealed record ImportPunchesResult(int Imported, int Skipped, IReadOnlyList<string> Errors);

internal sealed class ImportDevicePunchesHandler(IRepository<AttendanceRecord> records, IRepository<BiometricDevice> devices, IReadStore db, ITenantContext tenant, IClock clock, IAttendanceCalculator calculator)
    : IRequestHandler<ImportDevicePunchesCommand, ImportPunchesResult>
{
    public async Task<ImportPunchesResult> Handle(ImportDevicePunchesCommand c, CancellationToken ct)
    {
        var device = await devices.FirstOrDefaultAsync(new AdHocSpecification<BiometricDevice>(d => d.SerialNumber == c.DeviceSerial && d.IsActive), ct)
                     ?? throw new DomainException($"Device {c.DeviceSerial} is not registered.", "unknown_device");
        var numbers = c.Punches.Select(p => p.EmployeeNumber).Distinct().ToList();
        var employees = await db.Query<Employee>().Where(e => numbers.Contains(e.EmployeeNumber)).ToDictionaryAsync(e => e.EmployeeNumber, e => e.Id, ct);
        var errors = new List<string>();
        int imported = 0, skipped = 0;
        var touched = new Dictionary<(Guid, DateOnly), AttendanceRecord>();
        foreach (var p in c.Punches.OrderBy(p => p.LocalTimestamp))
        {
            if (!employees.TryGetValue(p.EmployeeNumber, out var empId)) { errors.Add($"Unknown employee {p.EmployeeNumber}"); skipped++; continue; }
            var utc = clock.ToUtc(p.LocalTimestamp, device.TimeZone);
            var date = DateOnly.FromDateTime(p.LocalTimestamp);
            async Task<AttendanceRecord?> FindAsync(DateOnly d) =>
                touched.GetValueOrDefault((empId, d)) ?? await records.FirstOrDefaultAsync(new RecordForDaySpec(empId, d), ct);
            var record = await FindAsync(date);
            // The morning check-out of a night shift belongs to the day the shift started.
            if (p.Type != PunchType.In && record?.Punches.Any(x => x.Type == PunchType.In) != true && await calculator.NightWorkDateAsync(empId, p.LocalTimestamp, ct) is { } night
                && await FindAsync(night) is { } previous && previous.Punches.LastOrDefault()?.Type == PunchType.In)
            {
                record = previous;
                date = night;
            }
            if (record is null) { record = AttendanceRecord.Create(tenant.RequireTenantId(), empId, date, null); await records.AddAsync(record, ct); }
            touched[(empId, date)] = record;
            var type = p.Type ?? (record.Punches.Count % 2 == 0 ? PunchType.In : PunchType.Out);
            try
            {
                record.AddPunch(utc, type, PunchSource.Biometric, null, null, false, null, device.SerialNumber, $"{device.SerialNumber}:{p.EmployeeNumber}:{p.LocalTimestamp:O}", null);
                imported++;
            }
            catch (DomainException ex) { errors.Add($"{p.EmployeeNumber} {p.LocalTimestamp:g}: {ex.Message}"); skipped++; }
        }
        foreach (var r in touched.Values) await calculator.RecalculateAsync(r, ct);
        device.MarkSynced(clock.UtcNow);
        return new ImportPunchesResult(imported, skipped, errors.Take(100).ToList());
    }
}

/// <summary>CSV/Excel import: columns EmployeeNumber, Timestamp (local, ISO or yyyy-MM-dd HH:mm), Type (In/Out, optional).</summary>
[RequirePermission(Permissions.Attendance.Import), RequireModule(Modules.Attendance)]
public sealed record ImportPunchFileCommand(Guid FileId, string DeviceSerial) : ICommand<ImportPunchesResult>;
internal sealed class ImportPunchFileHandler(IReadStore db, IFileStorage storage, ISpreadsheetService sheets, ISender sender) : IRequestHandler<ImportPunchFileCommand, ImportPunchesResult>
{
    public async Task<ImportPunchesResult> Handle(ImportPunchFileCommand c, CancellationToken ct)
    {
        var file = await db.Query<Domain.Files.StoredFile>().FirstOrDefaultAsync(f => f.Id == c.FileId, ct) ?? throw new NotFoundException("File", c.FileId);
        await using var stream = await storage.OpenAsync(file.StorageKey, ct);
        var rows = sheets.Read(stream, file.FileName);
        var punches = new List<DevicePunch>();
        var errors = new List<string>();
        var line = 1;
        foreach (var row in rows)
        {
            line++;
            var number = row.GetValueOrDefault("EmployeeNumber");
            var ts = row.GetValueOrDefault("Timestamp");
            if (string.IsNullOrWhiteSpace(number) || !DateTime.TryParse(ts, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var local))
            { errors.Add($"Row {line}: invalid employee number or timestamp."); continue; }
            PunchType? type = Enum.TryParse<PunchType>(row.GetValueOrDefault("Type"), true, out var t) ? t : null;
            punches.Add(new DevicePunch(number.Trim(), local, type));
        }
        var result = await sender.Send(new ImportDevicePunchesCommand(c.DeviceSerial, punches), ct);
        return result with { Errors = errors.Concat(result.Errors).Take(200).ToList(), Skipped = result.Skipped + errors.Count };
    }
}

[RequirePermission(Permissions.Attendance.Import)]
public sealed record RegisterDeviceCommand(string SerialNumber, string Name, Guid? BranchId, string TimeZone) : ICommand<Guid>;
internal sealed class RegisterDeviceHandler(IRepository<BiometricDevice> repo, ITenantContext tenant) : IRequestHandler<RegisterDeviceCommand, Guid>
{
    public async Task<Guid> Handle(RegisterDeviceCommand c, CancellationToken ct)
    {
        if (await repo.AnyAsync(d => d.SerialNumber == c.SerialNumber, ct)) throw new ConflictException("Device already registered.");
        var d = BiometricDevice.Register(tenant.RequireTenantId(), c.SerialNumber, c.Name, c.BranchId, c.TimeZone);
        await repo.AddAsync(d, ct);
        return d.Id;
    }
}

// ======================= Daily processing =======================
/// <summary>Creates/refreshes attendance records for a date: absent, leave, holiday, weekly-off detection.</summary>
[RequirePermission(Permissions.Attendance.Edit)]
public sealed record ProcessDailyAttendanceCommand(DateOnly Date) : ICommand<int>;
internal sealed class ProcessDailyAttendanceHandler(IRepository<AttendanceRecord> records, IReadStore db, ITenantContext tenant, IAttendanceCalculator calculator) : IRequestHandler<ProcessDailyAttendanceCommand, int>
{
    public async Task<int> Handle(ProcessDailyAttendanceCommand c, CancellationToken ct)
    {
        var employees = await db.Query<Employee>().Where(e => e.HireDate <= c.Date && (e.Status != EmploymentStatus.Terminated || e.LastWorkingDate >= c.Date)).Select(e => e.Id).ToListAsync(ct);
        var existing = await records.ListAsync(new AdHocSpecification<AttendanceRecord>(r => r.WorkDate == c.Date && employees.Contains(r.EmployeeId), false, nameof(AttendanceRecord.Punches)), ct);
        var map = existing.ToDictionary(r => r.EmployeeId);
        var count = 0;
        foreach (var id in employees)
        {
            if (!map.TryGetValue(id, out var record))
            {
                record = AttendanceRecord.Create(tenant.RequireTenantId(), id, c.Date, null);
                await records.AddAsync(record, ct);
            }
            if (record.IsLocked) continue;
            await calculator.RecalculateAsync(record, ct);
            count++;
        }
        return count;
    }
}

// ======================= Shifts / roster / OT rules =======================
[Authenticated, RequireModule(Modules.Attendance)]
public sealed record ListShiftsQuery : IQuery<IReadOnlyList<ShiftDto>>;
internal sealed class ListShiftsHandler(IReadStore db) : IRequestHandler<ListShiftsQuery, IReadOnlyList<ShiftDto>>
{
    public async Task<IReadOnlyList<ShiftDto>> Handle(ListShiftsQuery q, CancellationToken ct) =>
        (await db.Query<Shift>().OrderBy(s => s.Code).ToListAsync(ct)).Select(s => new ShiftDto(s.Id, s.Code, s.Name, s.StartTime, s.EndTime, s.BreakMinutes, s.GraceInMinutes, s.GraceOutMinutes,
            s.IsFlexible, s.CoreStart, s.CoreEnd, s.RequiredMinutes, s.HalfDayThresholdMinutes, s.AbsentThresholdMinutes, s.WeeklyOffDays, s.Color, s.OvertimeRuleId, s.IsActive, s.AllowancePerDay)).ToList();
}

[RequirePermission(Permissions.Attendance.ShiftManage), RequireModule(Modules.Attendance)]
public sealed record SaveShiftCommand(Guid? Id, string Code, string Name, TimeOnly StartTime, TimeOnly EndTime, int BreakMinutes, int GraceInMinutes, int GraceOutMinutes, bool IsFlexible,
    TimeOnly? CoreStart, TimeOnly? CoreEnd, List<DayOfWeek> WeeklyOffDays, int? RequiredMinutes, int? HalfDayThresholdMinutes, int? AbsentThresholdMinutes, string Color, Guid? OvertimeRuleId, bool IsActive = true, decimal AllowancePerDay = 0) : ICommand<Guid>;
internal sealed class SaveShiftHandler(IRepository<Shift> repo, ITenantContext tenant) : IRequestHandler<SaveShiftCommand, Guid>
{
    public async Task<Guid> Handle(SaveShiftCommand c, CancellationToken ct)
    {
        Shift s;
        if (c.Id is null)
        {
            if (await repo.AnyAsync(x => x.Code == c.Code.ToUpper(), ct)) throw new ConflictException($"Shift '{c.Code}' already exists.");
            s = Shift.Create(tenant.RequireTenantId(), c.Code, c.Name, c.StartTime, c.EndTime, c.BreakMinutes, c.GraceInMinutes, c.GraceOutMinutes, c.WeeklyOffDays, c.IsFlexible, c.CoreStart, c.CoreEnd);
            await repo.AddAsync(s, ct);
        }
        else
        {
            s = await repo.GetRequiredAsync(c.Id.Value, ct);
            s.Update(c.Name, c.StartTime, c.EndTime, c.BreakMinutes, c.GraceInMinutes, c.GraceOutMinutes, c.WeeklyOffDays, c.IsFlexible, c.CoreStart, c.CoreEnd);
        }
        var required = c.RequiredMinutes ?? s.ScheduledMinutes - c.BreakMinutes;
        s.ConfigureThresholds(required, c.HalfDayThresholdMinutes ?? required / 2, c.AbsentThresholdMinutes ?? required / 4, c.OvertimeRuleId, c.Color, c.IsActive);
        s.SetAllowance(c.AllowancePerDay);
        return s.Id;
    }
}

[RequirePermission(Permissions.Attendance.RosterManage), RequireModule(Modules.Attendance)]
public sealed record AssignRosterCommand(IReadOnlyList<Guid> EmployeeIds, Guid ShiftId, DateOnly From, DateOnly? To, string? Notes) : ICommand<int>;
/// <summary>
/// Gives employees a standing shift from a date (or for a period). What was assigned around the period stays: a week of cover
/// ends on its last day and the normal shift carries on after it.
/// </summary>
internal sealed class AssignRosterHandler(IRepository<ShiftAssignment> repo, IReadStore db, IAccessService access, ITenantContext tenant, IUnitOfWork uow, IRosterPlanner planner) : IRequestHandler<AssignRosterCommand, int>
{
    public async Task<int> Handle(AssignRosterCommand c, CancellationToken ct)
    {
        var ids = c.EmployeeIds.Distinct().ToList();
        if (!await db.Query<Shift>().AnyAsync(s => s.Id == c.ShiftId && s.IsActive, ct)) throw new DomainException("Choose an active shift.", "invalid_shift");
        foreach (var id in ids) await access.EnsureCanAccessEmployeeAsync(id, Permissions.Attendance.RosterManage, ct);
        await planner.EnsureNotLockedAsync(ids, c.From, c.To, null, ct);
        foreach (var id in ids)
        {
            var overlapping = await repo.ListAsync(new AdHocSpecification<ShiftAssignment>(a => a.EmployeeId == id && (a.EffectiveTo == null || a.EffectiveTo >= c.From)
                && (c.To == null || a.EffectiveFrom <= c.To)), ct);
            foreach (var a in overlapping)
            {
                var (keep, rest) = a.CarveOut(c.From, c.To);
                if (!keep) repo.Remove(a);
                if (rest is not null) await repo.AddAsync(rest, ct);
            }
            await repo.AddAsync(ShiftAssignment.Create(tenant.RequireTenantId(), id, c.ShiftId, c.From, c.To, c.Notes), ct);
        }
        await uow.SaveChangesAsync(ct);
        await planner.SyncAttendanceAsync(ids, c.From, c.To, ct);
        return ids.Count;
    }
}

[RequirePermission(Permissions.Attendance.View), RequireModule(Modules.Attendance)]
public sealed record GetRosterQuery(DateOnly From, DateOnly To, Guid? DepartmentId) : IQuery<IReadOnlyList<RosterEntryDto>>;
internal sealed class GetRosterHandler(IReadStore db, IAccessService access) : IRequestHandler<GetRosterQuery, IReadOnlyList<RosterEntryDto>>
{
    public async Task<IReadOnlyList<RosterEntryDto>> Handle(GetRosterQuery q, CancellationToken ct)
    {
        var ids = await access.ScopedEmployeeIdsAsync(Permissions.Attendance.View, ct);
        var query = from a in db.Query<ShiftAssignment>()
                    join e in db.Query<Employee>() on a.EmployeeId equals e.Id
                    join s in db.Query<Shift>() on a.ShiftId equals s.Id
                    where ids.Contains(e.Id) && a.EffectiveFrom <= q.To && (a.EffectiveTo == null || a.EffectiveTo >= q.From) && (q.DepartmentId == null || e.DepartmentId == q.DepartmentId)
                    orderby e.DisplayName, a.EffectiveFrom
                    select new RosterEntryDto(a.Id, e.Id, e.DisplayName, s.Id, s.Name, s.Color, a.EffectiveFrom, a.EffectiveTo);
        return await query.Take(2000).ToListAsync(ct);
    }
}

[RequirePermission(Permissions.Attendance.ShiftManage), RequireModule(Modules.Attendance)]
public sealed record ListOvertimeRulesQuery : IQuery<IReadOnlyList<OvertimeRuleDto>>;
internal sealed class ListOvertimeRulesHandler(IReadStore db) : IRequestHandler<ListOvertimeRulesQuery, IReadOnlyList<OvertimeRuleDto>>
{
    public async Task<IReadOnlyList<OvertimeRuleDto>> Handle(ListOvertimeRulesQuery q, CancellationToken ct) =>
        await db.Query<OvertimeRule>().OrderBy(r => r.Name).Select(r => new OvertimeRuleDto(r.Id, r.Name, r.LegalEntityId, r.MinimumMinutes, r.RoundingMinutes, r.WorkdayMultiplier,
            r.WeekendMultiplier, r.HolidayMultiplier, r.NightMultiplier, r.MaxDailyMinutes, r.MaxMonthlyMinutes, r.RequiresApproval, r.Expression, r.IsActive)).ToListAsync(ct);
}

[RequirePermission(Permissions.Attendance.ShiftManage), RequireModule(Modules.Attendance)]
public sealed record SaveOvertimeRuleCommand(Guid? Id, string Name, Guid? LegalEntityId, int MinimumMinutes, int RoundingMinutes, decimal WorkdayMultiplier, decimal WeekendMultiplier,
    decimal HolidayMultiplier, decimal NightMultiplier, int MaxDailyMinutes, int MaxMonthlyMinutes, bool RequiresApproval, string? Expression, bool IsActive = true) : ICommand<Guid>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}
internal sealed class SaveOvertimeRuleHandler(IRepository<OvertimeRule> repo, ITenantContext tenant) : IRequestHandler<SaveOvertimeRuleCommand, Guid>
{
    public async Task<Guid> Handle(SaveOvertimeRuleCommand c, CancellationToken ct)
    {
        OvertimeRule r;
        if (c.Id is null)
        {
            r = OvertimeRule.Create(tenant.RequireTenantId(), c.Name, c.MinimumMinutes, c.WorkdayMultiplier, c.WeekendMultiplier, c.HolidayMultiplier, c.MaxDailyMinutes, c.MaxMonthlyMinutes, c.RequiresApproval, c.LegalEntityId);
            await repo.AddAsync(r, ct);
        }
        else r = await repo.GetRequiredAsync(c.Id.Value, ct);
        r.Update(c.Name, c.MinimumMinutes, c.RoundingMinutes, c.WorkdayMultiplier, c.WeekendMultiplier, c.HolidayMultiplier, c.NightMultiplier, c.MaxDailyMinutes, c.MaxMonthlyMinutes, c.RequiresApproval, c.Expression, c.IsActive);
        return r.Id;
    }
}

// ======================= Timesheets =======================
[RequirePermission(Permissions.Attendance.TimesheetSubmit), RequireModule(Modules.Attendance)]
public sealed record GetMyTimesheetQuery(DateOnly WeekStart) : IQuery<TimesheetDto?>;
internal sealed class GetMyTimesheetHandler(IReadStore db, ICurrentUser user) : IRequestHandler<GetMyTimesheetQuery, TimesheetDto?>
{
    public async Task<TimesheetDto?> Handle(GetMyTimesheetQuery q, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var t = await db.Query<Timesheet>().Include(x => x.Entries).FirstOrDefaultAsync(x => x.EmployeeId == me && x.WeekStart == q.WeekStart, ct);
        return t is null ? null : new TimesheetDto(t.Id, t.WeekStart, t.IsSubmitted, t.IsApproved, t.TotalHours, t.Entries.OrderBy(e => e.Date).Select(e => new TimesheetEntryDto(e.Date, e.Project, e.Task, e.Hours, e.Notes)).ToList());
    }
}

[RequirePermission(Permissions.Attendance.TimesheetSubmit), RequireModule(Modules.Attendance)]
public sealed record SaveTimesheetCommand(DateOnly WeekStart, IReadOnlyList<TimesheetEntryDto> Entries, bool Submit) : ICommand<Guid>;
internal sealed class SaveTimesheetHandler(IRepository<Timesheet> repo, ICurrentUser user, ITenantContext tenant) : IRequestHandler<SaveTimesheetCommand, Guid>
{
    public async Task<Guid> Handle(SaveTimesheetCommand c, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var t = await repo.FirstOrDefaultAsync(new AdHocSpecification<Timesheet>(x => x.EmployeeId == me && x.WeekStart == c.WeekStart, false, nameof(Timesheet.Entries)), ct);
        if (t is null) { t = Timesheet.Create(tenant.RequireTenantId(), me, c.WeekStart); await repo.AddAsync(t, ct); }
        foreach (var e in c.Entries) t.SetEntry(e.Date, e.Project, e.Task, e.Hours, e.Notes);
        if (c.Submit) t.Submit();
        return t.Id;
    }
}

public sealed record TeamTimesheetDto(Guid Id, Guid EmployeeId, string EmployeeName, DateOnly WeekStart, bool IsSubmitted, bool IsApproved, decimal TotalHours, IReadOnlyList<TimesheetEntryDto> Entries);

/// <summary>Timesheets of employees in the approver's data scope, for a week (submitted ones by default).</summary>
[RequirePermission(Permissions.Attendance.TimesheetApprove), RequireModule(Modules.Attendance)]
public sealed record ListTeamTimesheetsQuery(DateOnly? WeekStart = null, bool PendingOnly = true) : IQuery<IReadOnlyList<TeamTimesheetDto>>;
internal sealed class ListTeamTimesheetsHandler(IReadStore db, IAccessService access) : IRequestHandler<ListTeamTimesheetsQuery, IReadOnlyList<TeamTimesheetDto>>
{
    public async Task<IReadOnlyList<TeamTimesheetDto>> Handle(ListTeamTimesheetsQuery q, CancellationToken ct)
    {
        var filter = await access.EmployeeFilterAsync(Permissions.Attendance.TimesheetApprove, ct);
        var employees = db.Query<Employee>().Where(filter);
        var sheets = db.Query<Timesheet>().Include(t => t.Entries).Where(t => t.IsSubmitted);
        if (q.WeekStart is { } week) sheets = sheets.Where(t => t.WeekStart == week);
        if (q.PendingOnly) sheets = sheets.Where(t => !t.IsApproved);
        var rows = await (from t in sheets join e in employees on t.EmployeeId equals e.Id orderby t.WeekStart descending, e.DisplayName select new { t, e.DisplayName }).Take(500).ToListAsync(ct);
        return rows.Select(r => new TeamTimesheetDto(r.t.Id, r.t.EmployeeId, r.DisplayName, r.t.WeekStart, r.t.IsSubmitted, r.t.IsApproved, r.t.TotalHours,
            r.t.Entries.OrderBy(x => x.Date).Select(x => new TimesheetEntryDto(x.Date, x.Project, x.Task, x.Hours, x.Notes)).ToList())).ToList();
    }
}

[RequirePermission(Permissions.Attendance.TimesheetApprove), RequireModule(Modules.Attendance)]
public sealed record ApproveTimesheetCommand(Guid TimesheetId, bool Approve) : ICommand;
internal sealed class ApproveTimesheetHandler(IRepository<Timesheet> repo, IAccessService access) : IRequestHandler<ApproveTimesheetCommand>
{
    public async Task Handle(ApproveTimesheetCommand c, CancellationToken ct)
    {
        var t = await repo.GetRequiredAsync(c.TimesheetId, ct);
        await access.EnsureCanAccessEmployeeAsync(t.EmployeeId, Permissions.Attendance.TimesheetApprove, ct);
        if (c.Approve) t.Approve(); else t.Reopen();
    }
}

internal static class AttendanceMapping
{
    public static PunchDto ToDto(AttendancePunch p) => new(p.Id, p.TimestampUtc, p.Type, p.Source, p.Latitude, p.Longitude, p.WithinGeofence, p.SelfieFileId);
    public static AttendanceDayDto ToDto(AttendanceRecord r, string? employeeName, string? shiftName) =>
        new(r.Id, r.EmployeeId, employeeName, r.WorkDate, shiftName, r.FirstInUtc, r.LastOutUtc, r.WorkedMinutes, r.LateMinutes, r.EarlyOutMinutes, r.OvertimeMinutes,
            r.ApprovedOvertimeMinutes, r.Status, r.IsRegularized, r.IsLocked, r.HasGeofenceViolation, r.Punches.Select(ToDto).ToList());
}
