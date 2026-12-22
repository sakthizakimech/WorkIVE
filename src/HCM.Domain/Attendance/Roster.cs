using HCM.Domain.Common;

namespace HCM.Domain.Attendance;

/// <summary>What a rostered day is: a shift, a day off, or on call (reachable, on a shift's hours, without a duty to attend).</summary>
public enum RosterDayType { Work = 0, Off = 1, OnCall = 2 }
public enum RosterSource { Manual = 0, Pattern = 1, Copy = 2, Import = 3, Swap = 4 }

/// <summary>One day of the plan: the type of day, the shift worked (none on a day off) and the duty post.</summary>
public sealed record RosterPlan(RosterDayType Type, Guid? ShiftId, Guid? PostId)
{
    public static RosterPlan Of(RosterDayType type, Guid? shiftId, Guid? postId)
    {
        Rule.Ensure(type == RosterDayType.Off || shiftId is not null, "shift_required", "Choose a shift for a working or on-call day.");
        return type == RosterDayType.Off ? new RosterPlan(type, null, null) : new RosterPlan(type, shiftId, postId);
    }
}

/// <summary>
/// The roster of one employee on one date. It takes precedence over the employee's standing shift assignment for that date only, so a
/// day of cover never disturbs the normal shift. Changes are kept as a draft next to the published plan until they are published.
/// Rows are never deleted: a cleared day simply has no plan and falls back to the standing assignment.
/// </summary>
public sealed class RosterDay : TenantEntity, IAggregateRoot
{
    private RosterDay() { }
    public Guid EmployeeId { get; private set; }
    public DateOnly Date { get; private set; }

    public RosterDayType? DayType { get; private set; }
    public Guid? ShiftId { get; private set; }
    public Guid? PostId { get; private set; }
    public DateTime? PublishedAt { get; private set; }

    public bool HasDraft { get; private set; }
    public RosterDayType? DraftDayType { get; private set; }
    public Guid? DraftShiftId { get; private set; }
    public Guid? DraftPostId { get; private set; }

    public RosterSource Source { get; private set; }
    public string? Notes { get; private set; }

    public RosterPlan? Published => DayType is { } t ? new RosterPlan(t, ShiftId, PostId) : null;
    /// <summary>The plan as the planner sees it: the draft when there is one, otherwise what is published.</summary>
    public RosterPlan? Planned => !HasDraft ? Published : DraftDayType is { } t ? new RosterPlan(t, DraftShiftId, DraftPostId) : null;

    public static RosterDay Create(Guid tenantId, Guid employeeId, DateOnly date) => new() { TenantId = tenantId, EmployeeId = employeeId, Date = date };

    /// <summary>Plans the day (null clears it). A draft equal to what is published is no draft at all.</summary>
    public void Draft(RosterPlan? plan, RosterSource source, string? notes)
    {
        Source = source;
        Notes = notes;
        HasDraft = plan != Published;
        DraftDayType = HasDraft ? plan?.Type : null;
        DraftShiftId = HasDraft ? plan?.ShiftId : null;
        DraftPostId = HasDraft ? plan?.PostId : null;
    }

    /// <summary>Makes the draft the plan employees see. Returns false when there was nothing to publish.</summary>
    public bool Publish(DateTime now)
    {
        if (!HasDraft) return false;
        (DayType, ShiftId, PostId) = (DraftDayType, DraftShiftId, DraftPostId);
        PublishedAt = now;
        Discard();
        return true;
    }

    public void Discard()
    {
        HasDraft = false;
        DraftDayType = null;
        DraftShiftId = null;
        DraftPostId = null;
    }
}

/// <summary>One day of a rotation; <c>ShiftId</c> null is a day off.</summary>
public sealed record PatternDay(Guid? ShiftId, bool OnCall = false);

/// <summary>A repeating rotation, e.g. four day shifts then four days off.</summary>
public sealed class RosterPattern : TenantEntity, IAggregateRoot
{
    public const int MaxCycleDays = 84;
    private RosterPattern() { }
    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public List<PatternDay> Days { get; private set; } = [];
    public bool IsActive { get; private set; } = true;

    public static RosterPattern Create(Guid tenantId, string code, string name, IEnumerable<PatternDay> days)
    {
        var p = new RosterPattern { TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 20).ToUpperInvariant() };
        p.Update(name, days, true);
        return p;
    }

    public void Update(string name, IEnumerable<PatternDay> days, bool isActive)
    {
        var list = days.ToList();
        Rule.Ensure(list.Count is > 0 and <= MaxCycleDays, "invalid_cycle", $"A rotation has between 1 and {MaxCycleDays} days.");
        Rule.Ensure(list.Any(d => d.ShiftId is not null), "empty_cycle", "A rotation needs at least one working day.");
        Name = Guard.NotEmpty(name, nameof(name), 200);
        Days = list;
        IsActive = isActive;
    }

    /// <summary>The plan on a date when the rotation's first day falls on <paramref name="cycleStart"/>, moved on by <paramref name="offset"/> days.</summary>
    public RosterPlan PlanFor(DateOnly date, DateOnly cycleStart, int offset = 0)
    {
        var i = (date.DayNumber - cycleStart.DayNumber + offset) % Days.Count;
        var day = Days[i < 0 ? i + Days.Count : i];
        return day.ShiftId is null ? new RosterPlan(RosterDayType.Off, null, null) : new RosterPlan(day.OnCall ? RosterDayType.OnCall : RosterDayType.Work, day.ShiftId, null);
    }
}

/// <summary>A place or duty an employee is rostered to (main gate, ward 3, till 2).</summary>
public sealed class DutyPost : TenantEntity, IAggregateRoot
{
    private DutyPost() { }
    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public Guid? BranchId { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static DutyPost Create(Guid tenantId, string code, string name, Guid? branchId) =>
        new() { TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 20).ToUpperInvariant(), Name = Guard.NotEmpty(name, nameof(name), 200), BranchId = branchId };

    public void Update(string name, Guid? branchId, bool isActive) { Name = Guard.NotEmpty(name, nameof(name), 200); BranchId = branchId; IsActive = isActive; }
}

/// <summary>The fewest people needed on a shift, optionally per department, branch, duty post and day of the week.</summary>
public sealed class StaffingRule : TenantEntity, IAggregateRoot
{
    private StaffingRule() { }
    public string Name { get; private set; } = default!;
    public Guid ShiftId { get; private set; }
    public Guid? DepartmentId { get; private set; }
    public Guid? BranchId { get; private set; }
    public Guid? PostId { get; private set; }
    /// <summary>Days the minimum applies; empty = every day.</summary>
    public List<DayOfWeek> DaysOfWeek { get; private set; } = [];
    public int MinimumStaff { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static StaffingRule Create(Guid tenantId) => new() { TenantId = tenantId };

    public void Update(string name, Guid shiftId, Guid? departmentId, Guid? branchId, Guid? postId, IEnumerable<DayOfWeek>? days, int minimum, bool isActive)
    {
        Rule.Ensure(minimum is > 0 and <= 10_000, "invalid_minimum", "The minimum must be at least 1.");
        Name = Guard.NotEmpty(name, nameof(name), 200);
        ShiftId = Guard.NotEmpty(shiftId, "Shift");
        DepartmentId = departmentId;
        BranchId = branchId;
        PostId = postId;
        DaysOfWeek = days?.Distinct().ToList() ?? [];
        MinimumStaff = minimum;
        IsActive = isActive;
    }

    public bool AppliesOn(DateOnly date) => IsActive && (DaysOfWeek.Count == 0 || DaysOfWeek.Contains(date.DayOfWeek));
}

public enum ShiftSwapStatus { AwaitingColleague = 0, AwaitingApproval = 1, Approved = 2, Declined = 3, Rejected = 4, Cancelled = 5 }

/// <summary>
/// An employee gives away a published shift. With a return date it is a swap: the colleague's shift on that date comes back.
/// Without a named colleague it is open to anyone in the same department.
/// </summary>
public sealed class ShiftSwap : TenantEntity, IAggregateRoot
{
    private ShiftSwap() { }
    public Guid RequesterId { get; private set; }
    public DateOnly Date { get; private set; }
    public Guid? ColleagueId { get; private set; }
    public DateOnly? ReturnDate { get; private set; }
    public string? Reason { get; private set; }
    public ShiftSwapStatus Status { get; private set; }
    public string? DecisionNote { get; private set; }

    public static ShiftSwap Request(Guid tenantId, Guid requesterId, DateOnly date, Guid? colleagueId, DateOnly? returnDate, string? reason)
    {
        Rule.Ensure(colleagueId != requesterId, "swap_with_self", "Choose a colleague other than yourself.");
        Rule.Ensure(returnDate is null || colleagueId is not null, "swap_needs_colleague", "Choose the colleague whose shift you take in return.");
        return new ShiftSwap { TenantId = tenantId, RequesterId = requesterId, Date = date, ColleagueId = colleagueId, ReturnDate = returnDate, Reason = reason };
    }

    public void Accept(Guid colleagueId, bool needsApproval)
    {
        Rule.Ensure(Status == ShiftSwapStatus.AwaitingColleague, "swap_closed", "This request is no longer open.");
        Rule.Ensure(colleagueId != RequesterId && (ColleagueId is null || ColleagueId == colleagueId), "swap_not_yours", "This request was sent to someone else.");
        ColleagueId = colleagueId;
        Status = needsApproval ? ShiftSwapStatus.AwaitingApproval : ShiftSwapStatus.Approved;
    }

    public void Decline(Guid colleagueId)
    {
        Rule.Ensure(Status == ShiftSwapStatus.AwaitingColleague && ColleagueId == colleagueId, "swap_closed", "This request is no longer open.");
        Status = ShiftSwapStatus.Declined;
    }

    public void Decide(bool approve, string? note)
    {
        Rule.Ensure(Status == ShiftSwapStatus.AwaitingApproval, "swap_closed", "This request is no longer open.");
        Status = approve ? ShiftSwapStatus.Approved : ShiftSwapStatus.Rejected;
        DecisionNote = note;
    }

    public void Cancel()
    {
        Rule.Ensure(Status is ShiftSwapStatus.AwaitingColleague or ShiftSwapStatus.AwaitingApproval, "swap_closed", "This request is no longer open.");
        Status = ShiftSwapStatus.Cancelled;
    }
}

public enum RosterRuleKind { Rest = 0, WeeklyHours = 1, ConsecutiveDays = 2, Leave = 3 }
/// <summary>Limits for one employee; a null limit is not checked.</summary>
public sealed record RosterLimits(int? MinRestMinutes, int? MaxWeeklyMinutes, int? MaxConsecutiveDays, bool CheckLeave, DayOfWeek WeekStart = DayOfWeek.Monday);
/// <summary>A day as the checks see it: scheduled times and net working minutes; <c>Start</c> null when not working.</summary>
public sealed record RosterCheckDay(DateOnly Date, DateTime? Start, DateTime? End, int WorkMinutes, bool OnLeave);
public sealed record RosterBreach(RosterRuleKind Rule, DateOnly Date, int Actual, int Limit);

/// <summary>Working-time checks on a run of consecutive days (pure, so the grid, saving and swaps all use the same answer).</summary>
public static class RosterChecks
{
    public static IReadOnlyList<RosterBreach> Check(IReadOnlyList<RosterCheckDay> days, RosterLimits limits)
    {
        var breaches = new List<RosterBreach>();
        var ordered = days.OrderBy(d => d.Date).ToList();
        RosterCheckDay? previous = null;
        var run = 0;
        foreach (var d in ordered)
        {
            if (d.Start is null) { run = 0; continue; }
            if (previous?.End is { } end && limits.MinRestMinutes is { } rest)
            {
                var gap = (int)(d.Start.Value - end).TotalMinutes;
                if (gap < rest) breaches.Add(new(RosterRuleKind.Rest, d.Date, gap, rest));
            }
            run = previous is not null && previous.Date.AddDays(1) == d.Date ? run + 1 : 1;
            if (limits.MaxConsecutiveDays is { } max && run > max) breaches.Add(new(RosterRuleKind.ConsecutiveDays, d.Date, run, max));
            if (limits.CheckLeave && d.OnLeave) breaches.Add(new(RosterRuleKind.Leave, d.Date, 1, 0));
            previous = d;
        }
        if (limits.MaxWeeklyMinutes is { } weekly)
            foreach (var week in ordered.GroupBy(d => WeekOf(d.Date, limits.WeekStart)))
            {
                var total = 0;
                foreach (var d in week)
                {
                    total += d.WorkMinutes;
                    // Reported on the day that takes the week over the limit and every working day after it.
                    if (d.WorkMinutes > 0 && total > weekly) breaches.Add(new(RosterRuleKind.WeeklyHours, d.Date, total, weekly));
                }
            }
        return breaches.OrderBy(b => b.Date).ThenBy(b => b.Rule).ToList();
    }

    public static DateOnly WeekOf(DateOnly date, DayOfWeek start) => date.AddDays(-(((int)date.DayOfWeek - (int)start + 7) % 7));
}

/// <summary>Night work: how much of a period falls inside a daily window such as 22:00–06:00 (local time).</summary>
public static class NightWindow
{
    public static int Minutes(DateTime from, DateTime to, TimeOnly nightStart, TimeOnly nightEnd)
    {
        if (to <= from || nightStart == nightEnd) return 0;
        var total = 0d;
        for (var day = from.Date.AddDays(-1); day <= to.Date; day = day.AddDays(1))
        {
            var start = day + nightStart.ToTimeSpan();
            var end = day + nightEnd.ToTimeSpan();
            if (end <= start) end = end.AddDays(1);
            var a = from > start ? from : start;
            var b = to < end ? to : end;
            if (b > a) total += (b - a).TotalMinutes;
        }
        return (int)total;
    }
}
