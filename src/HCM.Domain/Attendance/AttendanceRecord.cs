using HCM.Domain.Common;

namespace HCM.Domain.Attendance;

public enum PunchType { In = 0, Out = 1 }
public enum PunchSource { Mobile = 0, Web = 1, Biometric = 2, Import = 3, Regularization = 4, Kiosk = 5 }
public enum AttendanceStatus { Pending = 0, Present = 1, Late = 2, HalfDay = 3, Absent = 4, OnLeave = 5, Holiday = 6, WeeklyOff = 7, HalfDayLeave = 8 }

public sealed class AttendancePunch : TenantEntity
{
    private AttendancePunch() { }
    internal AttendancePunch(Guid tenantId, DateTime timestampUtc, PunchType type, PunchSource source, GeoPoint? location, bool? withinGeofence,
        Guid? selfieFileId, string? deviceId, string? clientId, string? notes)
    {
        TenantId = tenantId;
        TimestampUtc = timestampUtc;
        Type = type;
        Source = source;
        Latitude = location?.Latitude;
        Longitude = location?.Longitude;
        WithinGeofence = withinGeofence;
        SelfieFileId = selfieFileId;
        DeviceId = deviceId;
        ClientId = clientId;
        Notes = notes;
    }
    public Guid AttendanceRecordId { get; private set; }
    public DateTime TimestampUtc { get; private set; }
    public PunchType Type { get; private set; }
    public PunchSource Source { get; private set; }
    public double? Latitude { get; private set; }
    public double? Longitude { get; private set; }
    public bool? WithinGeofence { get; private set; }
    public Guid? SelfieFileId { get; private set; }
    public string? DeviceId { get; private set; }
    /// <summary>Client-generated id for offline punches; used to de-duplicate background sync replays.</summary>
    public string? ClientId { get; private set; }
    public string? Notes { get; private set; }
}

/// <summary>Daily attendance for an employee: punches plus computed metrics.</summary>
public sealed class AttendanceRecord : TenantEntity, IAggregateRoot
{
    private readonly List<AttendancePunch> _punches = [];
    private AttendanceRecord() { }

    public Guid EmployeeId { get; private set; }
    public DateOnly WorkDate { get; private set; }
    public Guid? ShiftId { get; private set; }
    public DateTime? FirstInUtc { get; private set; }
    public DateTime? LastOutUtc { get; private set; }
    public int WorkedMinutes { get; private set; }
    public int LateMinutes { get; private set; }
    public int EarlyOutMinutes { get; private set; }
    public int OvertimeMinutes { get; private set; }
    public int ApprovedOvertimeMinutes { get; private set; }
    /// <summary>The part of the overtime worked inside the night window.</summary>
    public int NightOvertimeMinutes { get; private set; }
    /// <summary>Whether the day was the employee's day off, by their roster or shift. Null on days recorded before this was kept.</summary>
    public bool? IsRestDay { get; private set; }
    public AttendanceStatus Status { get; private set; }
    public bool IsRegularized { get; private set; }
    public bool IsLocked { get; private set; }
    public bool HasGeofenceViolation { get; private set; }
    public string? Remarks { get; private set; }
    public IReadOnlyCollection<AttendancePunch> Punches => _punches.OrderBy(p => p.TimestampUtc).ToList().AsReadOnly();

    public static AttendanceRecord Create(Guid tenantId, Guid employeeId, DateOnly workDate, Guid? shiftId) =>
        new() { TenantId = tenantId, EmployeeId = employeeId, WorkDate = workDate, ShiftId = shiftId, Status = AttendanceStatus.Pending };

    public AttendancePunch AddPunch(DateTime timestampUtc, PunchType type, PunchSource source, GeoPoint? location, Geofence? geofence,
        bool enforceGeofence, Guid? selfieFileId, string? deviceId, string? clientId, string? notes)
    {
        EnsureNotLocked();
        if (clientId is not null)
        {
            var existing = _punches.FirstOrDefault(p => p.ClientId == clientId);
            if (existing is not null) return existing; // idempotent offline replay
        }
        bool? within = null;
        if (geofence is not null && location is not null) within = geofence.Contains(location);
        if (source == PunchSource.Mobile && enforceGeofence)
        {
            Rule.Ensure(location is not null, "location_required", "Location is required for mobile check-in.");
            Rule.Ensure(within != false, "outside_geofence", "You are outside the allowed check-in area.");
        }
        Rule.Ensure(!_punches.Any(p => Math.Abs((p.TimestampUtc - timestampUtc).TotalSeconds) < 60 && p.Type == type),
            "duplicate_punch", "A punch of this type was already recorded within the last minute.");
        var punch = new AttendancePunch(TenantId, timestampUtc, type, source, location, within, selfieFileId, deviceId, clientId, notes);
        _punches.Add(punch);
        if (within == false) HasGeofenceViolation = true;
        Raise(new AttendancePunched(TenantId, EmployeeId, Id, WorkDate, type, timestampUtc));
        return punch;
    }

    /// <summary>
    /// Recomputes metrics from punches. Times are compared in the employee's local time (offset supplied by the caller).
    /// </summary>
    public void Recalculate(Shift? shift, OvertimeRule? overtimeRule, TimeSpan utcOffset, bool isWeekend, bool isHoliday, decimal leaveDays,
        TimeOnly? nightStart = null, TimeOnly? nightEnd = null)
    {
        if (IsLocked) return;
        IsRestDay = isWeekend;
        NightOvertimeMinutes = 0;
        var ordered = _punches.OrderBy(p => p.TimestampUtc).ToList();
        FirstInUtc = ordered.FirstOrDefault(p => p.Type == PunchType.In)?.TimestampUtc;
        LastOutUtc = ordered.LastOrDefault(p => p.Type == PunchType.Out)?.TimestampUtc;

        // Pair In/Out punches sequentially to compute worked minutes (handles multiple sessions per day).
        var worked = 0d;
        DateTime? openIn = null;
        foreach (var p in ordered)
        {
            if (p.Type == PunchType.In) openIn ??= p.TimestampUtc;
            else if (openIn is not null) { worked += (p.TimestampUtc - openIn.Value).TotalMinutes; openIn = null; }
        }
        var breakMinutes = shift?.BreakMinutes ?? 0;
        WorkedMinutes = Math.Max(0, (int)worked - (worked > (shift?.HalfDayThresholdMinutes ?? 0) ? breakMinutes : 0));
        LateMinutes = 0;
        EarlyOutMinutes = 0;
        OvertimeMinutes = 0;

        if (leaveDays >= 1) { Status = AttendanceStatus.OnLeave; return; }
        if (isHoliday && FirstInUtc is null) { Status = AttendanceStatus.Holiday; return; }
        if (isWeekend && FirstInUtc is null) { Status = AttendanceStatus.WeeklyOff; return; }
        if (FirstInUtc is null) { Status = AttendanceStatus.Absent; return; }
        if (shift is null) { Status = AttendanceStatus.Present; return; }

        var (schedStart, schedEnd) = shift.ScheduleFor(WorkDate);
        var localIn = FirstInUtc.Value + utcOffset;
        var localOut = LastOutUtc is null ? (DateTime?)null : LastOutUtc.Value + utcOffset;

        if (!isWeekend && !isHoliday)
        {
            if (shift.IsFlexible)
            {
                if (shift.CoreStart is not null && localIn.TimeOfDay > shift.CoreStart.Value.ToTimeSpan())
                    LateMinutes = (int)(localIn.TimeOfDay - shift.CoreStart.Value.ToTimeSpan()).TotalMinutes;
            }
            else
            {
                var lateBy = (int)(localIn - schedStart).TotalMinutes;
                if (lateBy > shift.GraceInMinutes) LateMinutes = lateBy;
                if (localOut is not null)
                {
                    var earlyBy = (int)(schedEnd - localOut.Value).TotalMinutes;
                    if (earlyBy > shift.GraceOutMinutes) EarlyOutMinutes = earlyBy;
                }
            }
        }

        var required = (isWeekend || isHoliday) ? 0 : shift.RequiredMinutes;
        var rawOvertime = Math.Max(0, WorkedMinutes - required);
        OvertimeMinutes = overtimeRule?.EligibleMinutes(rawOvertime) ?? 0;
        if (overtimeRule is { RequiresApproval: false }) ApprovedOvertimeMinutes = OvertimeMinutes;
        // Less overtime than was approved (the shift was changed afterwards): the approval cannot exceed what was worked.
        else if (ApprovedOvertimeMinutes > OvertimeMinutes) ApprovedOvertimeMinutes = OvertimeMinutes;
        // Overtime is the last part of the day's work, so its night share is counted back from the final check-out.
        if (OvertimeMinutes > 0 && localOut is { } o && nightStart is { } ns && nightEnd is { } ne)
            NightOvertimeMinutes = Math.Min(OvertimeMinutes, NightWindow.Minutes(o.AddMinutes(-OvertimeMinutes), o, ns, ne));

        if (isWeekend || isHoliday) Status = AttendanceStatus.Present;
        else if (leaveDays >= 0.5m) Status = AttendanceStatus.HalfDayLeave;
        else if (LastOutUtc is null) Status = LateMinutes > 0 ? AttendanceStatus.Late : AttendanceStatus.Present;
        else if (WorkedMinutes < shift.AbsentThresholdMinutes) Status = AttendanceStatus.Absent;
        else if (WorkedMinutes < shift.HalfDayThresholdMinutes) Status = AttendanceStatus.HalfDay;
        else Status = LateMinutes > 0 ? AttendanceStatus.Late : AttendanceStatus.Present;
    }

    public void ApproveOvertime(int minutes)
    {
        EnsureNotLocked();
        Rule.Ensure(minutes >= 0 && minutes <= OvertimeMinutes, "invalid_overtime", "Approved overtime cannot exceed recorded overtime.");
        ApprovedOvertimeMinutes = minutes;
    }

    public void ApplyRegularization(DateTime? inUtc, DateTime? outUtc, string reason)
    {
        EnsureNotLocked();
        if (inUtc is not null) _punches.Add(new AttendancePunch(TenantId, inUtc.Value, PunchType.In, PunchSource.Regularization, null, null, null, null, null, reason));
        if (outUtc is not null) _punches.Add(new AttendancePunch(TenantId, outUtc.Value, PunchType.Out, PunchSource.Regularization, null, null, null, null, null, reason));
        IsRegularized = true;
        Remarks = reason;
    }

    public void AssignShift(Guid? shiftId) { EnsureNotLocked(); ShiftId = shiftId; }
    public void Lock() => IsLocked = true;
    public void Unlock() => IsLocked = false;

    private void EnsureNotLocked() => Rule.Ensure(!IsLocked, "attendance_locked", "Attendance is locked for payroll and cannot be changed.");

    public decimal PayableDayFraction => Status switch
    {
        AttendanceStatus.Absent => 0m,
        AttendanceStatus.HalfDay => 0.5m,
        _ => 1m
    };
}

public sealed record AttendancePunched(Guid TenantId, Guid EmployeeId, Guid RecordId, DateOnly WorkDate, PunchType Type, DateTime TimestampUtc) : DomainEvent;
