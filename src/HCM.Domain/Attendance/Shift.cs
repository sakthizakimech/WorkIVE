using HCM.Domain.Common;

namespace HCM.Domain.Attendance;

public sealed class Shift : TenantEntity, IAggregateRoot
{
    private Shift() { }

    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public TimeOnly StartTime { get; private set; }
    public TimeOnly EndTime { get; private set; }
    public int BreakMinutes { get; private set; }
    public int GraceInMinutes { get; private set; }
    public int GraceOutMinutes { get; private set; }
    public bool IsFlexible { get; private set; }
    public TimeOnly? CoreStart { get; private set; }
    public TimeOnly? CoreEnd { get; private set; }
    /// <summary>Required net working minutes per day (used for flexible shifts and half-day detection).</summary>
    public int RequiredMinutes { get; private set; }
    public int HalfDayThresholdMinutes { get; private set; }
    public int AbsentThresholdMinutes { get; private set; }
    public List<DayOfWeek> WeeklyOffDays { get; private set; } = [];
    public string Color { get; private set; } = "#0EA5E9";
    public Guid? OvertimeRuleId { get; private set; }
    /// <summary>Paid for each day attended on this shift; pay components read the period's total as SHIFT_ALLOWANCE.</summary>
    public decimal AllowancePerDay { get; private set; }
    public bool IsActive { get; private set; } = true;

    public bool CrossesMidnight => EndTime <= StartTime;
    /// <summary>Length of the shift. TimeOnly subtraction already wraps past midnight; equal start and end means a 24-hour shift.</summary>
    public int ScheduledMinutes => EndTime == StartTime ? 24 * 60 : (int)(EndTime - StartTime).TotalMinutes;

    public static Shift Create(Guid tenantId, string code, string name, TimeOnly start, TimeOnly end, int breakMinutes, int graceIn, int graceOut,
        IEnumerable<DayOfWeek> weeklyOff, bool isFlexible = false, TimeOnly? coreStart = null, TimeOnly? coreEnd = null)
    {
        var shift = new Shift
        {
            TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 20).ToUpperInvariant(), Name = Guard.NotEmpty(name, nameof(name)),
            StartTime = start, EndTime = end, BreakMinutes = breakMinutes, GraceInMinutes = graceIn, GraceOutMinutes = graceOut,
            WeeklyOffDays = weeklyOff.ToList(), IsFlexible = isFlexible, CoreStart = coreStart, CoreEnd = coreEnd
        };
        Rule.Ensure(breakMinutes >= 0 && breakMinutes < shift.ScheduledMinutes, "invalid_break", "Break must be shorter than the shift.");
        Rule.Ensure(!isFlexible || (coreStart is not null && coreEnd is not null && coreEnd > coreStart) || (coreStart is null && coreEnd is null),
            "invalid_core", "Core hours must have a start before the end.");
        shift.RequiredMinutes = shift.ScheduledMinutes - breakMinutes;
        shift.HalfDayThresholdMinutes = shift.RequiredMinutes / 2;
        shift.AbsentThresholdMinutes = shift.RequiredMinutes / 4;
        return shift;
    }

    public void ConfigureThresholds(int requiredMinutes, int halfDayMinutes, int absentMinutes, Guid? overtimeRuleId, string color, bool isActive)
    {
        Rule.Ensure(absentMinutes <= halfDayMinutes && halfDayMinutes <= requiredMinutes, "invalid_thresholds", "Thresholds must satisfy absent ≤ half-day ≤ required.");
        RequiredMinutes = requiredMinutes;
        HalfDayThresholdMinutes = halfDayMinutes;
        AbsentThresholdMinutes = absentMinutes;
        OvertimeRuleId = overtimeRuleId;
        Color = color;
        IsActive = isActive;
    }

    public void SetAllowance(decimal perDay)
    {
        Rule.Ensure(perDay >= 0, "invalid_allowance", "The allowance cannot be negative.");
        AllowancePerDay = perDay;
    }

    public void Update(string name, TimeOnly start, TimeOnly end, int breakMinutes, int graceIn, int graceOut, IEnumerable<DayOfWeek> weeklyOff,
        bool isFlexible, TimeOnly? coreStart, TimeOnly? coreEnd)
    {
        Name = Guard.NotEmpty(name, nameof(name));
        StartTime = start;
        EndTime = end;
        BreakMinutes = breakMinutes;
        GraceInMinutes = graceIn;
        GraceOutMinutes = graceOut;
        WeeklyOffDays = weeklyOff.ToList();
        IsFlexible = isFlexible;
        CoreStart = coreStart;
        CoreEnd = coreEnd;
    }

    /// <summary>Scheduled start/end on a work date in the shift's local time.</summary>
    public (DateTime Start, DateTime End) ScheduleFor(DateOnly workDate)
    {
        var start = workDate.ToDateTime(StartTime);
        var end = workDate.ToDateTime(EndTime);
        if (CrossesMidnight) end = end.AddDays(1);
        return (start, end);
    }
}

/// <summary>Roster entry: an employee works a shift over a date range.</summary>
public sealed class ShiftAssignment : TenantEntity, IAggregateRoot, IEffectiveDated
{
    private ShiftAssignment() { }
    public Guid EmployeeId { get; private set; }
    public Guid ShiftId { get; private set; }
    public DateOnly EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }
    public string? Notes { get; private set; }

    public static ShiftAssignment Create(Guid tenantId, Guid employeeId, Guid shiftId, DateOnly from, DateOnly? to, string? notes = null)
    {
        Rule.Ensure(to is null || to >= from, "invalid_range", "Roster end must be on or after start.");
        return new ShiftAssignment { TenantId = tenantId, EmployeeId = employeeId, ShiftId = shiftId, EffectiveFrom = from, EffectiveTo = to, Notes = notes };
    }

    public void EndOn(DateOnly date) => EffectiveTo = date < EffectiveFrom ? EffectiveFrom : date;

    public bool Overlaps(DateOnly from, DateOnly? to) => (to is null || EffectiveFrom <= to) && (EffectiveTo is null || EffectiveTo >= from);

    /// <summary>
    /// Makes room for another assignment over the period and returns what is left of this one: the part before it, the part after it,
    /// both (cover in the middle of a standing shift) or neither. The first part reuses this row; a null result means remove it.
    /// </summary>
    public (bool Keep, ShiftAssignment? Remainder) CarveOut(DateOnly from, DateOnly? to)
    {
        var after = to is { } t && (EffectiveTo is null || EffectiveTo > t) ? t.AddDays(1) : (DateOnly?)null;
        if (EffectiveFrom < from)
        {
            var rest = after is { } start ? Create(TenantId, EmployeeId, ShiftId, start, EffectiveTo, Notes) : null;
            EffectiveTo = from.AddDays(-1);
            return (true, rest);
        }
        if (after is not { } later) return (false, null);
        EffectiveFrom = later;
        return (true, null);
    }
}

public sealed class OvertimeRule : TenantEntity, IAggregateRoot
{
    private OvertimeRule() { }
    public string Name { get; private set; } = default!;
    public Guid? LegalEntityId { get; private set; }
    public int MinimumMinutes { get; private set; }
    public int RoundingMinutes { get; private set; }
    public decimal WorkdayMultiplier { get; private set; }
    public decimal WeekendMultiplier { get; private set; }
    public decimal HolidayMultiplier { get; private set; }
    public decimal NightMultiplier { get; private set; }
    public int MaxDailyMinutes { get; private set; }
    public int MaxMonthlyMinutes { get; private set; }
    public bool RequiresApproval { get; private set; }
    /// <summary>Optional expression to compute eligible overtime minutes (variables: workedMinutes, requiredMinutes, isWeekend, isHoliday).</summary>
    public string? Expression { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static OvertimeRule Create(Guid tenantId, string name, int minimumMinutes, decimal workday, decimal weekend, decimal holiday,
        int maxDaily, int maxMonthly, bool requiresApproval, Guid? legalEntityId = null) =>
        new()
        {
            TenantId = tenantId, Name = Guard.NotEmpty(name, nameof(name)), MinimumMinutes = minimumMinutes, WorkdayMultiplier = workday,
            WeekendMultiplier = weekend, HolidayMultiplier = holiday, NightMultiplier = workday, MaxDailyMinutes = maxDaily,
            MaxMonthlyMinutes = maxMonthly, RequiresApproval = requiresApproval, LegalEntityId = legalEntityId, RoundingMinutes = 15
        };

    public void Update(string name, int minimumMinutes, int roundingMinutes, decimal workday, decimal weekend, decimal holiday, decimal night,
        int maxDaily, int maxMonthly, bool requiresApproval, string? expression, bool isActive)
    {
        Name = Guard.NotEmpty(name, nameof(name));
        MinimumMinutes = minimumMinutes;
        RoundingMinutes = roundingMinutes;
        WorkdayMultiplier = workday;
        WeekendMultiplier = weekend;
        HolidayMultiplier = holiday;
        NightMultiplier = night;
        MaxDailyMinutes = maxDaily;
        MaxMonthlyMinutes = maxMonthly;
        RequiresApproval = requiresApproval;
        Expression = expression;
        IsActive = isActive;
    }

    public int EligibleMinutes(int rawOvertimeMinutes)
    {
        if (rawOvertimeMinutes < MinimumMinutes) return 0;
        var rounded = RoundingMinutes > 0 ? rawOvertimeMinutes / RoundingMinutes * RoundingMinutes : rawOvertimeMinutes;
        return MaxDailyMinutes > 0 ? Math.Min(rounded, MaxDailyMinutes) : rounded;
    }

    public decimal MultiplierFor(bool isWeekend, bool isHoliday) => isHoliday ? HolidayMultiplier : isWeekend ? WeekendMultiplier : WorkdayMultiplier;
}
